# EET 2.0 Playground materiály

Oficiální soubory z [eet.gov.cz → Pro vývojáře](https://eet.gov.cz/cs/pro-vyvojare/dokumenty-ke-stazeni):

- `EETXMLSchema.xsd`, `EETServiceSOAP.wsdl`
- vzorové SOAP požadavky `CZ*.eet.v4.req.xml`
- `certs/` — testovací pokladní `.p12` (heslo v `password_pokladni_cert_playground.txt`)

## Smoke test

```bash
dotnet run --project Tools/EetPlaygroundTester
```

Očekávaný výsledek: `PASS`, ostrý mód na playground vrátí POK končící `-ff`.
