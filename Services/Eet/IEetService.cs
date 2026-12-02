using System.Threading;
using System.Threading.Tasks;
using Sklad_2.Models.Eet;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// EET 2.0 klient. Volání NESMÍ vyhodit výjimku ven — vždy vrací <see cref="EetSendResult"/>.
    ///
    /// Doporučená posloupnost v prodeji (fáze 2):
    /// 1) CompleteSaleAsync (DB commit) → máme ReceiptId
    /// 2) EET SendSaleAsync (timeout / chyba → Pending fronta, prodej pokračuje)
    /// 3) PrintReceiptAsync (+ volitelně POK)
    /// 4) IsCheckoutSuccessful = true
    /// </summary>
    public interface IEetService
    {
        /// <summary>True pokud je EET zapnuté v nastavení a konfigurace vypadá použitelně.</summary>
        bool IsEnabled { get; }

        /// <summary>Odešle evidovanou tržbu (ostrý nebo ověřovací mód dle payloadu).</summary>
        Task<EetSendResult> SendSaleAsync(EetSalePayload payload, CancellationToken cancellationToken = default);

        /// <summary>
        /// Rychlý test spojení: ověřovací mód (overeni=true) s minimální platnou zprávou.
        /// Nesplňuje evidenční povinnost.
        /// </summary>
        Task<EetSendResult> TestConnectionAsync(CancellationToken cancellationToken = default);
    }
}
