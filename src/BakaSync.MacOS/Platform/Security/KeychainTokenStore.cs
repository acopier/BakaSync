using System.Text.Json;
using System.Text.Json.Serialization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Foundation;
using global::Security;

namespace BakaSync.MacOS.Platform.Security;

/// <summary>
/// Stores the access/refresh token pair as one generic-password item in the
/// user's login Keychain. Passwords themselves are never persisted.
/// </summary>
public sealed class KeychainTokenStore : ITokenStore
{
    private const string ServiceName = "cz.bakasync.app.tokens";

    public Task<TokenSet?> GetAsync(string accountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var query = CreateQuery(accountId);
        var data = SecKeyChain.QueryAsData(query, wantPersistentReference: false, out var status);
        if (status == SecStatusCode.ItemNotFound)
        {
            return Task.FromResult<TokenSet?>(null);
        }

        if (status != SecStatusCode.Success || data is null)
        {
            throw new InvalidOperationException($"The stored token could not be read from the Keychain ({status}).");
        }

        using (data)
        {
            var tokens = JsonSerializer.Deserialize(data.ToArray(), TokenJsonContext.Default.TokenSet);
            if (tokens is null)
            {
                throw new InvalidOperationException("The stored token could not be decoded.");
            }

            return Task.FromResult<TokenSet?>(tokens);
        }
    }

    public Task SaveAsync(string accountId, TokenSet tokens, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        RemoveQuietly(accountId);

        using var value = NSData.FromArray(
            JsonSerializer.SerializeToUtf8Bytes(tokens, TokenJsonContext.Default.TokenSet));
        using var record = CreateQuery(accountId);
        record.Accessible = SecAccessible.AfterFirstUnlock;
        record.ValueData = value;

        var status = SecKeyChain.Add(record);
        if (status != SecStatusCode.Success)
        {
            throw new InvalidOperationException($"The token could not be stored in the Keychain ({status}).");
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(string accountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RemoveQuietly(accountId);
        return Task.CompletedTask;
    }

    private static SecRecord CreateQuery(string accountId) => new(SecKind.GenericPassword)
    {
        Service = ServiceName,
        Account = accountId
    };

    private static void RemoveQuietly(string accountId)
    {
        using var query = CreateQuery(accountId);
        var status = SecKeyChain.Remove(query);
        if (status is not (SecStatusCode.Success or SecStatusCode.ItemNotFound))
        {
            throw new InvalidOperationException($"The stored token could not be removed from the Keychain ({status}).");
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TokenSet))]
internal sealed partial class TokenJsonContext : JsonSerializerContext;
