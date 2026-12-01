using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ImmichMCP.Configuration;
using ImmichMCP.Services;

namespace ImmichMCP.Client;

/// <summary>
/// HTTP message handler that adds an Immich API key to requests: the key a signed-in
/// caller linked, or else the server's own. A request that already carries a key, such
/// as one checking a key before it's linked, keeps it.
/// </summary>
public class ImmichAuthHandler : DelegatingHandler
{
    public const string ApiKeyHeader = "x-api-key";

    private readonly ImmichOptions _options;
    private readonly ImmichAccounts _accounts;
    private readonly IHttpContextAccessor _httpContext;

    public ImmichAuthHandler(IOptions<ImmichOptions> options, ImmichAccounts accounts, IHttpContextAccessor httpContext)
    {
        _options = options.Value;
        _accounts = accounts;
        _httpContext = httpContext;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains(ApiKeyHeader))
        {
            var key = KeyForCaller();
            if (!string.IsNullOrEmpty(key))
            {
                request.Headers.Add(ApiKeyHeader, key);
            }
        }

        return base.SendAsync(request, cancellationToken);
    }

    private string? KeyForCaller()
    {
        var subject = string.IsNullOrEmpty(_options.OidcIssuer) ? null : ImmichAccounts.SubjectOf(_httpContext.HttpContext?.User);
        if (subject == null)
        {
            return _options.ApiKey;
        }

        return _accounts.GetKey(subject) ?? throw new McpException(ImmichAccounts.NotLinkedMessage);
    }
}
