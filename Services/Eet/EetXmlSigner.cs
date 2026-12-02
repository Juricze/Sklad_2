using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// WS-Security 1.1 podpis SOAP Body (Exclusive C14N, RSA-SHA256, SHA-256 digest).
    /// Podepisuje se pouze Body — dle EET_popis_rozhrani_v1.2 §5.2.
    /// </summary>
    internal static class EetXmlSigner
    {
        private const string SoapNs = "http://schemas.xmlsoap.org/soap/envelope/";
        private const string WsseNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
        private const string WsuNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
        private const string DsNs = SignedXml.XmlDsigNamespaceUrl;

        private const string BinaryTokenEncoding =
            "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";
        private const string BinaryTokenValueType =
            "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3";

        public static void SignEnvelope(XmlDocument envelope, X509Certificate2 certificate, string bodyId)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            if (certificate == null) throw new ArgumentNullException(nameof(certificate));
            if (!certificate.HasPrivateKey)
                throw new InvalidOperationException("Pokladní certifikát neobsahuje privátní klíč.");

            var rsa = certificate.GetRSAPrivateKey()
                ?? throw new InvalidOperationException("Nepodařilo se načíst RSA privátní klíč z certifikátu.");

            var nsmgr = CreateNamespaceManager(envelope);
            var header = envelope.SelectSingleNode("/soapenv:Envelope/soapenv:Header", nsmgr) as XmlElement
                ?? throw new InvalidOperationException("SOAP Header chybí.");
            var body = envelope.SelectSingleNode("/soapenv:Envelope/soapenv:Body", nsmgr) as XmlElement
                ?? throw new InvalidOperationException("SOAP Body chybí.");

            // Zajisti wsu:Id na Body
            var existingId = body.GetAttribute("Id", WsuNs);
            if (string.IsNullOrEmpty(existingId))
            {
                var idAttr = envelope.CreateAttribute("wsu", "Id", WsuNs);
                idAttr.Value = bodyId;
                body.Attributes.Append(idAttr);
            }
            else
            {
                bodyId = existingId;
            }

            var tokenId = "X509-" + Guid.NewGuid().ToString("N");
            var security = envelope.CreateElement("wsse", "Security", WsseNs);
            security.SetAttribute("xmlns:wsu", WsuNs);

            var binaryToken = envelope.CreateElement("wsse", "BinarySecurityToken", WsseNs);
            binaryToken.SetAttribute("EncodingType", BinaryTokenEncoding);
            binaryToken.SetAttribute("ValueType", BinaryTokenValueType);
            var tokenIdAttr = envelope.CreateAttribute("wsu", "Id", WsuNs);
            tokenIdAttr.Value = tokenId;
            binaryToken.Attributes.Append(tokenIdAttr);
            binaryToken.InnerText = Convert.ToBase64String(certificate.RawData);
            security.AppendChild(binaryToken);

            // Security musí být v Header před podpisem (KeyInfo odkazuje na token)
            header.AppendChild(security);

            var signedXml = new EetSignedXml(envelope)
            {
                SigningKey = rsa
            };
            signedXml.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
            signedXml.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

            var reference = new Reference("#" + bodyId)
            {
                DigestMethod = "http://www.w3.org/2001/04/xmlenc#sha256"
            };
            var bodyTransform = new XmlDsigExcC14NTransform();
            bodyTransform.InclusiveNamespacesPrefixList = "v4";
            reference.AddTransform(bodyTransform);
            signedXml.AddReference(reference);

            // KeyInfo → SecurityTokenReference (ne X509Data)
            var keyInfo = new KeyInfo();
            keyInfo.AddClause(new SecurityTokenReferenceClause(tokenId));
            signedXml.KeyInfo = keyInfo;

            signedXml.ComputeSignature();
            var signatureElement = signedXml.GetXml();

            // Přesuň Signature do wsse:Security (hned za BinarySecurityToken)
            var imported = envelope.ImportNode(signatureElement, true);
            security.AppendChild(imported);
        }

        private static XmlNamespaceManager CreateNamespaceManager(XmlDocument doc)
        {
            var nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("soapenv", SoapNs);
            nsmgr.AddNamespace("wsse", WsseNs);
            nsmgr.AddNamespace("wsu", WsuNs);
            nsmgr.AddNamespace("ds", DsNs);
            nsmgr.AddNamespace("v4", EetEndpoints.SchemaNamespace);
            return nsmgr;
        }

        /// <summary>
        /// SignedXml, které najde elementy podle wsu:Id (ne jen xml:id / Id bez NS).
        /// </summary>
        private sealed class EetSignedXml : SignedXml
        {
            public EetSignedXml(XmlDocument document) : base(document) { }

            public override XmlElement GetIdElement(XmlDocument document, string idValue)
            {
                if (document == null) return null;

                var element = base.GetIdElement(document, idValue);
                if (element != null) return element;

                var nsmgr = new XmlNamespaceManager(document.NameTable);
                nsmgr.AddNamespace("wsu", WsuNs);
                return document.SelectSingleNode($"//*[@wsu:Id='{idValue}']", nsmgr) as XmlElement;
            }
        }

        /// <summary>
        /// KeyInfo clause: wsse:SecurityTokenReference → Reference na BinarySecurityToken.
        /// </summary>
        private sealed class SecurityTokenReferenceClause : KeyInfoClause
        {
            private readonly string _tokenId;

            public SecurityTokenReferenceClause(string tokenId) => _tokenId = tokenId;

            public override XmlElement GetXml()
            {
                var doc = new XmlDocument { XmlResolver = null };
                var str = doc.CreateElement("wsse", "SecurityTokenReference", WsseNs);
                var strId = doc.CreateAttribute("wsu", "Id", WsuNs);
                strId.Value = "STR-" + Guid.NewGuid().ToString("N");
                str.Attributes.Append(strId);

                var reference = doc.CreateElement("wsse", "Reference", WsseNs);
                reference.SetAttribute("URI", "#" + _tokenId);
                reference.SetAttribute("ValueType", BinaryTokenValueType);
                str.AppendChild(reference);
                return str;
            }

            public override void LoadXml(XmlElement element)
            {
                // Odpovědi nepodepisujeme tímto clause — pouze výstup.
            }
        }
    }
}
