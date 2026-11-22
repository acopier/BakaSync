using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;

namespace BakaSync.Core.Sync;

/// <summary>
/// Account-scoped API session. Automatically refreshes the access token before
/// expiry and retries a single request after a 401.
/// </summary>
public sealed class BakalariSession
{
    private static readonly TimeSpan ExpirySkew = TimeSpan.FromMinutes(2);

    private readonly IBakalariClient _client;
    private readonly ITokenStore _tokens;
    private readonly Account _account;
    private readonly TimeProvider _time;
    private TokenSet? _cached;

    public BakalariSession(
        IBakalariClient client,
        ITokenStore tokens,
        Account account,
        TimeProvider time)
    {
        _client = client;
        _tokens = tokens;
        _account = account;
        _time = time;
    }

    public Task<BakalariUser> GetUserAsync(CancellationToken cancellationToken)
        => ExecuteAsync(
            (token, ct) => _client.GetUserAsync(_account.SchoolBaseUrl, token, ct),
            cancellationToken);

    public Task<TimetableSnapshot> GetTimetableAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
        => ExecuteAsync(
            (token, ct) => _client.GetTimetableAsync(_account.SchoolBaseUrl, token, from, to, ct),
            cancellationToken);

    public Task<TimetableSnapshot> GetPermanentTimetableAsync(CancellationToken cancellationToken)
        => ExecuteAsync(
            (token, ct) => _client.GetPermanentTimetableAsync(_account.SchoolBaseUrl, token, ct),
            cancellationToken);

    public Task<IReadOnlyList<Substitution>> GetSubstitutionsAsync(DateOnly from, CancellationToken cancellationToken)
        => ExecuteAsync(
            (token, ct) => _client.GetSubstitutionsAsync(_account.SchoolBaseUrl, token, from, ct),
            cancellationToken);

    public Task<IReadOnlyList<SchoolEvent>> GetMyEventsAsync(DateOnly from, CancellationToken cancellationToken)
        => ExecuteAsync(
            (token, ct) => _client.GetMyEventsAsync(_account.SchoolBaseUrl, token, from, ct),
            cancellationToken);

    private async Task<T> ExecuteAsync<T>(
        Func<string, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var tokens = await GetValidTokenAsync(forceRefresh: false, cancellationToken);
        try
        {
            return await action(tokens.AccessToken, cancellationToken);
        }
        catch (BakalariAuthenticationException)
        {
            tokens = await GetValidTokenAsync(forceRefresh: true, cancellationToken);
            return await action(tokens.AccessToken, cancellationToken);
        }
    }

    private async Task<TokenSet> GetValidTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var tokens = _cached ?? await _tokens.GetAsync(_account.Id, cancellationToken);
        if (tokens is null)
        {
            throw new BakalariAuthenticationException("No stored credentials. Sign in again.");
        }

        if (!forceRefresh && !tokens.IsExpiring(_time.GetUtcNow(), ExpirySkew))
        {
            _cached = tokens;
            return tokens;
        }

        BakalariLoginResult refreshed;
        try
        {
            refreshed = await _client.RefreshAsync(_account.SchoolBaseUrl, tokens.RefreshToken, cancellationToken);
        }
        catch (BakalariAuthenticationException ex)
        {
            await _tokens.DeleteAsync(_account.Id, CancellationToken.None);
            _cached = null;
            throw new BakalariAuthenticationException("Your session has expired. Sign in again.", ex);
        }

        var next = refreshed.ToTokenSet(_time.GetUtcNow());
        await _tokens.SaveAsync(_account.Id, next, cancellationToken);
        _cached = next;
        return next;
    }
}
