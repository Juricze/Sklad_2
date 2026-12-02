using Microsoft.EntityFrameworkCore;
using Sklad_2.Data;
using Sklad_2.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Sklad_2.Services
{
    public class SqliteDataService : IDataService
    {
        private readonly IDbContextFactory<DatabaseContext> _contextFactory;

        public SqliteDataService(IDbContextFactory<DatabaseContext> contextFactory)
        {
            _contextFactory = contextFactory;
        }

        public async Task AddProductAsync(Product product)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.Products.AddAsync(product);
            await context.SaveChangesAsync();
        }

        public async Task<Product> GetProductAsync(string ean)
        {
            using var context = _contextFactory.CreateDbContext();
            // Use AsNoTracking to prevent entity tracking issues when used across contexts
            // Include Brand and ProductCategory for navigation properties
            return await context.Products
                .Include(p => p.Brand)
                .Include(p => p.ProductCategory)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Ean == ean);
        }

        public async Task<List<Product>> GetProductsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            // Include Brand and ProductCategory for navigation properties (BrandName, CategoryName)
            return await context.Products
                .Include(p => p.Brand)
                .Include(p => p.ProductCategory)
                .ToListAsync();
        }

        public async Task UpdateProductAsync(Product product)
        {
            using var context = _contextFactory.CreateDbContext();
            context.Products.Update(product);
            await context.SaveChangesAsync();
        }

        public async Task<(bool Success, string ErrorMessage)> CompleteSaleAsync(Receipt receipt, List<Product> productsToUpdate, string userName)
        {
            // Retry logic for Win10 SQLite file locking issues
            int maxRetries = 3;
            int retryDelayMs = 100;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    return await CompleteSaleInternalAsync(receipt, productsToUpdate, userName);
                }
                catch (DbUpdateException) when (attempt < maxRetries - 1)
                {
                    // Wait before retry (SQLite may be temporarily locked)
                    await Task.Delay(retryDelayMs);
                    retryDelayMs *= 2; // Exponential backoff
                }
            }

            // Final attempt without catch
            return await CompleteSaleInternalAsync(receipt, productsToUpdate, userName);
        }

        private async Task<(bool Success, string ErrorMessage)> CompleteSaleInternalAsync(Receipt receipt, List<Product> productsToUpdate, string userName)
        {
            using var context = _contextFactory.CreateDbContext();
            using var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                Debug.WriteLine($"[SALE] Starting sale transaction for receipt {receipt.ReceiptYear}/{receipt.ReceiptSequence}");
                Debug.WriteLine($"[SALE] Receipt items count: {receipt.Items?.Count ?? 0}");
                Debug.WriteLine($"[SALE] Products to update count: {productsToUpdate?.Count ?? 0}");

                await context.Receipts.AddAsync(receipt);
                Debug.WriteLine($"[SALE] Receipt added to context");

                // Track stock changes before updating
                var stockChanges = new Dictionary<string, (Product product, int oldStock)>();
                foreach (var product in productsToUpdate)
                {
                    Debug.WriteLine($"[SALE] Processing product: EAN={product?.Ean}, Name={product?.Name}");
                    var originalProduct = await context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Ean == product.Ean);
                    if (originalProduct != null)
                    {
                        stockChanges[product.Ean] = (product, originalProduct.StockQuantity);
                    }

                    // CRITICAL: Clear navigation properties to prevent EF tracking conflicts
                    // If multiple products share the same Brand/Category, EF would try to track them multiple times
                    // This is a safety net - callers should also clear these, but we ensure it here
                    product.Brand = null;
                    product.ProductCategory = null;

                    context.Products.Update(product);
                }

                Debug.WriteLine($"[SALE] Saving receipt and products...");
                await context.SaveChangesAsync();
                Debug.WriteLine($"[SALE] Receipt and products saved. Receipt ID: {receipt.ReceiptId}");

                // Create stock movement records for each product sold
                Debug.WriteLine($"[SALE] Creating stock movements for {stockChanges.Count} products");
                foreach (var kvp in stockChanges)
                {
                    var product = kvp.Value.product;
                    var oldStock = kvp.Value.oldStock;
                    var quantityChange = product.StockQuantity - oldStock;

                    Debug.WriteLine($"[SALE] Stock movement: EAN={product?.Ean}, Name={product?.Name}, Change={quantityChange}");

                    var stockMovement = new StockMovement
                    {
                        ProductEan = product.Ean ?? string.Empty,
                        ProductName = product.Name ?? string.Empty,
                        MovementType = StockMovementType.Sale,
                        QuantityChange = quantityChange,
                        StockBefore = oldStock,
                        StockAfter = product.StockQuantity,
                        Timestamp = DateTime.Now,
                        UserName = userName ?? "Neznámý",
                        Notes = $"Prodej (účtenka {receipt.ReceiptYear}/{receipt.ReceiptSequence})",
                        ReferenceId = receipt.ReceiptId
                    };
                    await context.StockMovements.AddAsync(stockMovement);
                }

                Debug.WriteLine($"[SALE] Saving stock movements...");
                await context.SaveChangesAsync();
                Debug.WriteLine($"[SALE] Stock movements saved");

                Debug.WriteLine($"[SALE] Committing transaction...");
                await transaction.CommitAsync();
                Debug.WriteLine($"[SALE] Transaction committed successfully!");

                return (true, null);
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync();
                Debug.WriteLine($"[SALE ERROR] DbUpdateException: {ex.Message}");
                Debug.WriteLine($"[SALE ERROR] InnerException: {ex.InnerException?.Message}");
                Debug.WriteLine($"[SALE ERROR] StackTrace: {ex.StackTrace}");
                return (false, $"Chyba databáze: {ex.InnerException?.Message ?? ex.Message}");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                Debug.WriteLine($"[SALE ERROR] Exception Type: {ex.GetType().Name}");
                Debug.WriteLine($"[SALE ERROR] Message: {ex.Message}");
                Debug.WriteLine($"[SALE ERROR] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[SALE ERROR] InnerException: {ex.InnerException.Message}");
                }
                return (false, $"Neočekávaná chyba: {ex.Message}");
            }
        }

        public async Task DeleteProductAsync(string ean)
        {
            using var context = _contextFactory.CreateDbContext();
            var product = await context.Products.FirstOrDefaultAsync(p => p.Ean == ean);
            if (product != null)
            {
                context.Products.Remove(product);
                await context.SaveChangesAsync();
            }
        }

        public async Task SaveReceiptAsync(Receipt receipt)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.Receipts.AddAsync(receipt);
            await context.SaveChangesAsync();
        }

        public async Task<List<Receipt>> GetReceiptsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Receipts
                                .AsNoTracking()
                                .Include(r => r.Items)
                                .Include(r => r.RedeemedGiftCards)
                                .ToListAsync();
        }

        public async Task<List<Receipt>> GetReceiptsAsync(DateTime startDate, DateTime endDate)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Receipts
                                .AsNoTracking()
                                .Include(r => r.Items)
                                .Include(r => r.RedeemedGiftCards)
                                .Where(r => r.SaleDate >= startDate && r.SaleDate <= endDate)
                                .ToListAsync();
        }

        public async Task<Receipt> GetReceiptByIdAsync(int receiptId)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Receipts
                                 .Include(r => r.Items)
                                 .Include(r => r.RedeemedGiftCards)
                                 .FirstOrDefaultAsync(r => r.ReceiptId == receiptId);
        }

        public async Task<Receipt> GetReceiptBySequenceAndYearAsync(int receiptSequence, int receiptYear)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Receipts
                                 .Include(r => r.Items)
                                 .Include(r => r.RedeemedGiftCards)
                                 .FirstOrDefaultAsync(r => r.ReceiptSequence == receiptSequence && r.ReceiptYear == receiptYear);
        }

        public async Task DeleteReceiptAsync(int receiptId)
        {
            using var context = _contextFactory.CreateDbContext();
            var receipt = await context.Receipts
                                       .Include(r => r.Items)
                                       .Include(r => r.RedeemedGiftCards)
                                       .FirstOrDefaultAsync(r => r.ReceiptId == receiptId);
            if (receipt != null)
            {
                context.Receipts.Remove(receipt);
                await context.SaveChangesAsync();
            }
        }

        public async Task<int> GetNextReceiptSequenceAsync(int year)
        {
            using var context = _contextFactory.CreateDbContext();
            var maxSequence = await context.Receipts
                                           .Where(r => r.ReceiptYear == year)
                                           .MaxAsync(r => (int?)r.ReceiptSequence);
            return (maxSequence ?? 0) + 1;
        }

        public async Task<int> GetNextReturnSequenceAsync(int year)
        {
            using var context = _contextFactory.CreateDbContext();
            var maxSequence = await context.Returns
                                           .Where(r => r.ReturnYear == year)
                                           .MaxAsync(r => (int?)r.ReturnSequence);
            return (maxSequence ?? 0) + 1;
        }

        public async Task SaveReturnAsync(Return returnDocument)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.Returns.AddAsync(returnDocument);
            await context.SaveChangesAsync();
        }

        public async Task<List<Return>> GetReturnsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            var returns = await context.Returns.AsNoTracking().Include(r => r.Items).ToListAsync();
            await PopulateOriginalReceiptNumbersAsync(context, returns);
            return returns;
        }

        public async Task<List<Return>> GetReturnsAsync(DateTime startDate, DateTime endDate)
        {
            using var context = _contextFactory.CreateDbContext();
            var returns = await context.Returns.AsNoTracking().Include(r => r.Items)
                .Where(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate)
                .ToListAsync();
            await PopulateOriginalReceiptNumbersAsync(context, returns);
            return returns;
        }

        /// <summary>
        /// Doplní uživatelské číslo účtenky (U0001/2025). OriginalReceiptId zůstává interní PK.
        /// </summary>
        private static async Task PopulateOriginalReceiptNumbersAsync(DatabaseContext context, List<Return> returns)
        {
            if (returns == null || returns.Count == 0) return;

            var ids = returns.Select(r => r.OriginalReceiptId).Distinct().ToList();
            var map = await context.Receipts.AsNoTracking()
                .Where(r => ids.Contains(r.ReceiptId))
                .Select(r => new { r.ReceiptId, r.ReceiptSequence, r.ReceiptYear })
                .ToDictionaryAsync(x => x.ReceiptId, x => $"U{x.ReceiptSequence:D4}/{x.ReceiptYear}");

            foreach (var ret in returns)
            {
                if (map.TryGetValue(ret.OriginalReceiptId, out var formatted))
                    ret.OriginalReceiptNumberFormatted = formatted;
            }
        }

        public async Task<int> GetTotalReturnedQuantityForProductOnReceiptAsync(int originalReceiptId, string productEan)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.ReturnItems
                                 .Join(context.Returns,
                                       ri => ri.ReturnId,
                                       r => r.ReturnId,
                                       (ri, r) => new { ReturnItem = ri, Return = r })
                                 .Where(x => x.Return.OriginalReceiptId == originalReceiptId && x.ReturnItem.ProductEan == productEan)
                                 .SumAsync(x => x.ReturnItem.ReturnedQuantity);
        }

        public async Task<List<VatConfig>> GetVatConfigsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.VatConfigs.ToListAsync();
        }

        public async Task SaveVatConfigsAsync(IEnumerable<VatConfig> vatConfigs)
        {
            using var context = _contextFactory.CreateDbContext();
            foreach (var config in vatConfigs)
            {
                var existing = await context.VatConfigs.FindAsync(config.CategoryName);
                if (existing != null)
                {
                    existing.Rate = config.Rate;
                }
                else
                {
                    context.VatConfigs.Add(config);
                }
            }
            await context.SaveChangesAsync();
        }

        // Category Management
        public async Task<int> GetProductCountByCategoryAsync(string categoryName)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Products.CountAsync(p => p.Category == categoryName);
        }

        public async Task UpdateProductsCategoryAsync(string oldCategoryName, string newCategoryName)
        {
            using var context = _contextFactory.CreateDbContext();
            var products = await context.Products.Where(p => p.Category == oldCategoryName).ToListAsync();
            foreach (var product in products)
            {
                product.Category = newCategoryName;
            }
            await context.SaveChangesAsync();
        }

        public async Task DeleteVatConfigAsync(string categoryName)
        {
            using var context = _contextFactory.CreateDbContext();
            var config = await context.VatConfigs.FindAsync(categoryName);
            if (config != null)
            {
                context.VatConfigs.Remove(config);
                await context.SaveChangesAsync();
            }
        }

        // User Management
        public async Task<List<User>> GetAllUsersAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Users.AsNoTracking().ToListAsync();
        }

        public async Task<User> GetUserByUsernameAsync(string username)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Users.FirstOrDefaultAsync(u => u.Username == username);
        }

        public async Task CreateUserAsync(User user)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.Users.AddAsync(user);
            await context.SaveChangesAsync();
        }

        public async Task UpdateUserAsync(User user)
        {
            using var context = _contextFactory.CreateDbContext();
            context.Users.Update(user);
            await context.SaveChangesAsync();
        }

        public async Task SetUserActiveAsync(int userId, bool isActive)
        {
            using var context = _contextFactory.CreateDbContext();
            var user = await context.Users.FindAsync(userId);
            if (user != null)
            {
                user.IsActive = isActive;
                await context.SaveChangesAsync();
            }
        }

        public async Task DeleteUserAsync(int userId)
        {
            using var context = _contextFactory.CreateDbContext();
            var user = await context.Users.FindAsync(userId);
            if (user != null)
            {
                context.Users.Remove(user);
                await context.SaveChangesAsync();
            }
        }

        // Stock Movements
        public async Task AddStockMovementAsync(StockMovement movement)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.StockMovements.AddAsync(movement);
            await context.SaveChangesAsync();
        }

        public async Task<List<StockMovement>> GetStockMovementsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.StockMovements
                .OrderByDescending(sm => sm.Timestamp)
                .ToListAsync();
        }

        public async Task<List<StockMovement>> GetStockMovementsAsync(DateTime startDate, DateTime endDate)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.StockMovements
                .Where(sm => sm.Timestamp >= startDate && sm.Timestamp <= endDate)
                .OrderByDescending(sm => sm.Timestamp)
                .ToListAsync();
        }

        public async Task<List<StockMovement>> GetStockMovementsByProductAsync(string productEan)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.StockMovements
                .Where(sm => sm.ProductEan == productEan)
                .OrderByDescending(sm => sm.Timestamp)
                .ToListAsync();
        }

        public async Task<List<StockMovement>> GetStockMovementsByTypeAsync(StockMovementType movementType)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.StockMovements
                .Where(sm => sm.MovementType == movementType)
                .OrderByDescending(sm => sm.Timestamp)
                .ToListAsync();
        }

        // Gift Cards
        public async Task<GiftCard> GetGiftCardByEanAsync(string ean)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.GiftCards.FirstOrDefaultAsync(gc => gc.Ean == ean);
        }

        public async Task<List<GiftCard>> GetAllGiftCardsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.GiftCards
                .OrderByDescending(gc => gc.Id)
                .ToListAsync();
        }

        public async Task<List<GiftCard>> GetGiftCardsByStatusAsync(GiftCardStatus status)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.GiftCards
                .Where(gc => gc.Status == status)
                .OrderByDescending(gc => gc.Id)
                .ToListAsync();
        }

        public async Task AddGiftCardAsync(GiftCard giftCard)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.GiftCards.AddAsync(giftCard);
            await context.SaveChangesAsync();
        }

        public async Task UpdateGiftCardAsync(GiftCard giftCard)
        {
            using var context = _contextFactory.CreateDbContext();
            context.GiftCards.Update(giftCard);
            await context.SaveChangesAsync();
        }

        public async Task DeleteGiftCardAsync(string ean)
        {
            using var context = _contextFactory.CreateDbContext();
            var giftCard = await context.GiftCards.FirstOrDefaultAsync(gc => gc.Ean == ean);
            if (giftCard != null)
            {
                context.GiftCards.Remove(giftCard);
                await context.SaveChangesAsync();
            }
        }

        // Brands
        public async Task<List<Brand>> GetBrandsAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Brands
                .OrderBy(b => b.Name)
                .ToListAsync();
        }

        public async Task<Brand> GetBrandByIdAsync(int id)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Brands.FindAsync(id);
        }

        public async Task<Brand> GetBrandByNameAsync(string name)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Brands.FirstOrDefaultAsync(b => b.Name == name);
        }

        public async Task AddBrandAsync(Brand brand)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.Brands.AddAsync(brand);
            await context.SaveChangesAsync();
        }

        public async Task UpdateBrandAsync(Brand brand)
        {
            using var context = _contextFactory.CreateDbContext();
            context.Brands.Update(brand);
            await context.SaveChangesAsync();
        }

        public async Task DeleteBrandAsync(int id)
        {
            using var context = _contextFactory.CreateDbContext();
            var brand = await context.Brands.FindAsync(id);
            if (brand != null)
            {
                context.Brands.Remove(brand);
                await context.SaveChangesAsync();
            }
        }

        public async Task<int> GetProductCountByBrandIdAsync(int brandId)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Products.CountAsync(p => p.BrandId == brandId);
        }

        // Product Categories
        public async Task<List<ProductCategory>> GetProductCategoriesAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.ProductCategories
                .OrderBy(pc => pc.Name)
                .ToListAsync();
        }

        public async Task<ProductCategory> GetProductCategoryByIdAsync(int id)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.ProductCategories.FindAsync(id);
        }

        public async Task<ProductCategory> GetProductCategoryByNameAsync(string name)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.ProductCategories.FirstOrDefaultAsync(pc => pc.Name == name);
        }

        public async Task AddProductCategoryAsync(ProductCategory category)
        {
            using var context = _contextFactory.CreateDbContext();
            await context.ProductCategories.AddAsync(category);
            await context.SaveChangesAsync();
        }

        public async Task UpdateProductCategoryAsync(ProductCategory category)
        {
            using var context = _contextFactory.CreateDbContext();
            context.ProductCategories.Update(category);
            await context.SaveChangesAsync();
        }

        public async Task DeleteProductCategoryAsync(int id)
        {
            using var context = _contextFactory.CreateDbContext();
            var category = await context.ProductCategories.FindAsync(id);
            if (category != null)
            {
                context.ProductCategories.Remove(category);
                await context.SaveChangesAsync();
            }
        }

        public async Task<int> GetProductCountByCategoryIdAsync(int categoryId)
        {
            using var context = _contextFactory.CreateDbContext();
            return await context.Products.CountAsync(p => p.ProductCategoryId == categoryId);
        }
    }
}