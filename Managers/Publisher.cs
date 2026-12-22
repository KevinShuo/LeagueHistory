using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace League.Managers;

internal static class Publisher
{
    // Trust comes from the original build. Never load the verification key from the download.
    internal static string Key => typeof(Publisher).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ReleasePublisher")?.Value ?? "";

    internal static bool Verify(string publicKey,string signature,Version version,string digest)
    {
        if (publicKey.Length == 0 || signature.Length > 256 || version.Build < 0 ||
            digest.Length != 64 || !digest.All(char.IsAsciiHexDigit)) return false;
        try
        {
            using var key = ECDsa.Create();
            byte[] encoded = Convert.FromBase64String(publicKey);
            key.ImportSubjectPublicKeyInfo(encoded,out var bytes);
            var payload = Encoding.ASCII.GetBytes($"LeagueHistory-win-x64.zip\n{version.ToString(3)}\n{digest.ToUpperInvariant()}");
            return bytes == encoded.Length && key.KeySize == 256 &&
                key.VerifyData(payload, Convert.FromBase64String(signature), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { return false; }
    }
}
