namespace Sklad_2.Models.Eet
{
    /// <summary>
    /// Stav evidence tržby vůči EET (pro budoucí sloupce na Receipt/Return — fáze 2).
    /// </summary>
    public enum EetRegistrationStatus
    {
        /// <summary>EET je vypnuté — tržba se neeviduje.</summary>
        Disabled = 0,

        /// <summary>Čeká na odeslání / ve frontě (offline, timeout, retry).</summary>
        Pending = 1,

        /// <summary>Úspěšně přijato, máme POK.</summary>
        Accepted = 2,

        /// <summary>Server trvale odmítl (kritická chyba) — vyžaduje zásah.</summary>
        Rejected = 3,

        /// <summary>Nejasný výsledek (timeout / žádná odpověď) — opakovat s prvni_zaslani=false.</summary>
        Uncertain = 4,

        /// <summary>Překročeno 48 h bez POK.</summary>
        Overdue = 5
    }
}
