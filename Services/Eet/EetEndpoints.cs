using Sklad_2.Models.Eet;

namespace Sklad_2.Services.Eet
{
    public static class EetEndpoints
    {
        public const string SoapAction = "http://fs.gov.cz/eet/OdeslaniTrzby";
        public const string SchemaNamespace = "http://fs.gov.cz/eet/schema/v4";

        public const string PlaygroundUrl = "https://pg.trzbyeet.gov.cz/eet/services/EETServiceSOAP/v4";
        public const string ProductionUrl = "https://trzbyeet.gov.cz/eet/services/EETServiceSOAP/v4";

        public static string GetServiceUrl(EetEnvironment environment) =>
            environment == EetEnvironment.Production ? ProductionUrl : PlaygroundUrl;
    }
}
