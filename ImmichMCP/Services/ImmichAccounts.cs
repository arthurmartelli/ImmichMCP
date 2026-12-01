using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace ImmichMCP.Services;

/// <summary>
/// The Immich API keys that signed-in users link to their OIDC subject, one file each,
/// named by a hash of the subject so the directory lists no one.
/// </summary>
public sealed class ImmichAccounts
{
    public const string NotLinkedMessage =
        "Your Immich account isn't linked yet. In Immich, open Account Settings > API Keys, " +
        "create a key with the permissions the assistant should have, and call immich_account_link with it.";

    private readonly string _directory;

    public ImmichAccounts(string directory)
    {
        _directory = directory;
    }

    /// <summary>
    /// The OIDC subject of a signed-in caller, or null for anyone else.
    /// </summary>
    public static string? SubjectOf(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    public string? GetKey(string subject)
    {
        var path = PathFor(subject);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    public void Link(string subject, string apiKey)
    {
        Directory.CreateDirectory(_directory);
        var path = PathFor(subject);
        var temporary = path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using (var writer = new StreamWriter(temporary, Encoding.UTF8, options))
        {
            writer.Write(apiKey);
        }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// Forgets a subject's key, returning whether one was linked.
    /// </summary>
    public bool Unlink(string subject)
    {
        var path = PathFor(subject);
        if (!File.Exists(path))
        {
            return false;
        }
        File.Delete(path);
        return true;
    }

    private string PathFor(string subject) =>
        Path.Combine(_directory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(subject))));
}
