namespace BakaSync.Core.Models;

/// <summary>
/// A school account. Passwords are never stored; only the token set is persisted
/// in the platform secure store.
/// </summary>
public sealed record Account
{
    public required string Id { get; init; }
    public required Uri SchoolBaseUrl { get; init; }
    public required string UserId { get; init; }
    public string? DisplayName { get; init; }
    public string? ClassName { get; init; }
    public string? SchoolName { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
}

public sealed record TokenSet
{
    public required string AccessToken { get; init; }
    public required string RefreshToken { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public string TokenType { get; init; } = "Bearer";

    public bool IsExpiring(DateTimeOffset now, TimeSpan skew) => ExpiresAtUtc - skew <= now;
}

public sealed record BakalariLoginResult
{
    public required string AccessToken { get; init; }
    public required string RefreshToken { get; init; }
    public required TimeSpan ExpiresIn { get; init; }
    public string TokenType { get; init; } = "Bearer";
    public string? ApiVersion { get; init; }

    public TokenSet ToTokenSet(DateTimeOffset now) => new()
    {
        AccessToken = AccessToken,
        RefreshToken = RefreshToken,
        ExpiresAtUtc = now + (ExpiresIn > TimeSpan.Zero ? ExpiresIn : TimeSpan.FromMinutes(10)),
        TokenType = TokenType
    };
}

public sealed record BakalariUser
{
    public required string UserId { get; init; }
    public string? FullName { get; init; }
    public string? ClassAbbrev { get; init; }
    public string? ClassName { get; init; }
    public string? SchoolName { get; init; }
    public string? UserType { get; init; }
}
