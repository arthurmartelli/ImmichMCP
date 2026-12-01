using System.Net;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using RichardSzalay.MockHttp;
using ImmichMCP.Client;
using ImmichMCP.Configuration;
using ImmichMCP.Services;
using ImmichMCP.Tools;

namespace ImmichMCP.Tests.Services;

/// <summary>
/// Signed-in users: their token is checked at the provider's userinfo endpoint, they link
/// their own Immich API key, and requests to Immich then use it.
/// </summary>
public class SignInTests : IDisposable
{
    private const string Issuer = "https://auth.example.com/application/o/mcp/";
    private const string Userinfo = "https://auth.example.com/application/o/userinfo/";
    private const string Immich = "https://photos.example.com/";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "immichmcp-" + Guid.NewGuid());
    private readonly HttpContextAccessor _httpContext = new() { HttpContext = new DefaultHttpContext() };
    private readonly MockHttpMessageHandler _immich = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static MockHttpMessageHandler Provider()
    {
        var provider = new MockHttpMessageHandler();
        provider.When(Issuer + ".well-known/openid-configuration")
            .Respond("application/json", $$"""{"issuer":"{{Issuer}}","userinfo_endpoint":"{{Userinfo}}"}""");
        provider.When(Userinfo).WithHeaders("Authorization", "Bearer good")
            .Respond("application/json", """{"sub":"user-1","email":"ada@example.com","name":"Ada"}""");
        provider.When(Userinfo).Respond(HttpStatusCode.Unauthorized);
        return provider;
    }

    private ImmichClient Client(string serverKey = "", string? issuer = Issuer)
    {
        var options = Options.Create(new ImmichOptions { BaseUrl = Immich, ApiKey = serverKey, OidcIssuer = issuer, AccountsDirectory = _directory });
        var handler = new ImmichAuthHandler(options, new ImmichAccounts(_directory), _httpContext) { InnerHandler = _immich };
        var http = new HttpClient(handler) { BaseAddress = new Uri(Immich) };
        return new ImmichClient(http, options, NullLogger<ImmichClient>.Instance);
    }

    private async Task SignInAsync(string token)
    {
        var user = await new OidcUserinfo(Provider().ToHttpClient(), Issuer).GetUserAsync(token, CancellationToken.None);
        _httpContext.HttpContext!.User = user!;
    }

    [Fact]
    public async Task Userinfo_NamesTheTokensUser()
    {
        var user = await new OidcUserinfo(Provider().ToHttpClient(), Issuer).GetUserAsync("good", CancellationToken.None);

        user.Should().NotBeNull();
        user!.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be("user-1");
        user!.FindFirstValue(ClaimTypes.Email).Should().Be("ada@example.com");
        user.Identity!.IsAuthenticated.Should().BeTrue();
    }

    [Fact]
    public async Task Userinfo_RejectsATokenTheProviderRejects()
    {
        var user = await new OidcUserinfo(Provider().ToHttpClient(), Issuer).GetUserAsync("bad", CancellationToken.None);

        user.Should().BeNull();
    }

    [Fact]
    public async Task Userinfo_AsksTheProviderOncePerTokenAMinute()
    {
        var provider = new MockHttpMessageHandler();
        provider.When(Issuer + ".well-known/openid-configuration")
            .Respond("application/json", $$"""{"userinfo_endpoint":"{{Userinfo}}"}""");
        var lookups = provider.When(Userinfo).Respond("application/json", """{"sub":"user-1"}""");
        var time = new ManualTime();
        var userinfo = new OidcUserinfo(provider.ToHttpClient(), Issuer, time);

        await userinfo.GetUserAsync("good", CancellationToken.None);
        await userinfo.GetUserAsync("good", CancellationToken.None);
        provider.GetMatchCount(lookups).Should().Be(1);

        time.Advance(TimeSpan.FromMinutes(2));
        await userinfo.GetUserAsync("good", CancellationToken.None);
        provider.GetMatchCount(lookups).Should().Be(2);
    }

    [Fact]
    public async Task UnlinkedUser_IsToldHowToLink()
    {
        await SignInAsync("good");

        var act = () => Client(serverKey: "server-key").GetAlbumsAsync();

        (await act.Should().ThrowAsync<McpException>()).WithMessage("*immich_account_link*");
    }

    [Fact]
    public async Task LinkedUser_ActsWithTheirOwnKey()
    {
        await SignInAsync("good");
        _immich.When(Immich + "api/users/me").WithHeaders("x-api-key", "ada-key")
            .Respond("application/json", """{"id":"u1","email":"ada@example.com","name":"Ada"}""");
        var albums = _immich.When(Immich + "api/albums").WithHeaders("x-api-key", "ada-key").Respond("application/json", "[]");
        var client = Client(serverKey: "server-key");

        var linked = await AccountTools.Link(client, new ImmichAccounts(_directory), _httpContext, " ada-key ");
        await client.GetAlbumsAsync();

        linked.Should().Contain("ada@example.com");
        _immich.GetMatchCount(albums).Should().Be(1);
        Directory.GetFiles(_directory).Should().ContainSingle()
            .Which.Should().NotContain("user-1", "the directory shouldn't list who linked");
    }

    [Fact]
    public async Task Link_RefusesAKeyImmichRejects()
    {
        await SignInAsync("good");
        _immich.When(Immich + "api/users/me").Respond(HttpStatusCode.Unauthorized);

        var act = () => AccountTools.Link(Client(), new ImmichAccounts(_directory), _httpContext, "wrong");

        await act.Should().ThrowAsync<ImmichApiException>();
        new ImmichAccounts(_directory).GetKey("user-1").Should().BeNull();
    }

    [Fact]
    public async Task Unlink_ForgetsTheKey()
    {
        await SignInAsync("good");
        var accounts = new ImmichAccounts(_directory);
        accounts.Link("user-1", "ada-key");

        var unlinked = AccountTools.Unlink(Client(), accounts, _httpContext);

        unlinked.Should().Contain("\"unlinked\":true");
        accounts.GetKey("user-1").Should().BeNull();
    }

    [Fact]
    public async Task WithoutOidc_EveryoneUsesTheServersKey()
    {
        var albums = _immich.When(Immich + "api/albums").WithHeaders("x-api-key", "server-key").Respond("application/json", "[]");

        await Client(serverKey: "server-key", issuer: null).GetAlbumsAsync();

        _immich.GetMatchCount(albums).Should().Be(1);
        var link = () => AccountTools.Link(Client(issuer: null), new ImmichAccounts(_directory), _httpContext, "key");
        await link.Should().ThrowAsync<McpException>();
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
