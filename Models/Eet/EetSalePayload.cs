using System;

namespace Sklad_2.Models.Eet
{
    /// <summary>
    /// Obchodní údaje jedné datové zprávy EET 2.0 (bez SOAP/podpisu).
    /// Mapuje povinné položky XSD TrzbaDataType + hlavičku.
    /// </summary>
    public sealed class EetSalePayload
    {
        /// <summary>UUID datové zprávy (nové při každém pokusu včetně retry).</summary>
        public Guid MessageUuid { get; set; } = Guid.NewGuid();

        /// <summary>true = první pokus o tuto tržbu (i když selhal); false = opakování.</summary>
        public bool IsFirstSend { get; set; } = true;

        /// <summary>Ověřovací mód (overeni=true) — nesplňuje evidenční povinnost.</summary>
        public bool IsVerificationMode { get; set; }

        /// <summary>EIČ poplatníka (CZ + DIČ kmen / RČ / VČP), shodné s certifikátem.</summary>
        public string TaxpayerEic { get; set; } = string.Empty;

        /// <summary>ID evidenční jednotky z DIS+.</summary>
        public int EvidenceUnitId { get; set; }

        /// <summary>Označení pokladního zařízení (1–20 znaků dle XSD).</summary>
        public string CashRegisterId { get; set; } = string.Empty;

        /// <summary>Pořadové číslo tržby (typicky FormattedReceiptNumber), max 25 znaků.</summary>
        public string SequenceNumber { get; set; } = string.Empty;

        /// <summary>Datum a čas uskutečnění tržby (lokální, bez zlomků sekund).</summary>
        public DateTimeOffset SaleDateTime { get; set; }

        /// <summary>Celková částka v Kč (2 desetinná místa).</summary>
        public decimal TotalAmount { get; set; }

        /// <summary>Volitelně: platby určené k následnému čerpání (prodej poukazu).</summary>
        public decimal? AmountForLaterRedemption { get; set; }

        /// <summary>Volitelně: následné čerpání / zúčtování (uplatnění poukazu).</summary>
        public decimal? AmountRedeemed { get; set; }
    }
}
