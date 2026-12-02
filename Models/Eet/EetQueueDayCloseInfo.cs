using System;

namespace Sklad_2.Models.Eet
{
    /// <summary>
    /// Shrnutí neodeslané EET fronty pro informativní text při uzávěrce dne.
    /// Null z GetPendingDeadlineSummaryAsync = nic neukazovat (EET vypnuté / prázdná fronta).
    /// </summary>
    public sealed class EetQueueDayCloseInfo
    {
        public int UnsentCount { get; init; }
        public int OverdueCount { get; init; }

        /// <summary>Nejhorejší deadline = první pokus + 48 h.</summary>
        public DateTime EarliestDeadline { get; init; }

        public bool IsPastDeadline => DateTime.Now >= EarliestDeadline;

        public TimeSpan RemainingUntilDeadline
        {
            get
            {
                var remaining = EarliestDeadline - DateTime.Now;
                return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
            }
        }
    }
}
