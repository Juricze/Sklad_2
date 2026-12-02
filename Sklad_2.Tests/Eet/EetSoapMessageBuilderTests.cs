using Sklad_2.Models.Eet;
using Sklad_2.Services.Eet;

namespace Sklad_2.Tests.Eet;

public class EetSoapMessageBuilderTests
{
    [Theory]
    [InlineData(0, "0.00")]
    [InlineData(121, "121.00")]
    [InlineData(121.5, "121.50")]
    [InlineData(-50.1, "-50.10")]
    [InlineData(0.01, "0.01")]
    public void FormatAmount_AlwaysTwoDecimalsWithDot(decimal input, string expected)
    {
        Assert.Equal(expected, EetSoapMessageBuilder.FormatAmount(input));
    }

    [Fact]
    public void BuildUnsignedEnvelope_ContainsRequiredAttributes()
    {
        var payload = new EetSalePayload
        {
            MessageUuid = Guid.Parse("03965780-6457-4842-bd80-5f9195c0b8c8"),
            IsFirstSend = true,
            IsVerificationMode = true,
            TaxpayerEic = "CZ00000019",
            EvidenceUnitId = 303,
            CashRegisterId = "SKLAD2-TEST",
            SequenceNumber = "U0001/2026",
            SaleDateTime = new DateTimeOffset(2026, 7, 1, 11, 2, 18, TimeSpan.FromHours(2)),
            TotalAmount = 188580.00m
        };

        var doc = EetSoapMessageBuilder.BuildUnsignedEnvelope(payload, out var bodyId);
        var xml = doc.OuterXml;

        Assert.StartsWith("id-", bodyId);
        Assert.Contains("uuid_zpravy=\"03965780-6457-4842-bd80-5f9195c0b8c8\"", xml);
        Assert.Contains("eic_popl=\"CZ00000019\"", xml);
        Assert.Contains("id_jednotky=\"303\"", xml);
        Assert.Contains("id_pokl=\"SKLAD2-TEST\"", xml);
        Assert.Contains("porad_cis=\"U0001/2026\"", xml);
        Assert.Contains("celk_trzba=\"188580.00\"", xml);
        Assert.Contains("overeni=\"true\"", xml);
        Assert.Contains("prvni_zaslani=\"true\"", xml);
        Assert.Contains("soapenv:Body", xml);
        Assert.NotNull(doc.DocumentElement);
        Assert.Equal("Envelope", doc.DocumentElement!.LocalName);
    }

    [Fact]
    public void FormatDateTime_HasNoFractionalSeconds()
    {
        var dt = new DateTimeOffset(2026, 7, 1, 9, 2, 18, 123, TimeSpan.FromHours(2));
        var formatted = EetSoapMessageBuilder.FormatDateTime(dt);
        Assert.Equal("2026-07-01T09:02:18+02:00", formatted);
        Assert.DoesNotContain(".", formatted.Split('T')[1].Split('+')[0].Split('-')[0]);
    }
}
