using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using OtpNet;

namespace VaultShare.Application.Identity;

/// <summary>Authentication primitives only. This service never opens user encryption envelopes.</summary>
public sealed class IdentityCrypto
{
    public static readonly object Kdf = new { alg = "argon2id", m = 65536, t = 3, p = 4 };
    private const int MemoryKiB = 65536;
    private const int Iterations = 3;
    private const int Parallelism = 4;
    private static readonly SemaphoreSlim Argon2Gate = new(
        Math.Clamp(Environment.ProcessorCount / 2, 2, 4),
        Math.Clamp(Environment.ProcessorCount / 2, 2, 4));

    public static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));
    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
    }
    public static string TokenHash(string? value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? "")));
    public static string NormalizeCode(string value) => value.Trim().Replace(" ", "").ToUpperInvariant();

    public async Task<string> HashAsync(string value)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = await DeriveAsync(value, salt);
        return $"$argon2id$v=19$m={MemoryKiB},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public async Task<bool> VerifyAsync(string value, string encoded)
    {
        if (string.IsNullOrEmpty(encoded) || value.Length > 1024) return false;
        var parts = encoded.Split('$');
        if (parts.Length != 6 || parts[1] != "argon2id" || parts[2] != "v=19" ||
            parts[3] != $"m={MemoryKiB},t={Iterations},p={Parallelism}") return false;
        try
        {
            var salt = Convert.FromBase64String(parts[4]);
            var expected = Convert.FromBase64String(parts[5]);
            if (salt.Length != 16 || expected.Length != 32) return false;
            return CryptographicOperations.FixedTimeEquals(await DeriveAsync(value, salt), expected);
        }
        catch (FormatException) { return false; }
    }

    private static async Task<byte[]> DeriveAsync(string value, byte[] salt)
    {
        if (!await Argon2Gate.WaitAsync(TimeSpan.FromSeconds(10)))
            throw new ApiException(429, "RATE_LIMITED", "Too many concurrent authentication requests. Try again shortly.");
        var input = Encoding.UTF8.GetBytes(value);
        try
        {
            using var argon = new Argon2id(input)
            {
                Salt = salt, MemorySize = MemoryKiB, Iterations = Iterations, DegreeOfParallelism = Parallelism
            };
            return await argon.GetBytesAsync(32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            Argon2Gate.Release();
        }
    }

    public static string NewTotpSecret() => Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
    public static bool VerifyTotp(string secret, string code, DateTimeOffset now, long? lastAcceptedStep, out long step)
    {
        step = -1;
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return false;
        var totp = new Totp(Base32Encoding.ToBytes(secret), step: 30, totpSize: 6);
        return totp.VerifyTotp(now.UtcDateTime, code, out step, new VerificationWindow(1, 1)) &&
            (!lastAcceptedStep.HasValue || step > lastAcceptedStep.Value);
    }

    public static string[] NewRecoveryCodes()
    {
        const string alphabet = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        var codes = new HashSet<string>(StringComparer.Ordinal);
        while (codes.Count < 10)
        {
            var chars = new char[8];
            for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            codes.Add(new string(chars, 0, 4) + "-" + new string(chars, 4, 4));
        }
        return codes.ToArray();
    }

    public static string Fingerprint(string publicKey)
    {
        var bytes = Convert.FromBase64String(publicKey);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(bytes, out var consumed);
        if (consumed != bytes.Length || rsa.KeySize != 4096) throw new ArgumentException("RSA-4096 SPKI public key required.");
        var hex = Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 16));
        return string.Join(' ', Enumerable.Range(0, 8).Select(i => hex.Substring(i * 4, 4)));
    }
}
