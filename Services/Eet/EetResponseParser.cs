using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using Sklad_2.Models.Eet;

namespace Sklad_2.Services.Eet
{
    internal static class EetResponseParser
    {
        private const string SoapNs = "http://schemas.xmlsoap.org/soap/envelope/";

        public static EetSendResult Parse(Guid messageUuid, string responseXml, string transactionId)
        {
            if (string.IsNullOrWhiteSpace(responseXml))
                return EetSendResult.Uncertain(messageUuid, "Prázdná odpověď serveru EET.", transactionId);

            try
            {
                var doc = EetXmlSecurity.LoadXmlSafe(responseXml);
                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("soapenv", SoapNs);
                nsmgr.AddNamespace("v4", EetEndpoints.SchemaNamespace);

                var odpoved = doc.SelectSingleNode("//v4:Odpoved", nsmgr) as XmlElement
                    ?? doc.SelectSingleNode("//*[local-name()='Odpoved']") as XmlElement;

                if (odpoved == null)
                {
                    // SOAP Fault?
                    var fault = doc.SelectSingleNode("//*[local-name()='Fault']");
                    if (fault != null)
                    {
                        var faultText = fault.InnerText?.Trim();
                        return EetSendResult.Uncertain(messageUuid, "SOAP Fault: " + faultText, transactionId);
                    }

                    return EetSendResult.Uncertain(messageUuid, "Odpověď neobsahuje element Odpoved.", transactionId);
                }

                var warnings = new List<string>();
                var warningNodes = odpoved.SelectNodes(".//*[local-name()='Varovani']");
                if (warningNodes != null)
                {
                    foreach (XmlNode warnNode in warningNodes)
                    {
                        if (warnNode is XmlElement we)
                        {
                            var code = we.GetAttribute("kod_varov");
                            var text = we.InnerText?.Trim();
                            warnings.Add(string.IsNullOrEmpty(text) ? $"Varování {code}" : $"Varování {code}: {text}");
                        }
                    }
                }

                var potvrzeni = odpoved.SelectSingleNode(".//*[local-name()='Potvrzeni']") as XmlElement;
                if (potvrzeni != null)
                {
                    var pok = potvrzeni.GetAttribute("pok");
                    var testAttr = potvrzeni.GetAttribute("test");
                    var isTest = string.Equals(testAttr, "true", StringComparison.OrdinalIgnoreCase)
                                 || (!string.IsNullOrEmpty(pok) && pok.EndsWith("-ff", StringComparison.OrdinalIgnoreCase));

                    if (string.IsNullOrWhiteSpace(pok))
                        return EetSendResult.Uncertain(messageUuid, "Potvrzení bez POK.", transactionId);

                    return EetSendResult.Accepted(messageUuid, pok, isTest, warnings, transactionId, responseXml);
                }

                var chyba = odpoved.SelectSingleNode(".//*[local-name()='Chyba']") as XmlElement;
                if (chyba != null)
                {
                    int? code = null;
                    if (int.TryParse(chyba.GetAttribute("kod"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
                        code = c;

                    var message = chyba.InnerText?.Trim();
                    if (string.IsNullOrEmpty(message))
                        message = $"EET chyba kód {code}";

                    // Ověřovací mód: kód 0 = úspěch formální kontroly (bez POK)
                    if (code == 0)
                    {
                        return EetSendResult.Accepted(
                            messageUuid,
                            pok: null,
                            playground: string.Equals(chyba.GetAttribute("test"), "true", StringComparison.OrdinalIgnoreCase),
                            warnings: warnings,
                            transactionId: transactionId,
                            raw: responseXml);
                    }

                    // Technické / dočasné chyby → uncertain (retry)
                    if (code.HasValue && code.Value < 0)
                        return EetSendResult.Uncertain(messageUuid, message, transactionId);

                    return EetSendResult.Rejected(messageUuid, code, message, transactionId, responseXml);
                }

                return EetSendResult.Uncertain(messageUuid, "Neznámý formát Odpoved (ani Potvrzeni ani Chyba).", transactionId);
            }
            catch (Exception ex)
            {
                return EetSendResult.Uncertain(messageUuid, "Nepodařilo se zpracovat odpověď EET: " + ex.Message, transactionId);
            }
        }
    }
}
