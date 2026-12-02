
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using Sklad_2.Models.Settings;

namespace Sklad_2.Services
{
    public class SettingsService : ISettingsService
    {
        private const string SettingsFileName = "settings.json";
        private string _settingsFilePath;
        private readonly JsonSerializerOptions _jsonSerializerOptions = new() { WriteIndented = true };

        public AppSettings CurrentSettings { get; set; }

        private string GetSettingsFilePath()
        {
            if (string.IsNullOrEmpty(_settingsFilePath))
            {
                var localAppDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var appDataPath = Path.Combine(localAppDataPath, "Sklad_2_Data");
                Directory.CreateDirectory(appDataPath);
                _settingsFilePath = Path.Combine(appDataPath, SettingsFileName);
            }
            return _settingsFilePath;
        }

        public SettingsService()
        {
            CurrentSettings = new AppSettings();
        }

        public async Task LoadSettingsAsync()
        {
            var settingsFilePath = GetSettingsFilePath();
            // NIKDY nenahrazovat CurrentSettings novou instancí — singleton ViewModely
            // (např. NastaveniViewModel.Settings) by držely starou referenci a ukládaly „do vzduchu“.
            CurrentSettings ??= new AppSettings();

            if (File.Exists(settingsFilePath))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(settingsFilePath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    CopySettings(loaded, CurrentSettings);
                    Debug.WriteLine($"Settings loaded. LastSaleLoginDate: {CurrentSettings.LastSaleLoginDate}");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error loading settings: {ex.Message}");
                    CopySettings(new AppSettings(), CurrentSettings);
                }
            }
            else
            {
                CopySettings(new AppSettings(), CurrentSettings);
                Debug.WriteLine("Settings file not found. Using default settings.");
            }
        }

        /// <summary>
        /// Zkopíruje hodnoty ze source do existující target instance (zachová referenci).
        /// </summary>
        private static void CopySettings(AppSettings source, AppSettings target)
        {
            target.ShopName = source.ShopName;
            target.ShopAddress = source.ShopAddress;
            target.CompanyId = source.CompanyId;
            target.VatId = source.VatId;
            target.IsVatPayer = source.IsVatPayer;
            target.PrinterPath = source.PrinterPath;
            target.ScannerPath = source.ScannerPath;
            target.BackupPath = source.BackupPath;
            target.SecondaryBackupPath = source.SecondaryBackupPath;
            target.AllowManualDiscounts = source.AllowManualDiscounts;
            target.LastSaleLoginDate = source.LastSaleLoginDate;
            target.LastDayCloseDate = source.LastDayCloseDate;

            target.Categories ??= new System.Collections.Generic.List<string>();
            target.Categories.Clear();
            if (source.Categories != null)
            {
                foreach (var c in source.Categories)
                    target.Categories.Add(c);
            }

            target.Eet ??= new EetSettings();
            var srcEet = source.Eet ?? new EetSettings();
            target.Eet.IsEnabled = srcEet.IsEnabled;
            target.Eet.Environment = srcEet.Environment;
            target.Eet.EvidenceUnitId = srcEet.EvidenceUnitId;
            target.Eet.CashRegisterId = srcEet.CashRegisterId;
            target.Eet.CertificatePath = srcEet.CertificatePath;
            target.Eet.CertificatePassword = srcEet.CertificatePassword;
            target.Eet.TaxpayerEic = srcEet.TaxpayerEic;
            target.Eet.ResponseTimeoutMs = srcEet.ResponseTimeoutMs;
        }

        public async Task SaveSettingsAsync()
        {
            var settingsFilePath = GetSettingsFilePath();
            var json = JsonSerializer.Serialize(CurrentSettings, _jsonSerializerOptions);
            // Use UTF-8 with BOM for proper encoding of Czech characters
            await File.WriteAllTextAsync(settingsFilePath, json, new System.Text.UTF8Encoding(true));

            // Force flush to disk (important for Win10 compatibility)
            using (var fs = new FileStream(settingsFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.Flush(true); // Force OS to flush buffers
            }

            Debug.WriteLine($"Settings saved and flushed. LastSaleLoginDate: {CurrentSettings.LastSaleLoginDate}");
        }

        public bool IsBackupPathConfigured()
        {
            // Check if path is configured (not empty), don't require it to exist yet
            // The directory will be created during backup if needed
            return !string.IsNullOrWhiteSpace(CurrentSettings.BackupPath);
        }

        public string GetBackupFolderPath()
        {
            // Only return path if explicitly configured by user
            if (IsBackupPathConfigured())
            {
                return Path.Combine(CurrentSettings.BackupPath, "Sklad_2_Data");
            }

            // No fallback - force user to configure backup path
            throw new InvalidOperationException("Backup path is not configured. Please set backup path in Settings.");
        }

        public bool IsSecondaryBackupPathConfigured()
        {
            return !string.IsNullOrWhiteSpace(CurrentSettings.SecondaryBackupPath);
        }

        public string GetSecondaryBackupFolderPath()
        {
            if (IsSecondaryBackupPathConfigured())
            {
                return Path.Combine(CurrentSettings.SecondaryBackupPath, "Sklad_2_Data");
            }

            throw new InvalidOperationException("Secondary backup path is not configured.");
        }
    }
}
