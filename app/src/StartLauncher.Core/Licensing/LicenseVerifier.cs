using System.Security.Cryptography;
using System.Text.Json;
using StartLauncher.Core.Library;

namespace StartLauncher.Core.Licensing;

public enum LicenseKind { Personal, Commercial, Invalid }

/// <summary>The fields of a license file (§12), without the signature.</summary>
public sealed record LicenseInfo(string Licensee, string Type, int Seats, string? OrderId, string? Issued);

/// <summary>What the settings/about page shows.</summary>
public sealed record LicenseStatus(LicenseKind Kind, LicenseInfo? License, string DisplayText)
{
    public const string PersonalText = "Personal use";
    public const string InvalidText = "License file invalid";

    public static LicenseStatus Personal { get; } = new(LicenseKind.Personal, null, PersonalText);
    public static LicenseStatus Invalid { get; } = new(LicenseKind.Invalid, null, InvalidText);

    public static LicenseStatus For(LicenseInfo info)
    {
        var seats = info.Seats == 1 ? "1 seat" : $"{info.Seats} seats";
        var kind = string.Equals(info.Type, "commercial", StringComparison.OrdinalIgnoreCase)
            ? "Commercial"
            : info.Type.Length == 0 ? "Commercial" : char.ToUpperInvariant(info.Type[0]) + info.Type[1..];
        return new(LicenseKind.Commercial, info, $"{kind} license — licensed to {info.Licensee} ({seats})");
    }
}

/// <summary>Result of "Load license file…": on failure nothing changes (the previous status stays valid).</summary>
public sealed record LicenseInstallResult(bool Success, LicenseStatus Status, string? Error);

/// <summary>
/// Honor-system license verification (§12). A license file is a JSON object
/// <c>{ "licensee", "type", "seats", "orderId", "issued", "signature" }</c>.
/// <para>
/// <b>Signature:</b> ECDSA P-256 with SHA-256, IEEE P1363 format (r‖s, 64 bytes), base64, computed over the
/// <b>canonical JSON</b> of the object without its <c>signature</c> property.
/// </para>
/// <para>
/// <b>Canonical JSON</b> (see <see cref="CanonicalBytes"/>): UTF-8, no whitespace; object properties sorted by name
/// with ordinal comparison (recursively), the top-level <c>signature</c> property removed; strings re-encoded with
/// System.Text.Json's default escaping (<c>JavaScriptEncoder.Default</c>, so e.g. non-ASCII becomes <c>\uXXXX</c>);
/// numbers written exactly as they appear in the file; true/false/null as literals; arrays keep their order.
/// </para>
/// The public key is embedded; the matching private key lives outside the shipped assembly
/// (never in the repository; license files are signed with <c>tools/SignLicense</c>).
/// </summary>
public sealed class LicenseVerifier
{
    /// <summary>Embedded public key (SubjectPublicKeyInfo PEM). Production key pair; the private key is kept outside the repository.</summary>
    public const string EmbeddedPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEkDwnNZMwBFBusJNyn/cUgvb/vEDM
        1wddz9FjYbJdZp5X73AnMvZe48BJEpdHzv8+R3iOcOhxBofH0ENY+CRDAA==
        -----END PUBLIC KEY-----
        """;

    private readonly string _publicKeyPem;

    /// <param name="publicKeyPem">Override for tests; defaults to <see cref="EmbeddedPublicKeyPem"/>.</param>
    public LicenseVerifier(string? publicKeyPem = null) => _publicKeyPem = publicKeyPem ?? EmbeddedPublicKeyPem;

    /// <summary>Verifies license file bytes. Returns a Commercial status or <see cref="LicenseStatus.Invalid"/>.</summary>
    public LicenseStatus Verify(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return LicenseStatus.Invalid;
            if (!root.TryGetProperty("signature", out var sigEl) || sigEl.ValueKind != JsonValueKind.String)
                return LicenseStatus.Invalid;
            var signature = Convert.FromBase64String(sigEl.GetString()!);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(_publicKeyPem);
            if (!ecdsa.VerifyData(CanonicalBytes(root), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return LicenseStatus.Invalid;

            var info = ReadInfo(root);
            return info is null ? LicenseStatus.Invalid : LicenseStatus.For(info);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or ArgumentException)
        {
            return LicenseStatus.Invalid;
        }
    }

    private static LicenseInfo? ReadInfo(JsonElement root)
    {
        static string? Str(JsonElement r, string n)
            => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var licensee = Str(root, "licensee");
        var type = Str(root, "type");
        if (string.IsNullOrWhiteSpace(licensee) || string.IsNullOrWhiteSpace(type)) return null;
        if (!root.TryGetProperty("seats", out var seatsEl) || !seatsEl.TryGetInt32(out var seats) || seats < 1) return null;
        return new LicenseInfo(licensee, type, seats, Str(root, "orderId"), Str(root, "issued"));
    }

    /// <summary>Status of the installed <c>license.json</c>: missing → Personal; bad signature → Invalid.</summary>
    public LicenseStatus GetInstalledStatus(AppPaths paths)
    {
        try
        {
            return File.Exists(paths.LicenseFile) ? Verify(File.ReadAllBytes(paths.LicenseFile)) : LicenseStatus.Personal;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LicenseStatus.Invalid;
        }
    }

    /// <summary>
    /// "Load license file…": verifies <paramref name="sourceFile"/> and, only if valid, copies it to
    /// <see cref="AppPaths.LicenseFile"/>. An invalid file changes nothing.
    /// </summary>
    public LicenseInstallResult LoadAndInstall(string sourceFile, AppPaths paths)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(sourceFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LicenseInstallResult(false, LicenseStatus.Invalid, $"The license file could not be read: {ex.Message}");
        }

        var status = Verify(bytes);
        if (status.Kind != LicenseKind.Commercial)
            return new LicenseInstallResult(false, status, LicenseStatus.InvalidText);

        try
        {
            AtomicFile.Write(paths.LicenseFile, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LicenseInstallResult(false, status, $"The license file could not be saved: {ex.Message}");
        }
        return new LicenseInstallResult(true, status, null);
    }

    /// <summary>The canonical bytes that are signed (see class remarks). The top-level "signature" is excluded.</summary>
    public static byte[] CanonicalBytes(JsonElement licenseObject)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
            WriteCanonical(w, licenseObject, isRoot: true);
        return ms.ToArray();
    }

    /// <summary>Canonical bytes of license JSON text (convenience for signing tools).</summary>
    public static byte[] CanonicalBytes(ReadOnlySpan<byte> licenseJson)
    {
        using var doc = JsonDocument.Parse(licenseJson.ToArray());
        return CanonicalBytes(doc.RootElement);
    }

    private static void WriteCanonical(Utf8JsonWriter w, JsonElement el, bool isRoot)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in el.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (isRoot && p.Name == "signature") continue;
                    w.WritePropertyName(p.Name);
                    WriteCanonical(w, p.Value, false);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var item in el.EnumerateArray()) WriteCanonical(w, item, false);
                w.WriteEndArray();
                break;
            case JsonValueKind.String:
                w.WriteStringValue(el.GetString());
                break;
            case JsonValueKind.Number:
                w.WriteRawValue(el.GetRawText(), skipInputValidation: true);
                break;
            default:
                el.WriteTo(w); // true / false / null
                break;
        }
    }
}
