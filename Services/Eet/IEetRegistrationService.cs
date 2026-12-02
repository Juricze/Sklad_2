using System;
using System.Threading;
using System.Threading.Tasks;
using Sklad_2.Models;
using Sklad_2.Models.Eet;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// Evidence tržby/vratky + offline fronta (retry do 48 h).
    /// Nikdy nesmí shodit prodej — chyby jen loguje / ukládá do stavu.
    /// </summary>
    public interface IEetRegistrationService
    {
        /// <summary>Po úspěšném DB commit prodeje / storna.</summary>
        Task RegisterReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default);

        /// <summary>Po úspěšném uložení vratky.</summary>
        Task RegisterReturnAsync(Return returnDoc, CancellationToken cancellationToken = default);

        /// <summary>Zpracuje Pending/Uncertain/Overdue položky ve frontě.</summary>
        Task<EetQueueProcessResult> ProcessPendingQueueAsync(CancellationToken cancellationToken = default);

        Task<int> GetPendingCountAsync();
        Task<int> GetOverdueCountAsync();

        /// <summary>
        /// Shrnutí fronty pro text při uzávěrce. Null = EET vypnuté nebo nic neodeslaného.
        /// Pouze čtení — neovlivní frontu ani uzávěrku.
        /// </summary>
        Task<EetQueueDayCloseInfo> GetPendingDeadlineSummaryAsync();

        /// <summary>Interval automatického retry (např. 5 min).</summary>
        TimeSpan BackgroundRetryInterval { get; }

        /// <summary>Čas dalšího plánovaného pokusu background workeru (null = neběží).</summary>
        DateTimeOffset? NextRetryAt { get; }

        /// <summary>Spustí periodický retry (volat jednou po startu MainWindow).</summary>
        void StartBackgroundProcessing();

        void StopBackgroundProcessing();

        /// <summary>
        /// Po ručním odeslání fronty: nastaví odpočet znovu na interval retry
        /// a probudí background wait (aby nestřílel podle starého timeru).
        /// </summary>
        void RescheduleNextRetry();
    }
}
