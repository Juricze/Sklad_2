using System.Xml;

namespace Sklad_2.Services.Eet
{
    /// <summary>
    /// Bezpečné načítání XML (mitigace XXE u System.Security.Cryptography.Xml).
    /// </summary>
    public static class EetXmlSecurity
    {
        public static XmlDocument CreateSafeDocument()
        {
            var doc = new XmlDocument { PreserveWhitespace = false };
            doc.XmlResolver = null;
            return doc;
        }

        public static XmlDocument LoadXmlSafe(string xml)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024
            };

            var doc = CreateSafeDocument();
            using var reader = XmlReader.Create(new System.IO.StringReader(xml), settings);
            doc.Load(reader);
            return doc;
        }
    }
}
