namespace ImmichMCP.Configuration;

/// <summary>
/// Configuration options for connecting to the Immich API.
/// </summary>
public class ImmichOptions
{
    /// <summary>
    /// Base URL of the Immich instance (e.g., https://photos.example.com).
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// The address users reach Immich at, for the links the tools hand back. Unset, links use
    /// <see cref="BaseUrl"/>, which users can't open when it's an internal address.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>
    /// API key for authentication. Optional with <see cref="OidcIssuer"/>, where it serves
    /// only callers that aren't signed in, such as the upload endpoint's.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The issuer of users' OIDC access tokens. Set, the HTTP transport's MCP endpoint takes
    /// only requests with a token the issuer's userinfo endpoint accepts, and each user's
    /// requests to Immich use the API key they linked.
    /// </summary>
    public string? OidcIssuer { get; set; }

    /// <summary>
    /// Where signed-in users' linked API keys are kept.
    /// </summary>
    public string AccountsDirectory { get; set; } = "accounts";

    /// <summary>
    /// Maximum page size for paginated requests.
    /// </summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// Download mode: "url" returns URLs, "base64" returns encoded content.
    /// </summary>
    public string DownloadMode { get; set; } = "url";

    /// <summary>
    /// Maximum asset size (in bytes) returned inline when DownloadMode is "base64".
    /// </summary>
    public long MaxInlineDownloadBytes { get; set; } = 25 * 1024 * 1024;
}
