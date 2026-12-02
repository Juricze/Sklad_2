using System;
using System.Collections.Generic;

namespace Sklad_2.Models.Eet
{
    /// <summary>
    /// Výsledek jednoho pokusu o odeslání datové zprávy. Nikdy by neměl shodit prodej.
    /// </summary>
    public sealed class EetSendResult
    {
        public bool Success { get; init; }

        /// <summary>EET je vypnuté v nastavení — nic se neodesílalo.</summary>
        public bool WasSkipped { get; init; }

        public EetRegistrationStatus Status { get; init; }

        public Guid MessageUuid { get; init; }

        /// <summary>Potvrzovací kód (POK). Na playground končí -ff.</summary>
        public string Pok { get; init; }

        public bool IsPlaygroundPok { get; init; }

        public int? ErrorCode { get; init; }

        public string ErrorMessage { get; init; }

        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        /// <summary>Trasovací hlavička odpovědi FS (pokud přišla).</summary>
        public string TransactionId { get; init; }

        public string RawResponseXml { get; init; }

        public static EetSendResult Skipped() => new()
        {
            Success = true,
            WasSkipped = true,
            Status = EetRegistrationStatus.Disabled,
            ErrorMessage = "EET je vypnuté."
        };

        /// <param name="pok">POK z potvrzení; u ověřovacího módu (kód 0) může být null.</param>
        public static EetSendResult Accepted(Guid uuid, string pok, bool playground, IReadOnlyList<string> warnings = null, string transactionId = null, string raw = null)
            => new()
            {
                Success = true,
                Status = EetRegistrationStatus.Accepted,
                MessageUuid = uuid,
                Pok = pok,
                IsPlaygroundPok = playground || (!string.IsNullOrEmpty(pok) && pok.EndsWith("-ff", StringComparison.OrdinalIgnoreCase)),
                Warnings = warnings ?? Array.Empty<string>(),
                TransactionId = transactionId,
                RawResponseXml = raw
            };

        public static EetSendResult Rejected(Guid uuid, int? code, string message, string transactionId = null, string raw = null)
            => new()
            {
                Success = false,
                Status = EetRegistrationStatus.Rejected,
                MessageUuid = uuid,
                ErrorCode = code,
                ErrorMessage = message,
                TransactionId = transactionId,
                RawResponseXml = raw
            };

        public static EetSendResult Uncertain(Guid uuid, string message, string transactionId = null)
            => new()
            {
                Success = false,
                Status = EetRegistrationStatus.Uncertain,
                MessageUuid = uuid,
                ErrorMessage = message,
                TransactionId = transactionId
            };
    }
}
