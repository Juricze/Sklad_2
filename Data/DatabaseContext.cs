using Microsoft.EntityFrameworkCore;
using Sklad_2.Models;
using System;
using System.Diagnostics;
using System.IO;

namespace Sklad_2.Data
{
    public class DatabaseContext : DbContext
    {
        public DbSet<Product> Products { get; set; }
        public DbSet<Receipt> Receipts { get; set; } // New
        public DbSet<ReceiptItem> ReceiptItems { get; set; } // New
        public DbSet<Return> Returns { get; set; }
        public DbSet<ReturnItem> ReturnItems { get; set; }
        public DbSet<VatConfig> VatConfigs { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<StockMovement> StockMovements { get; set; }
        public DbSet<GiftCard> GiftCards { get; set; }
        public DbSet<DailyClose> DailyCloses { get; set; }
        public DbSet<LoyaltyCustomer> LoyaltyCustomers { get; set; }
        public DbSet<ReceiptGiftCardRedemption> ReceiptGiftCardRedemptions { get; set; }
        public DbSet<Brand> Brands { get; set; }
        public DbSet<ProductCategory> ProductCategories { get; set; }

        public DatabaseContext()
        {
            // Default constructor for existing code
        }

        public DatabaseContext(DbContextOptions<DatabaseContext> options) : base(options)
        {
            // Constructor for dependency injection and design-time factory
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Set unique index on GiftCard.Ean
            modelBuilder.Entity<GiftCard>()
                .HasIndex(gc => gc.Ean)
                .IsUnique();

            // Set unique index on LoyaltyCustomer.Email (only when not null)
            modelBuilder.Entity<LoyaltyCustomer>()
                .HasIndex(lc => lc.Email)
                .IsUnique()
                .HasFilter("[Email] IS NOT NULL AND [Email] != ''");

            // Set unique index on LoyaltyCustomer.CardEan (only when not null)
            modelBuilder.Entity<LoyaltyCustomer>()
                .HasIndex(lc => lc.CardEan)
                .IsUnique()
                .HasFilter("[CardEan] IS NOT NULL AND [CardEan] != ''");

            // Configure ReceiptGiftCardRedemption relationship to use GiftCard.Ean as principal key
            modelBuilder.Entity<ReceiptGiftCardRedemption>()
                .HasOne(r => r.GiftCard)
                .WithMany()
                .HasForeignKey(r => r.GiftCardEan)
                .HasPrincipalKey(gc => gc.Ean);

            // Set unique index on Brand.Name
            modelBuilder.Entity<Brand>()
                .HasIndex(b => b.Name)
                .IsUnique();

            // Set unique index on ProductCategory.Name
            modelBuilder.Entity<ProductCategory>()
                .HasIndex(pc => pc.Name)
                .IsUnique();

            // Set unique index on DailyClose.Date to prevent duplicate day closes
            modelBuilder.Entity<DailyClose>()
                .HasIndex(dc => dc.Date)
                .IsUnique();

            // EET text fields are NULL until first attempt / POK — must be optional for SQLite reader
            modelBuilder.Entity<Receipt>(e =>
            {
                e.Property(r => r.EetPok).IsRequired(false);
                e.Property(r => r.EetMessageUuid).IsRequired(false);
                e.Property(r => r.EetErrorMessage).IsRequired(false);
            });
            modelBuilder.Entity<Return>(e =>
            {
                e.Property(r => r.EetPok).IsRequired(false);
                e.Property(r => r.EetMessageUuid).IsRequired(false);
                e.Property(r => r.EetErrorMessage).IsRequired(false);
            });
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            // Only configure if not already configured (for design-time vs runtime)
            if (!optionsBuilder.IsConfigured)
            {
                // Použití LocalApplicationData místo BaseDirectory (EXE složky)
                var localAppDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var dbFolderPath = Path.Combine(localAppDataPath, "Sklad_2_Data");

                try
                {
                    Directory.CreateDirectory(dbFolderPath);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Chyba při vytváření složky pro databázi: {ex.Message}");
                    throw;
                }

                var dbPath = Path.Combine(dbFolderPath, "sklad.db");
                Debug.WriteLine($"Cesta k databázi: {dbPath}");
                optionsBuilder.UseSqlite($"Data Source={dbPath}");
            }
        }
    }
}
