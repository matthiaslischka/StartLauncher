// Developer tool: creates a key pair and signs STARTLAUNCHER license files (§12).
// Not part of the shipped app; the private key never goes into StartLauncher.Core.
//
//   dotnet run --project tools/SignLicense -- genkey <private-key-out.pem>
//       Creates an ECDSA P-256 key pair, writes the private key (PKCS#8 PEM), prints the public key PEM
//       (paste it into LicenseVerifier.EmbeddedPublicKeyPem).
//
//   dotnet run --project tools/SignLicense -- sign <private-key.pem> <license-in.json> [license-out.json]
//       Signs the license JSON (any "signature" in the input is ignored) and writes it with "signature" added.
//
// Example input: { "licensee": "ACME GmbH", "type": "commercial", "seats": 1, "orderId": "1001", "issued": "2026-11-16" }
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using StartLauncher.Core.Licensing;

if (args.Length >= 2 && args[0] == "genkey")
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    File.WriteAllText(args[1], key.ExportPkcs8PrivateKeyPem() + "\n");
    Console.WriteLine(key.ExportSubjectPublicKeyInfoPem());
    return 0;
}

if (args.Length >= 3 && args[0] == "sign")
{
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(args[1]));
    var input = File.ReadAllBytes(args[2]);
    var canonical = LicenseVerifier.CanonicalBytes(input);
    var signature = key.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    var node = JsonNode.Parse(input)!.AsObject();
    node.Remove("signature");
    node["signature"] = Convert.ToBase64String(signature);
    var output = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    if (args.Length >= 4) File.WriteAllText(args[3], output + "\n");
    else Console.WriteLine(output);
    return 0;
}

Console.Error.WriteLine("Usage: SignLicense genkey <private-key-out.pem> | sign <private-key.pem> <in.json> [out.json]");
return 2;
