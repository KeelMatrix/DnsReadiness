using System.Net;

namespace KeelMatrix.DnsReadiness;

internal static class DnsNames
{
    internal static bool LetterOrDigit(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';

    internal static string? Normalize(string? input, bool nameserver = false)
    {
        if (string.IsNullOrEmpty(input) || input!.Length > 254) return null;
        string name = input.EndsWith(".", StringComparison.Ordinal) ? input.Substring(0, input.Length - 1) : input;
        if (name.Length > 253 || IPAddress.TryParse(name, out _)) return null;
        foreach (string label in name.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[label.Length - 1] == '-') return null;
            if (!label.All(c => LetterOrDigit(c) || c == '-' || (!nameserver && c == '_'))) return null;
        }
        return name.ToLowerInvariant() + ".";
    }

    internal static string Owner(string challengeOwner)
    {
        string? name = Normalize(challengeOwner);
        if (name == null || !name.StartsWith("_acme-challenge.", StringComparison.Ordinal))
            throw new ArgumentException("Supply an ASCII DNS-01 owner beginning with the _acme-challenge label. Hyphens are allowed only inside labels.", nameof(challengeOwner));
        return name;
    }

    internal static void ValidateValue(string expectedValue)
    {
        if (expectedValue == null || expectedValue.Length != 43 || !expectedValue.All(c => LetterOrDigit(c) || c is '_' or '-'))
            throw new ArgumentException("Supply exactly 43 ASCII base64url characters.", nameof(expectedValue));
    }

    internal static bool MatchesTxt(byte[]? data, string expected)
    {
        if (data == null) return false;
        int matched = 0;
        for (int i = 0; i < data.Length;)
        {
            int length = data[i++];
            if (i + length > data.Length || matched + length > expected.Length) return false;
            for (int j = 0; j < length; j++) if (data[i++] != expected[matched++]) return false;
        }
        return matched == expected.Length;
    }
}
