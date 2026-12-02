using Sklad_2.Models.Eet;

namespace Sklad_2.Models.Settings
{
    /// <summary>
    /// Konfigurace EET 2.0 v settings.json. Default: vypnuto — neovlivní prodej.
    /// </summary>
    public class EetSettings
    {
        /// <summary>Master switch. Dokud false, IEetService.SendSaleAsync vrací Skipped.</summary>
        public bool IsEnabled { get; set; }

        /// <summary>Playground (test) nebo Production (ostrý).</summary>
        public EetEnvironment Environment { get; set; } = EetEnvironment.Playground;

        /// <summary>ID evidenční jednotky z DIS+ (id_jednotky).</summary>
        public int EvidenceUnitId { get; set; }

        /// <summary>Označení pokladny (id_pokl), max 20 znaků. Např. SKLAD2-PC1.</summary>
        public string CashRegisterId { get; set; } = "SKLAD2-PC1";

        /// <summary>Absolutní cesta k pokladnímu certifikátu .p12 / .pfx.</summary>
        public string CertificatePath { get; set; }

        /// <summary>Heslo k .p12. Uloženo v settings.json — soubor chraňte ACL / zálohou.</summary>
        public string CertificatePassword { get; set; }

        /// <summary>
        /// EIČ poplatníka (CZ…). Pokud prázdné, bere se z DIČ ve firemních údajích
        /// nebo z CN pokladního certifikátu.
        /// </summary>
        public string TaxpayerEic { get; set; }

        /// <summary>
        /// Mezní doba odezvy v ms (zákon: nejméně 2000). Po překročení → fronta / Uncertain.
        /// </summary>
        public int ResponseTimeoutMs { get; set; } = 5000;
    }
}
