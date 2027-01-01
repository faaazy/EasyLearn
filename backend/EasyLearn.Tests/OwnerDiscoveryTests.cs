using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace EasyLearn.Tests;

public sealed class OwnerDiscoveryTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string Issuer = "https://sample.supabase.co/auth/v1";

    private sealed class Discovery(ECParameters key) : HttpMessageHandler
    {
        public int Fetches { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Fetches++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.AbsoluteUri switch
                {
                    Issuer + "/.well-known/openid-configuration" =>
                        JsonContent.Create(new { issuer = Issuer, jwks_uri = Issuer + "/.well-known/jwks.json" }),
                    Issuer + "/.well-known/jwks.json" => JsonContent.Create(new { keys = new[] { new
                    {
                        kty = "EC", crv = "P-256", alg = "ES256", use = "sig", kid = "demo",
                        x = Base64UrlEncoder.Encode(key.Q.X!), y = Base64UrlEncoder.Encode(key.Q.Y!)
                    } } }),
                    _ => throw new InvalidOperationException()
                }
            };
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task DiscoveryValidatesEs256AndRejectsAnonymousUsersWithoutDevelopmentFallback()
    {
        var owner = Guid.NewGuid();
        await using var demo = database.CreateApp(owner);
        using var seed = demo.CreateClient();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var discovery = new Discovery(key.ExportParameters(false));
        await using var secured = demo.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Auth:Issuer"] = Issuer, ["Auth:OwnerId"] = owner.ToString() }));
            builder.ConfigureServices(services => services.Configure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme, options => options.BackchannelHttpHandler = discovery));
        });
        using var client = secured.CreateClient();
        const string url = "/api/courses";
        using var badBody = await client.PostAsync(url, new StringContent("{"));
        Assert.Equal(HttpStatusCode.Unauthorized, badBody.StatusCode);
        Assert.True(badBody.Headers.CacheControl?.NoStore);
        Assert.Equal(0, discovery.Fetches);
        foreach (var anonymous in new[] { true, false })
        {
            var jwt = new JwtSecurityToken(Issuer, "authenticated",
                [new("sub", owner.ToString()), new("role", "authenticated"),
                 new("is_anonymous", anonymous.ToString(), System.Security.Claims.ClaimValueTypes.Boolean)],
                expires: DateTime.UtcNow.AddMinutes(2),
                signingCredentials: new SigningCredentials(new ECDsaSecurityKey(key) { KeyId = "demo" },
                    SecurityAlgorithms.EcdsaSha256));
            client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
            using var response = await client.GetAsync(url);
            Assert.Equal(anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(2, discovery.Fetches);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://sample.supabase.co/auth/v1")]
    [InlineData("https://sample.supabase.co/auth/v1?x=y")]
    public async Task PartialOrInvalidConfigurationDisablesDemo(string issuer)
    {
        await using var demo = database.CreateApp();
        await using var app = demo.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Issuer"] = issuer, ["Auth:OwnerId"] = Guid.NewGuid().ToString()
            })));
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/courses")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }
}
