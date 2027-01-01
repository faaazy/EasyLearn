using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace EasyLearn.Tests;

public sealed class OwnerAuthTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string Issuer = "https://sample.supabase.co/auth/v1";
    private const string Courses = "/api/courses";
    private record Course(Guid Id, string Title);

    private static string Token(RSA key, Guid subject, string role = "authenticated",
        string issuer = Issuer, string audience = "authenticated", int minutes = 10)
    {
        var signingKey = new RsaSecurityKey(key) { KeyId = "sample" };
        var token = new JwtSecurityToken(issuer, audience,
            [new("sub", subject.ToString()), new("role", role)],
            expires: DateTime.UtcNow.AddMinutes(minutes),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void Configure(IWebHostBuilder builder, Guid owner, RSA key)
    {
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Auth:Issuer"] = Issuer, ["Auth:OwnerId"] = owner.ToString() }));
        var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
        metadata.SigningKeys.Add(new RsaSecurityKey(key.ExportParameters(false)) { KeyId = "sample" });
        builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme, options =>
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata)));
    }

    [Fact]
    public async Task ProductionAllowsOnlyTheConfiguredOwnerToReadAndWriteCoursesAndActivity()
    {
        var owner = Guid.NewGuid();
        await using var development = database.CreateApp(owner);
        using var seed = development.CreateClient();
        var sample = Assert.Single((await seed.GetFromJsonAsync<Course[]>(Courses))!);

        using var key = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);
        await using var production = database.CreateApp(environment: "Production");
        await using var app = production.WithWebHostBuilder(builder => Configure(builder, owner, key));
        using var client = app.CreateClient();
        var request = new { title = "Practice", studyLanguage = "en", explanationLanguage = "ru" };
        var recent = new { type = "recent", courseId = sample.Id, kind = "lesson" };

        async Task RejectAsync(string? token)
        {
            client.DefaultRequestHeaders.Authorization = token is null ? null : new("Bearer", token);
            using var read = await client.GetAsync(Courses);
            using var write = await client.PostAsJsonAsync(Courses, request);
            using var activity = await client.GetAsync("/api/activity");
            using var edit = await client.PatchAsJsonAsync("/api/activity", recent);
            Assert.All([read, write, activity, edit], response =>
            {
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
            });
        }

        client.DefaultRequestHeaders.Add("X-Owner-Id", owner.ToString());
        await RejectAsync(null);
        await RejectAsync(Token(key, Guid.NewGuid()));
        await RejectAsync(Token(key, owner, role: "service_role"));
        await RejectAsync(Token(key, owner, issuer: "https://other.supabase.co/auth/v1"));
        await RejectAsync(Token(key, owner, audience: "other"));
        await RejectAsync(Token(key, owner, minutes: -10));
        await RejectAsync(Token(otherKey, owner));

        client.DefaultRequestHeaders.Authorization = new("Bearer", Token(key, owner));
        (await client.PatchAsJsonAsync("/api/activity", recent)).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/activity")).EnsureSuccessStatusCode();
        using var created = await client.PostAsJsonAsync(Courses, request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        var course = (await created.Content.ReadFromJsonAsync<Course>())!;
        Assert.Equal(request.title, course.Title);
        using var listed = await client.GetAsync(Courses);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl?.NoStore);
        var courses = await listed.Content.ReadFromJsonAsync<Course[]>();
        Assert.Equivalent(new[] { sample, course }, courses, strict: true);
        await RejectAsync(null);
    }

    private record Branch(Guid Id, string Kind);
    private record Turn(Guid Id, Guid? ClientMessageId, string Text);
    private record History(Turn[] Items);

    [Fact]
    public async Task ProductionRestartPreservesOneTurnAndRejectsAnotherSubjectWithTheDirectLink()
    {
        var owner = Guid.NewGuid();
        using var key = RSA.Create(2048);
        var message = new { clientMessageId = Guid.NewGuid(), text = "One return ticket, please." };
        string path;

        // Only Development applies migrations. Create the new lesson through the protected API.
        await using (var setup = database.CreateApp(owner))
        using (var seed = setup.CreateClient())
            (await seed.GetAsync(Courses)).EnsureSuccessStatusCode();

        await using (var server = database.CreateApp(environment: "Production"))
        await using (var app = server.WithWebHostBuilder(builder => Configure(builder, owner, key)))
        using (var desktop = app.CreateClient())
        {
            desktop.DefaultRequestHeaders.Authorization = new("Bearer", Token(key, owner));
            using var created = await desktop.PostAsJsonAsync(Courses,
                new { title = "Train travel", studyLanguage = "en", explanationLanguage = "ru" });
            var course = (await created.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Course>())!;
            var branches = await desktop.GetFromJsonAsync<Branch[]>($"{Courses}/{course.Id}/conversations");
            var lesson = Assert.Single(branches!, branch => branch.Kind == "lesson");
            path = $"/api/conversations/{lesson.Id}/messages";
            using var sent = await desktop.PostAsJsonAsync(path, message);
            sent.EnsureSuccessStatusCode();
        }

        await using var restarted = database.CreateApp(environment: "Production");
        await using var instance = restarted.WithWebHostBuilder(builder => Configure(builder, owner, key));
        using var other = instance.CreateClient();
        other.DefaultRequestHeaders.Authorization = new("Bearer", Token(key, Guid.NewGuid()));
        using var deniedRead = await other.GetAsync(path);
        using var deniedWrite = await other.PostAsJsonAsync(path,
            new { clientMessageId = Guid.NewGuid(), text = "Unrelated lesson" });
        Assert.Equal(HttpStatusCode.Unauthorized, deniedRead.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedWrite.StatusCode);

        using var phone = instance.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new("Bearer", Token(key, owner));
        var original = (await phone.GetFromJsonAsync<History>(path))!;
        Assert.Equal(2, original.Items.Length);
        Assert.Equal(message.text, Assert.Single(original.Items,
            item => item.ClientMessageId == message.clientMessageId).Text);

        using var retry = await phone.PostAsJsonAsync(path, message);
        retry.EnsureSuccessStatusCode();
        var history = (await phone.GetFromJsonAsync<History>(path))!;
        Assert.Equal(original.Items, history.Items);
    }
}
