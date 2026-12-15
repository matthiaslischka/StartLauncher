using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using StartLauncher.Core.Licensing;

namespace StartLauncher.Core.Tests;

public sealed class LicenseVerifierTests : IDisposable
{
    /// <summary>Signed with the old, deleted development key. The embedded production key must reject it.</summary>
    private const string DevSignedLicense = """
        {
          "licensee": "ACME GmbH",
          "type": "commercial",
          "seats": 1,
          "orderId": "DEV-0001",
          "issued": "2026-11-16",
          "signature": "ITZzuzrZtKhsDe9dY+SaHDaz6qeQxmul+owNkY08crmqHg68fl806RuZ6KbjizdVUwnCS60yM6V47MuxQsnP2g=="
        }
        """;

    private readonly StoreFixture _f = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly LicenseVerifier _verifier;

    public LicenseVerifierTests() => _verifier = new LicenseVerifier(_key.ExportSubjectPublicKeyInfoPem());

    public void Dispose()
    {
        _key.Dispose();
        _f.Dispose();
    }

    private byte[] Sign(string unsignedJson)
    {
        var sig = _key.SignData(LicenseVerifier.CanonicalBytes(Encoding.UTF8.GetBytes(unsignedJson)),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var node = JsonNode.Parse(unsignedJson)!.AsObject();
        node["signature"] = Convert.ToBase64String(sig);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    [Fact]
    public void Embedded_production_key_rejects_dev_signed_license()
    {
        var status = new LicenseVerifier().Verify(Encoding.UTF8.GetBytes(DevSignedLicense));
        Assert.Equal(LicenseKind.Invalid, status.Kind);
    }

    [Fact]
    public void Valid_license_and_display_text()
    {
        var status = _verifier.Verify(Sign("""{ "licensee": "Contoso Ltd", "type": "commercial", "seats": 3, "orderId": "42", "issued": "2026-11-16" }"""));
        Assert.Equal(LicenseKind.Commercial, status.Kind);
        Assert.Equal("Contoso Ltd", status.License!.Licensee);
        Assert.Equal("Commercial license — licensed to Contoso Ltd (3 seats)", status.DisplayText);
    }

    [Fact]
    public void Property_order_and_whitespace_do_not_matter()
    {
        var signed = JsonNode.Parse(Sign("""{ "type": "commercial", "licensee": "Ä Ö GmbH", "seats": 1 }"""))!.AsObject();
        var reordered = new JsonObject
        {
            ["signature"] = signed["signature"]!.GetValue<string>(),
            ["seats"] = 1,
            ["licensee"] = "Ä Ö GmbH",
            ["type"] = "commercial",
        };
        var text = reordered.ToJsonString(new() { WriteIndented = true });
        Assert.Equal(LicenseKind.Commercial, _verifier.Verify(Encoding.UTF8.GetBytes(text)).Kind);
    }

    [Fact]
    public void Tampered_license_is_invalid()
    {
        var bytes = Sign("""{ "licensee": "ACME GmbH", "type": "commercial", "seats": 1 }""");
        var tampered = Encoding.UTF8.GetString(bytes).Replace("\"seats\":1", "\"seats\":100");
        var status = _verifier.Verify(Encoding.UTF8.GetBytes(tampered));
        Assert.Equal(LicenseKind.Invalid, status.Kind);
        Assert.Equal("License file invalid", status.DisplayText);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "licensee": "X", "type": "commercial", "seats": 1 }""")]
    [InlineData("""{ "licensee": "X", "type": "commercial", "seats": 1, "signature": "!!!" }""")]
    [InlineData("""{ "licensee": "X", "type": "commercial", "seats": 1, "signature": "AAAA" }""")]
    public void Malformed_licenses_are_invalid(string json)
        => Assert.Equal(LicenseKind.Invalid, _verifier.Verify(Encoding.UTF8.GetBytes(json)).Kind);

    [Fact]
    public void Wrong_key_is_invalid()
        => Assert.Equal(LicenseKind.Invalid, new LicenseVerifier().Verify(Sign("""{ "licensee": "X", "type": "commercial", "seats": 1 }""")).Kind);

    [Fact]
    public void Criterion25_load_valid_installs_invalid_is_rejected_and_nothing_changes()
    {
        Assert.Equal("Personal use", _verifier.GetInstalledStatus(_f.Paths).DisplayText);

        var bad = _f.Temp.Combine("bad-license.json");
        File.WriteAllText(bad, """{ "licensee": "X", "type": "commercial", "seats": 1, "signature": "AAAA" }""");
        var r1 = _verifier.LoadAndInstall(bad, _f.Paths);
        Assert.False(r1.Success);
        Assert.Equal("License file invalid", r1.Error);
        Assert.False(File.Exists(_f.Paths.LicenseFile));
        Assert.Equal(LicenseKind.Personal, _verifier.GetInstalledStatus(_f.Paths).Kind);

        var good = _f.Temp.Combine("license.json");
        File.WriteAllBytes(good, Sign("""{ "licensee": "ACME GmbH", "type": "commercial", "seats": 1, "orderId": "1", "issued": "2026-11-16" }"""));
        var r2 = _verifier.LoadAndInstall(good, _f.Paths);
        Assert.True(r2.Success);
        Assert.True(File.Exists(_f.Paths.LicenseFile));
        Assert.Equal("Commercial license — licensed to ACME GmbH (1 seat)", _verifier.GetInstalledStatus(_f.Paths).DisplayText);

        // Loading an invalid file later keeps the installed license.
        Assert.False(_verifier.LoadAndInstall(bad, _f.Paths).Success);
        Assert.Equal(LicenseKind.Commercial, _verifier.GetInstalledStatus(_f.Paths).Kind);
    }

    [Fact]
    public void Canonical_form_is_sorted_compact_without_signature()
    {
        var canonical = Encoding.UTF8.GetString(LicenseVerifier.CanonicalBytes(
            Encoding.UTF8.GetBytes("""{ "type": "commercial", "signature": "x", "seats": 1, "licensee": "A" }""")));
        Assert.Equal("""{"licensee":"A","seats":1,"type":"commercial"}""", canonical);
    }
}
