using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OrgPilot.Foundation.Replay;

public sealed class ReplayControlSignature
{
    public const string Header = "X-OrgPilot-Replay";
    private readonly byte[] _key;

    public ReplayControlSignature(string encodedKey)
    {
        _key = Convert.FromBase64String(encodedKey);
        if (_key.Length < 32)
        {
            throw new ArgumentException("Replay control requires at least 32 random key bytes.", nameof(encodedKey));
        }
    }

    public string Sign(string method, string path, DateTimeOffset now)
    {
        var stamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return stamp + "." + Convert.ToHexStringLower(Compute(method, path, stamp));
    }

    public bool Verify(string value, string method, string path, DateTimeOffset now)
    {
        var separator = value.IndexOf('.');
        if (separator < 1 || value.Length - separator - 1 != 64 ||
            !long.TryParse(value.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var stamp) ||
            stamp < now.ToUnixTimeSeconds() - 30 || stamp > now.ToUnixTimeSeconds() + 30)
        {
            return false;
        }

        Span<byte> signature = stackalloc byte[32];
        return Convert.FromHexString(value.AsSpan(separator + 1), signature, out _, out _) ==
            System.Buffers.OperationStatus.Done &&
            CryptographicOperations.FixedTimeEquals(signature, Compute(method, path, value[..separator]));
    }

    private byte[] Compute(string method, string path, string stamp) =>
        HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"orgpilot-replay-v1\n{method}\n{path}\n{stamp}"));
}
