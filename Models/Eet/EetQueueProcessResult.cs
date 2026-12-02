namespace Sklad_2.Models.Eet
{
    /// <summary>Výsledek ručního / automatického průchodu fronty EET.</summary>
    public sealed class EetQueueProcessResult
    {
        public bool EetDisabled { get; init; }
        public bool WasAlreadyRunning { get; init; }
        public int PendingBefore { get; init; }
        public int PendingAfter { get; init; }
        public int OverdueAfter { get; init; }

        public int Remaining => PendingAfter + OverdueAfter;
        public bool ClearedAll => !EetDisabled && !WasAlreadyRunning && PendingBefore > 0 && Remaining == 0;
        public bool MadeProgress => !EetDisabled && !WasAlreadyRunning && Remaining < PendingBefore;
    }
}
