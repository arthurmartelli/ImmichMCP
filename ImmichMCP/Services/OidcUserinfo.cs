using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImmichMCP.Services;

/// <summary>
/// Finds who an OIDC access token belongs to by asking the provider's userinfo endpoint,
/// so tokens from any of the provider's clients work, whatever their audience. Answers
/// are kept for a minute, so a conversation's tool calls don't each reach the provider.
/// </summary>
public sealed class OidcUserinfo
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);

    private readonly HttpClient _http;
    private readonly string _issuer;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, (ClaimsPrincipal User, DateTimeOffset Expires)> _cache = new();
    private string? _endpoint;

    public OidcUserinfo(HttpClient http, string issuer, TimeProvider? time = null)
    {
        _http = http;
        _issuer = issuer;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Returns the token's user, with their subject as the name identifier, or null when
    /// the provider rejects the token.
    /// </summary>
    public async Task<ClaimsPrincipal?> GetUserAsync(string token, CancellationToken cancellationToken)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var now = _time.GetUtcNow();

        foreach (var entry in _cache)
        {
            if (entry.Value.Expires <= now)
            {
                _cache.TryRemove(entry.Key, out _);
            }
        }

        if (_cache.TryGetValue(key, out var cached))
        {
            return cached.User;
        }

        var user = await LookupAsync(token, cancellationToken).ConfigureAwait(false);
        if (user != null)
        {
            _cache[key] = (user, now + CacheDuration);
        }
        return user;
    }

    private async Task<ClaimsPrincipal?> LookupAsync(string token, CancellationToken cancellationToken)
    {
        _endpoint ??= await DiscoverAsync(cancellationToken).ConfigureAwait(false);

        using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return null;
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Userinfo at {_endpoint} answered HTTP {(int)response.StatusCode}.");
        }

        var claims = await response.Content.ReadFromJsonAsync<Userinfo>(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(claims?.Subject))
        {
            throw new InvalidOperationException($"Userinfo at {_endpoint} named no subject (sub).");
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, claims.Subject),
            .. claims.Email is { Length: > 0 } email ? [new Claim(ClaimTypes.Email, email)] : Array.Empty<Claim>(),
            .. claims.Name is { Length: > 0 } name ? [new Claim(ClaimTypes.Name, name)] : Array.Empty<Claim>(),
        ], authenticationType: "oidc");
        return new ClaimsPrincipal(identity);
    }

    private async Task<string> DiscoverAsync(CancellationToken cancellationToken)
    {
        var url = _issuer.TrimEnd('/') + "/.well-known/openid-configuration";
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"OIDC discovery at {url} answered HTTP {(int)response.StatusCode}; check OIDC_ISSUER.");
        }

        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.RootElement.TryGetProperty("userinfo_endpoint", out var endpoint) && endpoint.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"OIDC discovery at {url} names no userinfo_endpoint.");
    }

    private sealed record Userinfo(
        [property: JsonPropertyName("sub")] string? Subject,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("name")] string? Name);
}
