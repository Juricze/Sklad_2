using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Dispatching;
using Sklad_2.Messages;
using Sklad_2.Services;
using Sklad_2.Services.Eet;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Sklad_2.ViewModels
{
    public partial class StatusBarViewModel : ObservableObject
    {
        private readonly IDataService _dataService;
        private readonly ISettingsService _settingsService;
        private readonly IPrintService _printService;
        private readonly IDailyCloseService _dailyCloseService;
        private readonly IMessenger _messenger;
        private readonly IEetRegistrationService _eetRegistration;
        private readonly IEetService _eetService;
        /// <summary>Zachyceno při konstrukci na UI threadu — EET fronta běží na background.</summary>
        private readonly DispatcherQueue _dispatcher;
        private DispatcherQueueTimer _eetCountdownTimer;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PrinterStatusText), nameof(PrinterStatusColor))]
        private bool isPrinterConnected;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DayCloseStatusText), nameof(DayCloseStatusColor))]
        private bool isDayClosedToday;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(VatPayerStatusText), nameof(VatPayerStatusColor))]
        private bool isVatPayer;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CompanyInfoStatusText), nameof(CompanyInfoStatusColor))]
        private bool isCompanyInfoComplete;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(VatConfigStatusText), nameof(VatConfigStatusColor))]
        private bool isVatConfigComplete;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DatabaseStatusText), nameof(DatabaseStatusColor))]
        private bool isDatabaseOk;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(BackupPathStatusText), nameof(BackupPathStatusColor))]
        private bool isBackupPathConfigured;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SecondaryBackupStatusText), nameof(SecondaryBackupStatusColor))]
        private bool isSecondaryBackupConfigured;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EetStatusText), nameof(EetStatusColor), nameof(IsEetStatusVisible), nameof(IsEetSendButtonVisible))]
        private bool isEetEnabled;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EetStatusText), nameof(EetStatusColor), nameof(IsEetSendButtonVisible))]
        private int eetPendingCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EetStatusText), nameof(EetStatusColor), nameof(IsEetSendButtonVisible))]
        private int eetOverdueCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEetSendButtonVisible))]
        private bool isEetSending;

        // Status texts
        public string PrinterStatusText => IsPrinterConnected ? "Připojena" : "Odpojena";
        public string DayCloseStatusText => IsDayClosedToday ? "Provedena" : "Neprovedena";
        public string VatPayerStatusText => IsVatPayer ? "Plátce" : "Neplátce";
        public string CompanyInfoStatusText => IsCompanyInfoComplete ? "Vyplněno" : "Nevyplněno";
        public string VatConfigStatusText => IsVatConfigComplete ? "Nastaveno" : "Nenastaveno";
        public string DatabaseStatusText => IsDatabaseOk ? "OK" : "Chyba";
        public string BackupPathStatusText => IsBackupPathConfigured ? "Nastavena" : "CHYBA";
        public string SecondaryBackupStatusText => IsSecondaryBackupConfigured ? "OK" : "Není nastavena";

        public bool IsEetStatusVisible => IsEetEnabled;

        /// <summary>Tlačítko Odeslat pro prodavače — viditelné jen když je co odeslat a neběží odesílání.</summary>
        public bool IsEetSendButtonVisible =>
            IsEetEnabled && !IsEetSending && (EetPendingCount > 0 || EetOverdueCount > 0);

        public string EetStatusText
        {
            get
            {
                if (!IsEetEnabled) return "Vypnuto";
                if (EetOverdueCount > 0)
                    return FormatQueueStatus($"Po termínu ({EetOverdueCount})");
                if (EetPendingCount > 0)
                    return FormatQueueStatus($"Fronta ({EetPendingCount})");
                return "OK";
            }
        }

        private string FormatQueueStatus(string prefix)
        {
            var next = _eetRegistration.NextRetryAt;
            if (next == null) return prefix;

            var remaining = next.Value - DateTimeOffset.Now;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            // max 5 min interval — zobraz mm:ss
            var mm = (int)remaining.TotalMinutes;
            var ss = remaining.Seconds;
            return $"{prefix} · {mm}:{ss:D2}";
        }

        // Status colors
        public string PrinterStatusColor => IsPrinterConnected ? "#34C759" : "#FF3B30";
        public string DayCloseStatusColor => IsDayClosedToday ? "#34C759" : "#FF9500";
        public string BackupPathStatusColor => IsBackupPathConfigured ? "#34C759" : "#FF3B30";
        public string SecondaryBackupStatusColor => IsSecondaryBackupConfigured ? "#34C759" : "#999999";
        public string VatPayerStatusColor => "#007AFF";
        public string CompanyInfoStatusColor => IsCompanyInfoComplete ? "#34C759" : "#FF9500";
        public string VatConfigStatusColor => IsVatConfigComplete ? "#34C759" : "#FF9500";
        public string DatabaseStatusColor => IsDatabaseOk ? "#34C759" : "#FF3B30";
        public string EetStatusColor =>
            !IsEetEnabled ? "#999999" :
            EetOverdueCount > 0 ? "#FF3B30" :
            EetPendingCount > 0 ? "#FF9500" :
            "#34C759";

        public StatusBarViewModel(
            IDataService dataService,
            ISettingsService settingsService,
            IPrintService printService,
            IDailyCloseService dailyCloseService,
            IMessenger messenger,
            IEetRegistrationService eetRegistration,
            IEetService eetService)
        {
            _dataService = dataService;
            _settingsService = settingsService;
            _printService = printService;
            _dailyCloseService = dailyCloseService;
            _messenger = messenger;
            _eetRegistration = eetRegistration;
            _eetService = eetService;
            _dispatcher = DispatcherQueue.GetForCurrentThread();

            _messenger.Register<SettingsChangedMessage>(this, (r, m) =>
            {
                RunOnUi(() => RefreshStatusAsync());
            });

            _messenger.Register<VatConfigsChangedMessage>(this, (r, m) =>
            {
                RunOnUi(() => RefreshStatusAsync());
            });

            _messenger.Register<EetQueueChangedMessage>(this, (r, m) =>
            {
                // Background worker / offline prodej → musí na UI thread (jinak COMException na bind)
                RunOnUi(() => RefreshEetStatusAsync());
            });
        }

        private void RunOnUi(Func<Task> action)
        {
            if (_dispatcher == null || _dispatcher.HasThreadAccess)
            {
                _ = SafeFire(action);
                return;
            }

            _dispatcher.TryEnqueue(() => _ = SafeFire(action));
        }

        private static async Task SafeFire(Func<Task> action)
        {
            try { await action().ConfigureAwait(true); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[StatusBar] refresh failed: {ex.Message}");
            }
        }

        public async Task RefreshStatusAsync()
        {
            // DB I/O mimo UI bind — spočítej hodnoty, pak nastav properties
            var printerOk = _printService.IsPrinterConnected();
            var settings = _settingsService.CurrentSettings;
            var sessionDate = settings.LastSaleLoginDate?.Date ?? DateTime.Today;
            var dayClosed = await _dailyCloseService.IsDayClosedAsync(sessionDate).ConfigureAwait(true);
            var vatConfigs = await _dataService.GetVatConfigsAsync().ConfigureAwait(true);
            var backupOk = _settingsService.IsBackupPathConfigured();
            var secondaryOk = _settingsService.IsSecondaryBackupPathConfigured();
            bool dbOk;
            try
            {
                _ = await _dataService.GetProductsAsync().ConfigureAwait(true);
                dbOk = true;
            }
            catch
            {
                dbOk = false;
            }

            IsPrinterConnected = printerOk;
            IsDayClosedToday = dayClosed;
            IsVatPayer = settings.IsVatPayer;
            IsCompanyInfoComplete = !string.IsNullOrWhiteSpace(settings.ShopName) &&
                                   !string.IsNullOrWhiteSpace(settings.ShopAddress) &&
                                   !string.IsNullOrWhiteSpace(settings.CompanyId);
            IsVatConfigComplete = vatConfigs.Any();
            IsBackupPathConfigured = backupOk;
            IsSecondaryBackupConfigured = secondaryOk;
            IsDatabaseOk = dbOk;

            await RefreshEetStatusAsync().ConfigureAwait(true);
        }

        private async Task RefreshEetStatusAsync()
        {
            var enabled = _eetService.IsEnabled;
            int pending = 0;
            int overdue = 0;
            if (enabled)
            {
                pending = await _eetRegistration.GetPendingCountAsync().ConfigureAwait(true);
                overdue = await _eetRegistration.GetOverdueCountAsync().ConfigureAwait(true);
            }

            IsEetEnabled = enabled;
            EetPendingCount = pending;
            EetOverdueCount = overdue;
            UpdateEetCountdownTimer(enabled && (pending > 0 || overdue > 0));
        }

        private void UpdateEetCountdownTimer(bool shouldRun)
        {
            if (_dispatcher == null) return;

            if (shouldRun)
            {
                if (_eetCountdownTimer == null)
                {
                    _eetCountdownTimer = _dispatcher.CreateTimer();
                    _eetCountdownTimer.Interval = TimeSpan.FromSeconds(1);
                    _eetCountdownTimer.IsRepeating = true;
                    _eetCountdownTimer.Tick += (_, _) => OnPropertyChanged(nameof(EetStatusText));
                }

                if (!_eetCountdownTimer.IsRunning)
                    _eetCountdownTimer.Start();
            }
            else if (_eetCountdownTimer != null && _eetCountdownTimer.IsRunning)
            {
                _eetCountdownTimer.Stop();
            }
        }

        /// <summary>
        /// Ruční odeslání EET fronty (status bar — i pro prodavače).
        /// Nikdy nehodí výjimku ven; volající zobrazí Title/Message v ContentDialogu.
        /// </summary>
        public async Task<(bool IsError, string Title, string Message)> SendEetQueueNowAsync()
        {
            if (IsEetSending)
                return (false, "EET", "Odesílání už probíhá.");

            IsEetSending = true;
            try
            {
                var result = await _eetRegistration.ProcessPendingQueueAsync().ConfigureAwait(true);

                if (!result.EetDisabled && !result.WasAlreadyRunning && result.Remaining > 0)
                    _eetRegistration.RescheduleNextRetry();

                await RefreshEetStatusAsync().ConfigureAwait(true);

                if (result.EetDisabled)
                    return (true, "EET", "EET je vypnuté — fronta se nezpracovává.");

                if (result.WasAlreadyRunning)
                    return (false, "EET", "Zpracování fronty už běží na pozadí.");

                if (result.PendingBefore == 0 && result.Remaining == 0)
                    return (false, "EET", "Fronta EET je prázdná.");

                if (result.ClearedAll)
                    return (false, "EET — odesláno", "Fronta EET zpracována — vše odesláno.");

                if (result.MadeProgress)
                    return (false, "EET — částečně",
                        $"Částečně odesláno. Ve frontě zbývá {result.Remaining}. Odpočet do dalšího pokusu se resetoval.");

                return (true, "EET — neodesláno",
                    $"Frontu se nepodařilo odeslat ({result.Remaining} položek). " +
                    "Pravděpodobně nejste online, nebo EET server neodpovídá. " +
                    "Odpočet do dalšího pokusu se resetoval.");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[StatusBar] SendEetQueueNow: {ex}");
                try { await RefreshEetStatusAsync().ConfigureAwait(true); } catch { }
                return (true, "EET — chyba",
                    "Odeslání fronty selhalo: " + ex.Message +
                    "\n\nAplikace pokračuje. Zkusí se automaticky znovu.");
            }
            finally
            {
                IsEetSending = false;
            }
        }
    }
}
