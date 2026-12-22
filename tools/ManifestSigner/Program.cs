using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VietDub.Core.Common;
using VietDub.Core.Models;
using VietDub.Core.Services;

namespace ManifestSigner
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string? keyPath = null;
            string? zipPath = null;
            string version = AppConstants.CurrentAppVersion;
            string? downloadUrl = null;
            string notes = "Phat hanh chinh thuc Late Media v" + AppConstants.CurrentAppVersion;
            string outPath = "update_manifest.json";
            string minSupported = "1.0.0";
            bool mandatory = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string? next = i + 1 < args.Length ? args[i + 1] : null;
                switch (arg)
                {
                    case "--key": keyPath = next; i++; break;
                    case "--zip": zipPath = next; i++; break;
                    case "--version": if (!string.IsNullOrWhiteSpace(next)) version = next.Trim(); i++; break;
                    case "--url": downloadUrl = next; i++; break;
                    case "--notes": if (!string.IsNullOrWhiteSpace(next)) notes = next; i++; break;
                    case "--out": if (!string.IsNullOrWhiteSpace(next)) outPath = next; i++; break;
                    case "--min": if (!string.IsNullOrWhiteSpace(next)) minSupported = next.Trim(); i++; break;
                    case "--mandatory": mandatory = true; break;
                }
            }

            if (string.IsNullOrWhiteSpace(keyPath) || string.IsNullOrWhiteSpace(zipPath) || string.IsNullOrWhiteSpace(downloadUrl))
            {
                Console.Error.WriteLine("Usage: ManifestSigner --key <private.pem> --zip <package.zip> --url <https_url> [--version 1.0.0] [--notes <text>] [--out update_manifest.json]");
                return 1;
            }

            if (!File.Exists(keyPath))
            {
                Console.Error.WriteLine($"Private key not found: {keyPath}");
                return 2;
            }
            if (!File.Exists(zipPath))
            {
                Console.Error.WriteLine($"Package ZIP not found: {zipPath}");
                return 3;
            }

            byte[] hashBytes;
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(zipPath))
            {
                hashBytes = sha.ComputeHash(fs);
            }
            string shaLower = BitConverter.ToString(hashBytes).Replace("-", string.Empty).ToLowerInvariant();

            var manifest = new UpdateManifest
            {
                Version = version,
                ReleaseDate = DateTime.UtcNow,
                ReleaseNotes = notes,
                DownloadUrl = downloadUrl.Trim(),
                Sha256Checksum = shaLower,
                MinSupportedVersion = minSupported,
                IsMandatory = mandatory
            };

            string payload = SafeAppUpdateService.BuildCanonicalSigningPayload(manifest);
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);

            using var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(keyPath, Encoding.ASCII));
            byte[] sigBytes = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            manifest.DigitalSignature = Convert.ToBase64String(sigBytes);

            if (!SafeAppUpdateService.VerifyManifestSignature(manifest, AppConstants.UpdateSigningPublicKeySpkiBase64))
            {
                Console.Error.WriteLine("ERROR: Generated signature does not match AppConstants.UpdateSigningPublicKeySpkiBase64!");
                return 4;
            }

            string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            string? outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            File.WriteAllText(outPath, json + Environment.NewLine, Encoding.UTF8);

            Console.WriteLine($"SIGNED_OK version={manifest.Version} sha256={shaLower}");
            return 0;
        }
    }
}
