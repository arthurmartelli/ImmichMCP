using System.Text.Json.Serialization;

namespace ImmichMCP.Models.Users;

/// <summary>
/// The Immich user an API key belongs to.
/// </summary>
public record User
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;
}
