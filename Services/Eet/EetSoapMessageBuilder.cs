using System;
using System.Globalization;
using System.Xml;
using Sklad_2.Models.Eet;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// Sestaví nepodepsanou SOAP 1.1 obálku s elementem Trzba (namespace v4).
    /// </summary>
    public static class EetSoapMessageBuilder
    {
        private const string SoapNs = "http://schemas.xmlsoap.org/soap/envelope/";
        private const string WsuNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

        public static XmlDocument BuildUnsignedEnvelope(EetSalePayload payload, out string bodyId)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            ValidatePayload(payload);

            bodyId = "id-" + Guid.NewGuid().ToString("N");

            var doc = EetXmlSecurity.CreateSafeDocument();
            var envelope = doc.CreateElement("soapenv", "Envelope", SoapNs);
            envelope.SetAttribute("xmlns:v4", EetEndpoints.SchemaNamespace);
            doc.AppendChild(envelope);

            var header = doc.CreateElement("soapenv", "Header", SoapNs);
            envelope.AppendChild(header);

            var body = doc.CreateElement("soapenv", "Body", SoapNs);
            var idAttr = doc.CreateAttribute("wsu", "Id", WsuNs);
            idAttr.Value = bodyId;
            body.Attributes.Append(idAttr);
            envelope.AppendChild(body);

            var trzba = doc.CreateElement("v4", "Trzba", EetEndpoints.SchemaNamespace);
            body.AppendChild(trzba);

            var hlavicka = doc.CreateElement("v4", "Hlavicka", EetEndpoints.SchemaNamespace);
            SetAttr(hlavicka, "uuid_zpravy", payload.MessageUuid.ToString());
            SetAttr(hlavicka, "dat_odesl", FormatDateTime(DateTimeOffset.Now));
            SetAttr(hlavicka, "prvni_zaslani", payload.IsFirstSend ? "true" : "false");
            if (payload.IsVerificationMode)
                SetAttr(hlavicka, "overeni", "true");
            trzba.AppendChild(hlavicka);

            var data = doc.CreateElement("v4", "Data", EetEndpoints.SchemaNamespace);
            SetAttr(data, "eic_popl", payload.TaxpayerEic);
            SetAttr(data, "id_jednotky", payload.EvidenceUnitId.ToString(CultureInfo.InvariantCulture));
            SetAttr(data, "id_pokl", payload.CashRegisterId);
            SetAttr(data, "porad_cis", payload.SequenceNumber);
            SetAttr(data, "dat_trzby", FormatDateTime(payload.SaleDateTime));
            SetAttr(data, "celk_trzba", FormatAmount(payload.TotalAmount));

            if (payload.AmountForLaterRedemption.HasValue)
                SetAttr(data, "urceno_cerp_zuct", FormatAmount(payload.AmountForLaterRedemption.Value));
            if (payload.AmountRedeemed.HasValue)
                SetAttr(data, "cerp_zuct", FormatAmount(payload.AmountRedeemed.Value));

            trzba.AppendChild(data);
            return doc;
        }

        public static string FormatAmount(decimal amount)
        {
            // XSD CastkaType: vždy tečka a právě 2 desetinná místa
            return amount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static string FormatDateTime(DateTimeOffset dt)
        {
            // Bez zlomků sekund; s offsetem (+01:00 / +02:00) nebo Z
            var local = dt.ToOffset(dt.Offset);
            var truncated = new DateTimeOffset(
                local.Year, local.Month, local.Day,
                local.Hour, local.Minute, local.Second,
                local.Offset);
            return truncated.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        private static void SetAttr(XmlElement element, string name, string value)
        {
            element.SetAttribute(name, value);
        }

        private static void ValidatePayload(EetSalePayload payload)
        {
            if (string.IsNullOrWhiteSpace(payload.TaxpayerEic))
                throw new ArgumentException("TaxpayerEic je povinné.", nameof(payload));
            if (payload.EvidenceUnitId < 1)
                throw new ArgumentException("EvidenceUnitId musí být >= 1.", nameof(payload));
            if (string.IsNullOrWhiteSpace(payload.CashRegisterId) || payload.CashRegisterId.Length > 20)
                throw new ArgumentException("CashRegisterId musí mít 1–20 znaků.", nameof(payload));
            if (string.IsNullOrWhiteSpace(payload.SequenceNumber) || payload.SequenceNumber.Length > 25)
                throw new ArgumentException("SequenceNumber musí mít 1–25 znaků.", nameof(payload));
        }
    }
}
