using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.EntityFrameworkCore;
using Sklad_2.Data;
using Sklad_2.Messages;
using Sklad_2.Models;
using Sklad_2.Models.Eet;
using Sklad_2.Models.Settings;

namespace Sklad_2.Services.Eet
{
    public sealed class EetRegistrationService : IEetRegistrationService, IDisposable
    {
        private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan OverdueAfter = TimeSpan.FromHours(48);

        private readonly IEetService _eetService;
        private readonly ISettingsService _settingsService;
        private readonly IDbContextFactory<DatabaseContext> _contextFactory;
        private readonly IMessenger _messenger;

        private CancellationTokenSource _bgCts;
        private CancellationTokenSource _bgDelayCts;
        private Task _bgTask;
        private readonly SemaphoreSlim _queueLock = new(1, 1);

        public TimeSpan BackgroundRetryInterval => RetryInterval;
        public DateTimeOffset? NextRetryAt { get; private set; }

        public EetRegistrationService(
            IEetService eetService,
            ISettingsService settingsService,
            IDbContextFactory<DatabaseContext> contextFactory,
            IMessenger messenger)
        {
            _eetService = eetService;
            _settingsService = settingsService;
            _contextFactory = contextFactory;
            _messenger = messenger;
        }

        public async Task RegisterReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default)
        {
            if (receipt == null || receipt.ReceiptId <= 0)
            {
                Debug.WriteLine($"[EET] RegisterReceiptAsync skipped: invalid receipt (id={receipt?.ReceiptId}).");
                return;
            }

            try
            {
                var settings = _settingsService.CurrentSettings?.Eet;
                if (settings == null || !settings.IsEnabled)
                {
                    Debug.WriteLine($"[EET] RegisterReceiptAsync skipped: EET vypnuté (IsEnabled={settings?.IsEnabled}). ReceiptId={receipt.ReceiptId}");
                    return; // EET vypnuté — žádný zápis, prodej beze změny
                }

                Debug.WriteLine($"[EET] RegisterReceiptAsync start ReceiptId={receipt.ReceiptId}, unit={settings.EvidenceUnitId}, env={settings.Environment}");
                await SendReceiptAttemptAsync(receipt, isRetry: false, cancellationToken).ConfigureAwait(false);
                NotifyQueueChanged();
                // Po prodeji zkus i frontu (starší pending)
                _ = ProcessPendingQueueAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] RegisterReceiptAsync unexpected: {ex}");
            }
        }

        public async Task RegisterReturnAsync(Return returnDoc, CancellationToken cancellationToken = default)
        {
            if (returnDoc == null || returnDoc.ReturnId <= 0)
                return;

            try
            {
                var settings = _settingsService.CurrentSettings?.Eet;
                if (settings == null || !settings.IsEnabled)
                    return;

                await SendReturnAttemptAsync(returnDoc, isRetry: false, cancellationToken).ConfigureAwait(false);
                NotifyQueueChanged();
                _ = ProcessPendingQueueAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] RegisterReturnAsync unexpected: {ex}");
            }
        }

        public async Task<EetQueueProcessResult> ProcessPendingQueueAsync(CancellationToken cancellationToken = default)
        {
            if (!_eetService.IsEnabled)
                return new EetQueueProcessResult { EetDisabled = true };

            if (!await _queueLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
                return new EetQueueProcessResult { WasAlreadyRunning = true };

            var pendingBefore = 0;
            try
            {
                pendingBefore = await GetPendingCountAsync().ConfigureAwait(false)
                              + await GetOverdueCountAsync().ConfigureAwait(false);

                using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

                var pendingStatuses = new[]
                {
                    (int)EetRegistrationStatus.Pending,
                    (int)EetRegistrationStatus.Uncertain,
                    (int)EetRegistrationStatus.Overdue
                };

                var receipts = await context.Receipts.AsNoTracking()
                    .Where(r => pendingStatuses.Contains(r.EetStatus))
                    .OrderBy(r => r.EetFirstAttemptAt ?? r.SaleDate)
                    .Take(50)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var receipt in receipts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SendReceiptAttemptAsync(receipt, isRetry: true, cancellationToken).ConfigureAwait(false);
                }

                var returns = await context.Returns.AsNoTracking()
                    .Where(r => pendingStatuses.Contains(r.EetStatus))
                    .OrderBy(r => r.EetFirstAttemptAt ?? r.ReturnDate)
                    .Take(50)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var ret in returns)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SendReturnAttemptAsync(ret, isRetry: true, cancellationToken).ConfigureAwait(false);
                }

                NotifyQueueChanged();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] ProcessPendingQueueAsync: {ex.Message}");
            }
            finally
            {
                _queueLock.Release();
            }

            var pendingAfter = await GetPendingCountAsync().ConfigureAwait(false);
            var overdueAfter = await GetOverdueCountAsync().ConfigureAwait(false);
            return new EetQueueProcessResult
            {
                PendingBefore = pendingBefore,
                PendingAfter = pendingAfter,
                OverdueAfter = overdueAfter
            };
        }

        public async Task<int> GetPendingCountAsync()
        {
            try
            {
                using var context = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
                var statuses = new[]
                {
                    (int)EetRegistrationStatus.Pending,
                    (int)EetRegistrationStatus.Uncertain
                };
                var receipts = await context.Receipts.AsNoTracking().CountAsync(r => statuses.Contains(r.EetStatus)).ConfigureAwait(false);
                var returns = await context.Returns.AsNoTracking().CountAsync(r => statuses.Contains(r.EetStatus)).ConfigureAwait(false);
                return receipts + returns;
            }
            catch
            {
                return 0;
            }
        }

        public async Task<int> GetOverdueCountAsync()
        {
            try
            {
                using var context = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
                var overdue = (int)EetRegistrationStatus.Overdue;
                var receipts = await context.Receipts.AsNoTracking().CountAsync(r => r.EetStatus == overdue).ConfigureAwait(false);
                var returns = await context.Returns.AsNoTracking().CountAsync(r => r.EetStatus == overdue).ConfigureAwait(false);
                return receipts + returns;
            }
            catch
            {
                return 0;
            }
        }

        public async Task<EetQueueDayCloseInfo> GetPendingDeadlineSummaryAsync()
        {
            try
            {
                var settings = _settingsService.CurrentSettings?.Eet;
                if (settings == null || !settings.IsEnabled)
                    return null;

                using var context = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
                var openStatuses = new[]
                {
                    (int)EetRegistrationStatus.Pending,
                    (int)EetRegistrationStatus.Uncertain,
                    (int)EetRegistrationStatus.Overdue
                };

                var receiptStarts = await context.Receipts.AsNoTracking()
                    .Where(r => openStatuses.Contains(r.EetStatus))
                    .Select(r => new { r.EetStatus, Start = r.EetFirstAttemptAt ?? r.SaleDate })
                    .ToListAsync()
                    .ConfigureAwait(false);

                var returnStarts = await context.Returns.AsNoTracking()
                    .Where(r => openStatuses.Contains(r.EetStatus))
                    .Select(r => new { r.EetStatus, Start = r.EetFirstAttemptAt ?? r.ReturnDate })
                    .ToListAsync()
                    .ConfigureAwait(false);

                var all = receiptStarts.Concat(returnStarts).ToList();
                if (all.Count == 0)
                    return null;

                var earliestStart = all.Min(x => x.Start);
                var overdueCount = all.Count(x => x.EetStatus == (int)EetRegistrationStatus.Overdue);

                return new EetQueueDayCloseInfo
                {
                    UnsentCount = all.Count,
                    OverdueCount = overdueCount,
                    EarliestDeadline = earliestStart.Add(OverdueAfter)
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] GetPendingDeadlineSummaryAsync: {ex.Message}");
                return null;
            }
        }

        public void StartBackgroundProcessing()
        {
            if (_bgTask != null && !_bgTask.IsCompleted)
                return;

            _bgCts = new CancellationTokenSource();
            var token = _bgCts.Token;
            _bgTask = Task.Run(async () =>
            {
                // První průchod po startu (Win10: krátký delay)
                NextRetryAt = DateTimeOffset.Now.AddSeconds(3);
                try { await Task.Delay(3000, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                await ProcessPendingQueueAsync(token).ConfigureAwait(false);

                while (!token.IsCancellationRequested)
                {
                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _bgDelayCts = delayCts;
                    NextRetryAt = DateTimeOffset.Now.Add(RetryInterval);
                    try
                    {
                        await Task.Delay(RetryInterval, delayCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // StopBackground → konec; RescheduleNextRetry → nový interval bez okamžitého process
                        if (token.IsCancellationRequested) break;
                        continue;
                    }

                    await ProcessPendingQueueAsync(token).ConfigureAwait(false);
                }

                NextRetryAt = null;
                _bgDelayCts = null;
            }, token);
        }

        public void StopBackgroundProcessing()
        {
            try { _bgDelayCts?.Cancel(); } catch { }
            try { _bgCts?.Cancel(); } catch { }
            NextRetryAt = null;
        }

        public void RescheduleNextRetry()
        {
            NextRetryAt = DateTimeOffset.Now.Add(RetryInterval);
            try { _bgDelayCts?.Cancel(); } catch { }
            try { NotifyQueueChanged(); } catch { }
        }

        private async Task SendReceiptAttemptAsync(Receipt receipt, bool isRetry, CancellationToken cancellationToken)
        {
            var settings = _settingsService.CurrentSettings?.Eet;
            if (settings == null || !settings.IsEnabled)
                return;

            var now = DateTime.Now;
            var firstAttempt = receipt.EetFirstAttemptAt ?? now;
            var isFirstSend = !isRetry && receipt.EetAttemptCount == 0;

            string eic;
            try { eic = ResolveEic(settings); }
            catch (Exception ex)
            {
                await UpdateReceiptEetAsync(receipt.ReceiptId, r =>
                {
                    r.EetStatus = (int)EetRegistrationStatus.Rejected;
                    r.EetErrorMessage = Truncate(ex.Message, 500);
                    r.EetLastAttemptAt = DateTime.Now;
                }).ConfigureAwait(false);
                return;
            }

            // Write-ahead: označ Pending před síťovým voláním (pád procesu → fronta)
            var attemptUuid = Guid.NewGuid();
            await UpdateReceiptEetAsync(receipt.ReceiptId, r =>
            {
                r.EetFirstAttemptAt ??= now;
                r.EetLastAttemptAt = now;
                r.EetMessageUuid = attemptUuid.ToString();
                if (r.EetStatus != (int)EetRegistrationStatus.Accepted)
                    r.EetStatus = (int)EetRegistrationStatus.Pending;
            }).ConfigureAwait(false);

            var payload = BuildReceiptPayload(receipt, settings, eic, isFirstSend: isFirstSend);
            payload.MessageUuid = attemptUuid;
            var result = await _eetService.SendSaleAsync(payload, cancellationToken).ConfigureAwait(false);

            var status = MapStatus(result, firstAttempt, now);
            await UpdateReceiptEetAsync(receipt.ReceiptId, r =>
            {
                r.EetFirstAttemptAt ??= now;
                r.EetLastAttemptAt = now;
                r.EetAttemptCount += 1;
                r.EetMessageUuid = result.MessageUuid == Guid.Empty ? payload.MessageUuid.ToString() : result.MessageUuid.ToString();
                r.EetStatus = (int)status;
                r.EetPok = result.Pok;
                r.EetErrorMessage = result.WasSkipped ? null : Truncate(result.ErrorMessage ?? string.Join("; ", result.Warnings), 500);
            }).ConfigureAwait(false);

            // Sync in-memory object for print
            receipt.EetStatus = (int)status;
            receipt.EetPok = result.Pok;
            receipt.EetMessageUuid = result.MessageUuid.ToString();
            receipt.EetFirstAttemptAt ??= now;
            receipt.EetLastAttemptAt = now;
            receipt.EetAttemptCount += 1;
            receipt.EetErrorMessage = result.ErrorMessage;
        }

        private async Task SendReturnAttemptAsync(Return returnDoc, bool isRetry, CancellationToken cancellationToken)
        {
            var settings = _settingsService.CurrentSettings?.Eet;
            if (settings == null || !settings.IsEnabled)
                return;

            var now = DateTime.Now;
            var firstAttempt = returnDoc.EetFirstAttemptAt ?? now;
            var isFirstSend = !isRetry && returnDoc.EetAttemptCount == 0;

            string eic;
            try { eic = ResolveEic(settings); }
            catch (Exception ex)
            {
                await UpdateReturnEetAsync(returnDoc.ReturnId, r =>
                {
                    r.EetStatus = (int)EetRegistrationStatus.Rejected;
                    r.EetErrorMessage = Truncate(ex.Message, 500);
                    r.EetLastAttemptAt = DateTime.Now;
                }).ConfigureAwait(false);
                return;
            }

            var attemptUuid = Guid.NewGuid();
            await UpdateReturnEetAsync(returnDoc.ReturnId, r =>
            {
                r.EetFirstAttemptAt ??= now;
                r.EetLastAttemptAt = now;
                r.EetMessageUuid = attemptUuid.ToString();
                if (r.EetStatus != (int)EetRegistrationStatus.Accepted)
                    r.EetStatus = (int)EetRegistrationStatus.Pending;
            }).ConfigureAwait(false);

            var payload = BuildReturnPayload(returnDoc, settings, eic, isFirstSend: isFirstSend);
            payload.MessageUuid = attemptUuid;
            var result = await _eetService.SendSaleAsync(payload, cancellationToken).ConfigureAwait(false);

            var status = MapStatus(result, firstAttempt, now);
            await UpdateReturnEetAsync(returnDoc.ReturnId, r =>
            {
                r.EetFirstAttemptAt ??= now;
                r.EetLastAttemptAt = now;
                r.EetAttemptCount += 1;
                r.EetMessageUuid = result.MessageUuid == Guid.Empty ? payload.MessageUuid.ToString() : result.MessageUuid.ToString();
                r.EetStatus = (int)status;
                r.EetPok = result.Pok;
                r.EetErrorMessage = result.WasSkipped ? null : Truncate(result.ErrorMessage ?? string.Join("; ", result.Warnings), 500);
            }).ConfigureAwait(false);

            returnDoc.EetStatus = (int)status;
            returnDoc.EetPok = result.Pok;
        }

        private EetSalePayload BuildReceiptPayload(Receipt receipt, EetSettings settings, string eic, bool isFirstSend)
        {
            var amount = receipt.FinalAmountRounded; // storno už je záporné
            decimal? later = receipt.ContainsGiftCardSale && receipt.GiftCardSaleAmount != 0
                ? Math.Round(receipt.GiftCardSaleAmount, 2)
                : null;
            decimal? redeemed = receipt.ContainsGiftCardRedemption && receipt.GiftCardRedemptionAmount != 0
                ? Math.Round(receipt.GiftCardRedemptionAmount, 2)
                : null;

            return new EetSalePayload
            {
                MessageUuid = Guid.NewGuid(),
                IsFirstSend = isFirstSend,
                IsVerificationMode = false,
                TaxpayerEic = eic,
                EvidenceUnitId = settings.EvidenceUnitId,
                CashRegisterId = settings.CashRegisterId,
                SequenceNumber = Truncate(receipt.FormattedReceiptNumber, 25),
                SaleDateTime = new DateTimeOffset(DateTime.SpecifyKind(receipt.SaleDate, DateTimeKind.Local)),
                TotalAmount = amount,
                AmountForLaterRedemption = later,
                AmountRedeemed = redeemed
            };
        }

        private EetSalePayload BuildReturnPayload(Return returnDoc, EetSettings settings, string eic, bool isFirstSend)
        {
            var amount = -returnDoc.FinalRefundRounded;

            return new EetSalePayload
            {
                MessageUuid = Guid.NewGuid(),
                IsFirstSend = isFirstSend,
                IsVerificationMode = false,
                TaxpayerEic = eic,
                EvidenceUnitId = settings.EvidenceUnitId,
                CashRegisterId = settings.CashRegisterId,
                SequenceNumber = Truncate(returnDoc.FormattedReturnNumber, 25),
                SaleDateTime = new DateTimeOffset(DateTime.SpecifyKind(returnDoc.ReturnDate, DateTimeKind.Local)),
                TotalAmount = amount
            };
        }

        private string ResolveEic(EetSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.TaxpayerEic))
                return settings.TaxpayerEic.Trim();

            var vat = _settingsService.CurrentSettings?.VatId?.Trim();
            if (!string.IsNullOrEmpty(vat))
                return vat.StartsWith("CZ", StringComparison.OrdinalIgnoreCase) ? vat.ToUpperInvariant() : "CZ" + vat;

            throw new InvalidOperationException("Chybí EIČ / DIČ pro EET.");
        }

        private static EetRegistrationStatus MapStatus(EetSendResult result, DateTime firstAttempt, DateTime now)
        {
            if (result.WasSkipped)
                return EetRegistrationStatus.Disabled;

            if (result.Success && result.Status == EetRegistrationStatus.Accepted)
                return EetRegistrationStatus.Accepted;

            if (result.Status == EetRegistrationStatus.Rejected)
                return EetRegistrationStatus.Rejected;

            // Uncertain / síť — po 48 h Overdue
            if (now - firstAttempt >= OverdueAfter)
                return EetRegistrationStatus.Overdue;

            return result.Status == EetRegistrationStatus.Uncertain
                ? EetRegistrationStatus.Uncertain
                : EetRegistrationStatus.Pending;
        }

        private async Task UpdateReceiptEetAsync(int receiptId, Action<Receipt> apply)
        {
            int delayMs = 100;
            Exception lastEx = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using var context = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
                    var entity = await context.Receipts.FirstOrDefaultAsync(r => r.ReceiptId == receiptId).ConfigureAwait(false);
                    if (entity == null)
                    {
                        Debug.WriteLine($"[EET] UpdateReceiptEetAsync: ReceiptId={receiptId} not found.");
                        return;
                    }
                    apply(entity);
                    await context.SaveChangesAsync().ConfigureAwait(false);
                    return;
                }
                catch (DbUpdateException ex) when (attempt < 2)
                {
                    lastEx = ex;
                    await Task.Delay(delayMs).ConfigureAwait(false);
                    delayMs *= 2;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    Debug.WriteLine($"[EET] UpdateReceiptEetAsync failed: {ex.Message}");
                    break;
                }
            }
            if (lastEx != null)
                Debug.WriteLine($"[EET] UpdateReceiptEetAsync gave up ReceiptId={receiptId}: {lastEx.Message}");
        }

        private async Task UpdateReturnEetAsync(int returnId, Action<Return> apply)
        {
            int delayMs = 100;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using var context = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
                    var entity = await context.Returns.FirstOrDefaultAsync(r => r.ReturnId == returnId).ConfigureAwait(false);
                    if (entity == null) return;
                    apply(entity);
                    await context.SaveChangesAsync().ConfigureAwait(false);
                    return;
                }
                catch (DbUpdateException) when (attempt < 2)
                {
                    await Task.Delay(delayMs).ConfigureAwait(false);
                    delayMs *= 2;
                }
            }
        }

        private void NotifyQueueChanged()
        {
            try { _messenger.Send(new EetQueueChangedMessage()); }
            catch { /* ignore */ }
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return value;
            return value.Length <= max ? value : value.Substring(0, max);
        }

        public void Dispose()
        {
            StopBackgroundProcessing();
            _bgCts?.Dispose();
            _queueLock.Dispose();
        }
    }
}
