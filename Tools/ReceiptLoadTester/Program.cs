using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Collections.ObjectModel;

var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sklad_2_Data", "sklad.db");
Console.WriteLine("DB: " + path);

var options = new DbContextOptionsBuilder<Ctx>().UseSqlite($"Data Source={path}").LogTo(Console.WriteLine, Microsoft.Extensions.Logging.LogLevel.Information).Options;
using var ctx = new Ctx(options);

var start = DateTime.Today;
var end = DateTime.Today.AddDays(1).AddTicks(-1);
try
{
    Console.WriteLine("--- Receipts only ---");
    var a = ctx.Receipts.AsNoTracking().Where(r => r.SaleDate >= start && r.SaleDate <= end).ToList();
    Console.WriteLine("OK receipts-only " + a.Count);

    Console.WriteLine("--- With Items ---");
    var b = ctx.Receipts.AsNoTracking().Include(r => r.Items).Where(r => r.SaleDate >= start && r.SaleDate <= end).ToList();
    Console.WriteLine("OK with items " + b.Count + " items=" + b.FirstOrDefault()?.Items?.Count);

    Console.WriteLine("--- With Items + RedeemedGiftCards ---");
    var c = ctx.Receipts.AsNoTracking().Include(r => r.Items).Include(r => r.RedeemedGiftCards).Where(r => r.SaleDate >= start && r.SaleDate <= end).ToList();
    Console.WriteLine("OK full " + c.Count);
}
catch (Exception ex)
{
    Console.WriteLine("FAIL: " + ex.Message);
    Console.WriteLine(ex.InnerException?.Message);
    while (ex.InnerException != null) { ex = ex.InnerException; Console.WriteLine("INNER: " + ex.Message); }
}

public class Ctx : DbContext
{
    public Ctx(DbContextOptions<Ctx> o) : base(o) {}
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptItem> ReceiptItems => Set<ReceiptItem>();
    public DbSet<ReceiptGiftCardRedemption> ReceiptGiftCardRedemptions => Set<ReceiptGiftCardRedemption>();
}

public class Receipt
{
    [Key] public int ReceiptId { get; set; }
    public int ReceiptYear { get; set; }
    public int ReceiptSequence { get; set; }
    public DateTime SaleDate { get; set; }
    public decimal TotalAmount { get; set; }
    public string PaymentMethod { get; set; }
    public decimal CashAmount { get; set; }
    public decimal CardAmount { get; set; }
    public string ShopName { get; set; }
    public string ShopAddress { get; set; }
    public string SellerName { get; set; }
    public string CompanyId { get; set; }
    public string VatId { get; set; }
    public bool IsVatPayer { get; set; }
    public decimal TotalAmountWithoutVat { get; set; }
    public decimal TotalVatAmount { get; set; }
    public decimal ReceivedAmount { get; set; }
    public decimal ChangeAmount { get; set; }
    public bool IsStorno { get; set; }
    public int? OriginalReceiptId { get; set; }
    public bool ContainsGiftCardSale { get; set; }
    public decimal GiftCardSaleAmount { get; set; }
    public bool ContainsGiftCardRedemption { get; set; }
    public decimal GiftCardRedemptionAmount { get; set; }
    public string RedeemedGiftCardEan { get; set; }
    public bool HasLoyaltyDiscount { get; set; }
    public int? LoyaltyCustomerId { get; set; }
    public string LoyaltyCustomerContact { get; set; }
    public decimal LoyaltyDiscountPercent { get; set; }
    public decimal LoyaltyDiscountAmount { get; set; }
    public int EetStatus { get; set; }
    public string EetPok { get; set; }
    public string EetMessageUuid { get; set; }
    public DateTime? EetFirstAttemptAt { get; set; }
    public DateTime? EetLastAttemptAt { get; set; }
    public int EetAttemptCount { get; set; }
    public string EetErrorMessage { get; set; } = null!;
    public ObservableCollection<ReceiptItem> Items { get; set; }
    public ICollection<ReceiptGiftCardRedemption> RedeemedGiftCards { get; set; }
}

public class ReceiptItem
{
    [Key] public int ReceiptItemId { get; set; }
    public int ReceiptId { get; set; }
    public string ProductEan { get; set; }
    public string ProductName { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public decimal VatRate { get; set; }
    public decimal PriceWithoutVat { get; set; }
    public decimal VatAmount { get; set; }
    public decimal? DiscountPercent { get; set; }
    public decimal OriginalUnitPrice { get; set; }
    public string DiscountReason { get; set; }
}

public class ReceiptGiftCardRedemption
{
    [Key] public int Id { get; set; }
    public int ReceiptId { get; set; }
    public string GiftCardEan { get; set; }
    public decimal RedeemedAmount { get; set; }
}

