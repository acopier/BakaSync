using System.Security.Cryptography;
using System.Text;
using BakaSync.Core.Models;

namespace BakaSync.Core.Validation;

public static class SchoolUrl
{
    /// <summary>
    /// Normalizes a school base URL. The URL must be absolute HTTPS (HTTP is
    /// allowed only for localhost development) and is returned with a trailing
    /// slash so relative API paths resolve correctly.
    /// </summary>
    public static bool TryNormalize(string? input, out Uri? baseUrl, out string? error)
    {
        baseUrl = null;
        error = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Enter your school's Bakaláři URL.";
            return false;
        }

        var text = input.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            error = "That does not look like a valid URL.";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !(string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                 && uri.IsLoopback))
        {
            error = "Use an HTTPS address for your school.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Do not include a username or password in the school URL.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "Use only the base address, without query string or fragment.";
            return false;
        }

        var builder = new UriBuilder(uri)
        {
            Path = uri.AbsolutePath.TrimEnd('/') + "/",
            Query = string.Empty,
            Fragment = string.Empty
        };

        // Users commonly paste the web login address. The API lives at the
        // school root, so remove a trailing /login segment.
        var path = builder.Path;
        if (path.EndsWith("/login/", StringComparison.OrdinalIgnoreCase))
        {
            builder.Path = path[..^"login/".Length];
        }

        baseUrl = builder.Uri;
        return true;
    }

    /// <summary>Stable, opaque account id based on the school URL and Bakaláři user id.</summary>
    public static string CreateAccountId(Uri schoolBaseUrl, string userId)
    {
        var input = Encoding.UTF8.GetBytes($"{schoolBaseUrl.AbsoluteUri.ToLowerInvariant()}|{userId}");
        var hash = SHA256.HashData(input);
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }
}
