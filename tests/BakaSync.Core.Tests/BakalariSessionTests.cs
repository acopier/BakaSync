using BakaSync.Core;
using BakaSync.Core.Models;
using BakaSync.Core.Sync;

namespace BakaSync.Core.Tests;

public sealed class BakalariSessionTests
{
    private static readonly DateOnly Date = new(2026, 11, 17);

    [Fact]
    public async Task UsesStoredTokenWithoutRefreshingWhenItIsValid()
    {
        var time = new ManualTimeProvider();
        var tokens = new FakeTokenStore();
        var account = TestData.Account();
        tokens.Tokens[account.Id] = TestData.ValidTokens(time.GetUtcNow());

        var client = new FakeBakalariClient
        {
            TimetableHandler = (_, token, _, _, _) =>
            {
                Assert.Equal("access-valid", token);
                return Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)));
            }
        };

        var session = new BakalariSession(client, tokens, account, time);

        await session.GetTimetableAsync(Date, Date, CancellationToken.None);

        Assert.Equal(0, client.RefreshCalls);
        Assert.Equal(["access-valid"], client.UsedAccessTokens);
    }

    [Fact]
    public async Task RefreshesAndPersistsTheTokenBeforeItExpires()
    {
        var time = new ManualTimeProvider();
        var tokens = new FakeTokenStore();
        var account = TestData.Account();
        tokens.Tokens[account.Id] = new TokenSet
        {
            AccessToken = "old",
            RefreshToken = "refresh-1",
            ExpiresAtUtc = time.GetUtcNow().AddSeconds(5)
        };

        var client = new FakeBakalariClient
        {
            RefreshHandler = (_, refreshToken, _) =>
            {
                Assert.Equal("refresh-1", refreshToken);
                return Task.FromResult(new BakalariLoginResult
                {
                    AccessToken = "new",
                    RefreshToken = "refresh-2",
                    ExpiresIn = TimeSpan.FromHours(1)
                });
            },
            TimetableHandler = (_, token, _, _, _) =>
            {
                Assert.Equal("new", token);
                return Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)));
            }
        };

        var session = new BakalariSession(client, tokens, account, time);

        await session.GetTimetableAsync(Date, Date, CancellationToken.None);

        Assert.Equal(1, client.RefreshCalls);
        Assert.Equal("new", tokens.Tokens[account.Id].AccessToken);
        Assert.Equal("refresh-2", tokens.Tokens[account.Id].RefreshToken);
    }

    [Fact]
    public async Task RetriesOnceAfterA401UsingAFreshToken()
    {
        var time = new ManualTimeProvider();
        var tokens = new FakeTokenStore();
        var account = TestData.Account();
        tokens.Tokens[account.Id] = TestData.ValidTokens(time.GetUtcNow());

        var attempts = 0;
        var client = new FakeBakalariClient
        {
            RefreshHandler = (_, _, _) => Task.FromResult(new BakalariLoginResult
            {
                AccessToken = "refreshed",
                RefreshToken = "refresh-2",
                ExpiresIn = TimeSpan.FromHours(1)
            }),
            TimetableHandler = (_, token, _, _, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new BakalariAuthenticationException("expired");
                }

                Assert.Equal("refreshed", token);
                return Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)));
            }
        };

        var session = new BakalariSession(client, tokens, account, time);

        var snapshot = await session.GetTimetableAsync(Date, Date, CancellationToken.None);

        Assert.Single(snapshot.Days);
        Assert.Equal(1, client.RefreshCalls);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task ClearsTokensWhenTheRefreshTokenIsRejected()
    {
        var time = new ManualTimeProvider();
        var tokens = new FakeTokenStore();
        var account = TestData.Account();
        tokens.Tokens[account.Id] = new TokenSet
        {
            AccessToken = "old",
            RefreshToken = "bad",
            ExpiresAtUtc = time.GetUtcNow().AddSeconds(1)
        };

        var client = new FakeBakalariClient
        {
            RefreshHandler = (_, _, _) => throw new BakalariAuthenticationException("invalid_grant")
        };

        var session = new BakalariSession(client, tokens, account, time);

        var exception = await Assert.ThrowsAsync<BakalariAuthenticationException>(
            () => session.GetTimetableAsync(Date, Date, CancellationToken.None));

        Assert.Contains("expired", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(tokens.Tokens.ContainsKey(account.Id));
    }

    [Fact]
    public async Task ThrowsWhenNoTokensAreStored()
    {
        var time = new ManualTimeProvider();
        var tokens = new FakeTokenStore();
        var session = new BakalariSession(new FakeBakalariClient(), tokens, TestData.Account(), time);

        await Assert.ThrowsAsync<BakalariAuthenticationException>(
            () => session.GetTimetableAsync(Date, Date, CancellationToken.None));
    }
}
