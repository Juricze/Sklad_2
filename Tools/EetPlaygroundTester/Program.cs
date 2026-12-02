using System.Security.Cryptography.X509Certificates;
using Sklad_2.Models.Eet;
using Sklad_2.Models.Settings;
using Sklad_2.Services;
using Sklad_2.Services.Eet;

/// <summary>
/// Lokální smoke test proti EET playground.
/// Použití: dotnet run --project Tools/EetPlaygroundTester
/// </summary>
var repoRoot = FindRepoRoot();
var certPath = Path.Combine(repoRoot, "Tools", "EetPlayground", "certs", "CA_EET-Playground-CZ00000019.p12");
var password = File.ReadAllText(Path.Combine(repoRoot, "Tools", "EetPlayground", "certs", "password_pokladni_cert_playground.txt")).Trim();

if (!File.Exists(certPath))
{
    Console.Error.WriteLine("Chybí playground certifikát: " + certPath);
    return 1;
}

Console.WriteLine("Certifikát: " + certPath);
Console.WriteLine("Heslo načteno (" + password.Length + " znaků).");

// Ověř, že .p12 jde otevřít
using (var cert = new X509Certificate2(certPath, password, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet))
{
    Console.WriteLine("Subject: " + cert.Subject);
    Console.WriteLine("HasPrivateKey: " + cert.HasPrivateKey);
}

var settings = new AppSettings
{
    VatId = "CZ00000019",
    Eet = new EetSettings
    {
        IsEnabled = true,
        Environment = EetEnvironment.Playground,
        EvidenceUnitId = 303,
        CashRegisterId = "SKLAD2-TEST",
        CertificatePath = certPath,
        CertificatePassword = password,
        TaxpayerEic = "CZ00000019",
        ResponseTimeoutMs = 10000
    }
};

var settingsService = new StubSettings(settings);
using var eet = new EetService(settingsService);

Console.WriteLine();
Console.WriteLine("=== 1) Ověřovací mód (overeni=true) ===");
var verify = await eet.TestConnectionAsync();
PrintResult(verify);

Console.WriteLine();
Console.WriteLine("=== 2) Ostrý mód na playground (testová tržba) ===");
var sale = new EetSalePayload
{
    MessageUuid = Guid.NewGuid(),
    IsFirstSend = true,
    IsVerificationMode = false,
    TaxpayerEic = "CZ00000019",
    EvidenceUnitId = 303,
    CashRegisterId = "SKLAD2-TEST",
    SequenceNumber = "U0001/2026",
    SaleDateTime = DateTimeOffset.Now,
    TotalAmount = 121.00m
};
var send = await eet.SendSaleAsync(sale);
PrintResult(send);

var ok = (verify.Success || verify.ErrorCode == 0) && send.Success && !string.IsNullOrEmpty(send.Pok);
Console.WriteLine();
Console.WriteLine(ok ? "PASS — playground komunikace OK." : "FAIL — zkontroluj výstup výše.");
return ok ? 0 : 2;

static void PrintResult(EetSendResult r)
{
    Console.WriteLine($"  Success={r.Success} Status={r.Status} Skipped={r.WasSkipped}");
    Console.WriteLine($"  UUID={r.MessageUuid}");
    Console.WriteLine($"  POK={r.Pok} PlaygroundPok={r.IsPlaygroundPok}");
    Console.WriteLine($"  ErrorCode={r.ErrorCode} Message={r.ErrorMessage}");
    Console.WriteLine($"  TxId={r.TransactionId}");
    if (r.Warnings.Count > 0)
        Console.WriteLine("  Warnings: " + string.Join("; ", r.Warnings));
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Sklad_2.csproj")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

file sealed class StubSettings : ISettingsService
{
    public StubSettings(AppSettings settings) => CurrentSettings = settings;
    public AppSettings CurrentSettings { get; set; }
    public Task LoadSettingsAsync() => Task.CompletedTask;
    public Task SaveSettingsAsync() => Task.CompletedTask;
    public bool IsBackupPathConfigured() => false;
    public string GetBackupFolderPath() => throw new NotSupportedException();
    public bool IsSecondaryBackupPathConfigured() => false;
    public string GetSecondaryBackupFolderPath() => throw new NotSupportedException();
}
