using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sklad_2.Models.Eet;
using Sklad_2.Models.Settings;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// EET 2.0 SOAP klient. Defaultně vypnutý — neovlivní prodej, dokud se nezapne v nastavení.
    /// </summary>
    public sealed class EetService : IEetService, IDisposable
    {
        private readonly ISettingsService _settingsService;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;
        private X509Certificate2 _cachedCertificate;
        private string _cachedCertPath;
        private string _cachedCertPassword;

        public EetService(ISettingsService settingsService)
            : this(settingsService, CreateDefaultHttpClient(), ownsHttpClient: true)
        {
        }

        /// <summary>Pro unit testy — injektovatelný HttpClient.</summary>
        public EetService(ISettingsService settingsService, HttpClient httpClient, bool ownsHttpClient = false)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _ownsHttpClient = ownsHttpClient;
        }

        public bool IsEnabled
        {
            get
            {
                var s = _settingsService.CurrentSettings?.Eet;
                return s != null && s.IsEnabled;
            }
        }

        public async Task<EetSendResult> SendSaleAsync(EetSalePayload payload, CancellationToken cancellationToken = default)
        {
            if (payload == null)
                return EetSendResult.Uncertain(Guid.Empty, "Payload je null.");

            var settings = _settingsService.CurrentSettings?.Eet;
            if (settings == null || !settings.IsEnabled)
                return EetSendResult.Skipped();

            try
            {
                return await SendInternalAsync(payload, settings, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] Neočekávaná chyba: {ex}");
                return EetSendResult.Uncertain(payload.MessageUuid, "Neočekávaná chyba EET: " + ex.Message);
            }
        }

        public async Task<EetSendResult> TestConnectionAsync(CancellationToken cancellationToken = default)
        {
            var settings = _settingsService.CurrentSettings?.Eet
                ?? throw new InvalidOperationException("EET nastavení chybí.");

            // Pořadí kontrol: nejdřív certifikát (z něj bereme EIČ), pak jednotka / pokladna
            if (string.IsNullOrWhiteSpace(settings.CertificatePath) || !File.Exists(settings.CertificatePath))
                return EetSendResult.Rejected(Guid.Empty, null,
                    "Pokladní certifikát (.p12) nebyl nalezen. Klikněte „Vybrat certifikát…“.");

            if (string.IsNullOrWhiteSpace(settings.CertificatePassword))
                return EetSendResult.Rejected(Guid.Empty, null,
                    "Chybí heslo k certifikátu. Vyplňte heslo (playground: aaaa1111) a uložte / znovu otestujte.");

            string eicFromCert = null;
            try
            {
                var cert = LoadCertificate(settings);
                eicFromCert = GetCommonName(cert);
                if (!string.IsNullOrWhiteSpace(eicFromCert) && eicFromCert.StartsWith("CZ", StringComparison.OrdinalIgnoreCase))
                {
                    settings.TaxpayerEic = eicFromCert; // doplň do nastavení pro další odesílání
                }
            }
            catch (CryptographicException ex)
            {
                return EetSendResult.Rejected(Guid.Empty, null,
                    "Nelze otevřít .p12 — zkontrolujte heslo. (" + ex.Message + ")");
            }
            catch (Exception ex)
            {
                return EetSendResult.Rejected(Guid.Empty, null,
                    "Chyba při načtení certifikátu: " + ex.Message);
            }

            var eic = ResolveTaxpayerEic(settings) ?? eicFromCert;
            if (string.IsNullOrWhiteSpace(eic))
            {
                return EetSendResult.Rejected(Guid.Empty, null,
                    "Nelze odvodit EIČ. Vyplňte pole „EIČ poplatníka“ (playground: CZ00000019), " +
                    "nebo DIČ ve Firemních údajích. U živnostníka bez DIČ je EIČ obvykle v certifikátu (CN).");
            }

            if (settings.EvidenceUnitId < 1)
                return EetSendResult.Rejected(Guid.Empty, null, "Není nastaveno ID evidenční jednotky (např. 303 pro playground).");

            if (string.IsNullOrWhiteSpace(settings.CashRegisterId))
                return EetSendResult.Rejected(Guid.Empty, null, "Není nastaveno ID pokladny (id_pokl).");

            var payload = new EetSalePayload
            {
                MessageUuid = Guid.NewGuid(),
                IsFirstSend = true,
                IsVerificationMode = true,
                TaxpayerEic = eic,
                EvidenceUnitId = settings.EvidenceUnitId,
                CashRegisterId = settings.CashRegisterId,
                SequenceNumber = "TEST",
                SaleDateTime = DateTimeOffset.Now,
                TotalAmount = 0.00m
            };

            try
            {
                // Dočasně povol odeslání i při IsEnabled=false
                var effective = CloneSettings(settings);
                effective.IsEnabled = true;
                effective.TaxpayerEic = eic;
                return await SendInternalAsync(payload, effective, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return EetSendResult.Uncertain(payload.MessageUuid, "Test spojení selhal: " + ex.Message);
            }
        }

        private async Task<EetSendResult> SendInternalAsync(EetSalePayload payload, EetSettings settings, CancellationToken cancellationToken)
        {
            var certificate = LoadCertificate(settings);
            var envelope = EetSoapMessageBuilder.BuildUnsignedEnvelope(payload, out var bodyId);
            EetXmlSigner.SignEnvelope(envelope, certificate, bodyId);

            var xml = envelope.OuterXml;
            if (Encoding.UTF8.GetByteCount(xml) > 12_000)
                return EetSendResult.Rejected(payload.MessageUuid, 7, "Datová zpráva překračuje 12 kB.");

            var url = EetEndpoints.GetServiceUrl(settings.Environment);
            var timeoutMs = Math.Max(2000, settings.ResponseTimeoutMs);

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = new StringContent(xml, Encoding.UTF8, "text/xml");
            request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{EetEndpoints.SoapAction}\"");
            // Content-Type charset — StringContent s text/xml; doplň explicitně
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/xml")
            {
                CharSet = "utf-8"
            };

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutMs);

            HttpResponseMessage response;
            try
            {
                response = await _httpClient.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return EetSendResult.Uncertain(payload.MessageUuid,
                    $"Vypršel timeout EET ({timeoutMs} ms). Tržba zůstane ve frontě.");
            }
            catch (HttpRequestException ex)
            {
                return EetSendResult.Uncertain(payload.MessageUuid, "Síťová chyba EET: " + ex.Message);
            }

            using (response)
            {
                string transactionId = null;
                if (response.Headers.TryGetValues("X-Global-Transaction-Id", out var values))
                {
                    foreach (var v in values)
                    {
                        transactionId = v;
                        break;
                    }
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode && string.IsNullOrWhiteSpace(body))
                {
                    return EetSendResult.Uncertain(payload.MessageUuid,
                        $"HTTP {(int)response.StatusCode} bez těla odpovědi.", transactionId);
                }

                var result = EetResponseParser.Parse(payload.MessageUuid, body, transactionId);
                Debug.WriteLine($"[EET] uuid={payload.MessageUuid} status={result.Status} pok={result.Pok} err={result.ErrorMessage}");
                return result;
            }
        }

        private X509Certificate2 LoadCertificate(EetSettings settings)
        {
            var path = settings.CertificatePath;
            var password = settings.CertificatePassword ?? string.Empty;

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("Pokladní certifikát (.p12) nebyl nalezen.", path);

            if (_cachedCertificate != null
                && string.Equals(_cachedCertPath, path, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cachedCertPassword, password, StringComparison.Ordinal))
            {
                return _cachedCertificate;
            }

            _cachedCertificate?.Dispose();

            // EphemeralKeySet: klíč nezůstává v user store (vhodné pro pokladnu)
            var flags = X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet;
            try
            {
                _cachedCertificate = new X509Certificate2(path, password, flags);
            }
            catch (CryptographicException)
            {
                // Fallback pro starší Win10 bez EphemeralKeySet
                flags = X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet;
                _cachedCertificate = new X509Certificate2(path, password, flags);
            }

            _cachedCertPath = path;
            _cachedCertPassword = password;

            // Doplň EIČ z CN certifikátu, pokud v nastavení chybí
            if (string.IsNullOrWhiteSpace(settings.TaxpayerEic))
            {
                var cn = GetCommonName(_cachedCertificate);
                if (!string.IsNullOrEmpty(cn) && cn.StartsWith("CZ", StringComparison.OrdinalIgnoreCase))
                    settings.TaxpayerEic = cn;
            }

            return _cachedCertificate;
        }

        private string ResolveTaxpayerEic(EetSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.TaxpayerEic))
                return settings.TaxpayerEic.Trim();

            // Zkus z DIČ ve firemních údajích
            var vatId = _settingsService.CurrentSettings?.VatId?.Trim();
            if (!string.IsNullOrEmpty(vatId))
            {
                if (vatId.StartsWith("CZ", StringComparison.OrdinalIgnoreCase))
                    return vatId.ToUpperInvariant();
                return "CZ" + vatId;
            }

            // Zkus z certifikátu
            try
            {
                if (!string.IsNullOrWhiteSpace(settings.CertificatePath) && File.Exists(settings.CertificatePath))
                {
                    var cert = LoadCertificate(settings);
                    return GetCommonName(cert);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EET] Nelze načíst EIČ z certifikátu: {ex.Message}");
            }

            return null;
        }

        private static string GetCommonName(X509Certificate2 cert)
        {
            // Subject: CN=CZ00000019, C=CZ, ...
            var subject = cert.Subject;
            foreach (var part in subject.Split(','))
            {
                var trimmed = part.Trim();
                if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                    return trimmed.Substring(3).Trim();
            }
            return null;
        }

        private static EetSettings CloneSettings(EetSettings s) => new()
        {
            IsEnabled = s.IsEnabled,
            Environment = s.Environment,
            EvidenceUnitId = s.EvidenceUnitId,
            CashRegisterId = s.CashRegisterId,
            CertificatePath = s.CertificatePath,
            CertificatePassword = s.CertificatePassword,
            TaxpayerEic = s.TaxpayerEic,
            ResponseTimeoutMs = s.ResponseTimeoutMs
        };

        private static HttpClient CreateDefaultHttpClient()
        {
            var handler = new HttpClientHandler
            {
                // Serverový certifikát ověřuje OS trust store (DigiCert EV)
                CheckCertificateRevocationList = true
            };
            return new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan // timeout řídíme per-request CancelAfter
            };
        }

        public void Dispose()
        {
            _cachedCertificate?.Dispose();
            _cachedCertificate = null;
            if (_ownsHttpClient)
                _httpClient.Dispose();
        }
    }
}
