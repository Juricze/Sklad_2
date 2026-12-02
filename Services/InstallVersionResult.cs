namespace Sklad_2.Services
{
    /// <summary>Výsledek instalace update/downgrade (nikdy nemá shodit UI — volající zobrazí dialog).</summary>
    public sealed class InstallVersionResult
    {
        public bool Success { get; init; }
        public string ErrorMessage { get; init; }
        public bool BlockedBySchema { get; init; }

        public static InstallVersionResult Ok() => new() { Success = true };

        public static InstallVersionResult Fail(string message, bool blockedBySchema = false) =>
            new() { Success = false, ErrorMessage = message, BlockedBySchema = blockedBySchema };
    }
}
