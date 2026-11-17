using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BakaSync.Core.Sync;

public static class LessonKeys
{
    /// <summary>
    /// Builds a deterministic lesson identity. The Bakaláři API does not always
    /// expose an atom id, so the date, hour, subject and groups form the identity.
    /// </summary>
    public static string CreateLessonKey(
        DateOnly date,
        int hourId,
        string? atomId,
        IEnumerable<string> groupIds,
        string? subjectId)
    {
        if (!string.IsNullOrWhiteSpace(atomId))
        {
            return $"{date:yyyyMMdd}-{Slug(atomId)}";
        }

        var groups = string.Join("+", groupIds
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .OrderBy(g => g, StringComparer.Ordinal));

        return $"{date:yyyyMMdd}-{hourId}-{Slug(subjectId)}-{Slug(groups)}";
    }

    public static string CreateMappingKey(string accountId, string lessonKey)
        => $"bakasync:v1:{accountId}:{lessonKey}";

    public static string Hash(params string?[] values)
    {
        var builder = new StringBuilder();
        foreach (var value in values)
        {
            builder.Append(value ?? string.Empty);
            builder.Append('\u001f');
        }

        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
    }

    private static string Slug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "_";
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.Length == 0 ? "_" : builder.ToString();
    }
}

public static class PeriodText
{
    /// <summary>Extracts the first period number from strings like "1. - 3. hod" or "3. hod".</summary>
    public static int? TryParseFirstPeriod(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var digits = new StringBuilder();
        foreach (var ch in text.Trim())
        {
            if (char.IsDigit(ch))
            {
                digits.Append(ch);
                continue;
            }

            if (digits.Length > 0)
            {
                break;
            }
        }

        return digits.Length > 0
            && int.TryParse(digits.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}
