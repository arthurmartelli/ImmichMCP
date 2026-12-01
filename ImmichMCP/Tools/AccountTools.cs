using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ImmichMCP.Client;
using ImmichMCP.Models.Common;
using ImmichMCP.Services;

namespace ImmichMCP.Tools;

/// <summary>
/// MCP tools that link a signed-in user's own Immich API key, when the server signs
/// users in through OIDC, so the other tools act as them.
/// </summary>
[McpServerToolType]
public static class AccountTools
{
    [McpServerTool(Name = "immich_account_link")]
    [Description("Link your Immich account, so the other tools act as you. Only for servers that sign you in. " +
                 "In Immich, open Account Settings > API Keys, create a key with the permissions the assistant should have, " +
                 "and pass it here. Linking again replaces the key.")]
    public static async Task<string> Link(
        ImmichClient client,
        ImmichAccounts accounts,
        IHttpContextAccessor httpContext,
        [Description("An Immich API key of your own")] string apiKey,
        CancellationToken cancellationToken = default)
    {
        var subject = SubjectOf(httpContext);
        var user = await client.GetUserForKeyAsync(apiKey.Trim(), cancellationToken).ConfigureAwait(false);
        accounts.Link(subject, apiKey.Trim());

        var response = McpResponse<object>.Success(
            new { linked = true, name = user.Name, email = user.Email },
            new McpMeta { ImmichBaseUrl = client.BaseUrl });
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "immich_account_unlink")]
    [Description("Forget the Immich API key you linked. Delete it in Immich too, under Account Settings > API Keys.")]
    public static string Unlink(ImmichClient client, ImmichAccounts accounts, IHttpContextAccessor httpContext)
    {
        var unlinked = accounts.Unlink(SubjectOf(httpContext));

        var response = McpResponse<object>.Success(
            new { unlinked },
            new McpMeta { ImmichBaseUrl = client.BaseUrl });
        return JsonSerializer.Serialize(response);
    }

    private static string SubjectOf(IHttpContextAccessor httpContext) =>
        ImmichAccounts.SubjectOf(httpContext.HttpContext?.User)
        ?? throw new McpException("This server uses one API key for everyone, so there's no account to link.");
}
