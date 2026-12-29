using EasyLearn.Api.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace EasyLearn.Api;

internal sealed record OwnerAccess(Guid DemoId, Guid OwnerId, string? Issuer)
{
    internal static OwnerAccess Read(IConfiguration config, IHostEnvironment environment)
    {
        if (!config.GetSection("Auth").Exists() && environment.IsDevelopment()
            && Guid.TryParse(config["DevelopmentOwnerId"], out var demo))
            return new(demo, Guid.Empty, null);

        var issuer = config["Auth:Issuer"];
        if (!Guid.TryParse(config["Auth:OwnerId"], out var owner) || owner == Guid.Empty
            || !Uri.TryCreate(issuer, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || issuer != $"https://{uri.Host}/auth/v1")
            return new(Guid.Empty, Guid.Empty, null);
        return new(Guid.Empty, owner, issuer);
    }

    internal void Configure(JwtBearerOptions options)
    {
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.Authority = Issuer;
        options.RequireHttpsMetadata = true;
        options.BackchannelTimeout = TimeSpan.FromSeconds(10);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = Issuer,
            ValidateAudience = true, ValidAudience = "authenticated",
            IgnoreTrailingSlashWhenValidatingAudience = false,
            RequireSignedTokens = true, ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
            RequireExpirationTime = true, ValidateLifetime = true, ClockSkew = TimeSpan.Zero
        };
        options.Events.OnMessageReceived = context =>
        {
            if (Issuer is null || !context.Request.Path.StartsWithSegments("/api")) context.NoResult();
            return Task.CompletedTask;
        };
        options.Events.OnTokenValidated = context =>
        {
            var user = context.Principal!;
            if (context.SecurityToken.Issuer != Issuer ||
                !Guid.TryParseExact(user.FindFirst("sub")?.Value, "D", out var subject) || subject != OwnerId ||
                user.FindFirst("role")?.Value != "authenticated" ||
                user.FindFirst("is_anonymous")?.Value is { } anonymous &&
                    !string.Equals(anonymous, "false", StringComparison.OrdinalIgnoreCase))
                context.Fail("Owner access required.");
            return Task.CompletedTask;
        };
    }

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton(sp => Read(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()));
        services.AddHttpContextAccessor();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<OwnerAccess>((options, access) => access.Configure(options));
        services.AddScoped(sp =>
        {
            var access = sp.GetRequiredService<OwnerAccess>();
            var http = sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
            if (access.DemoId != Guid.Empty && http?.Request.Headers.ContainsKey("Authorization") != true)
                return new CurrentOwner(access.DemoId);
            return new CurrentOwner(http?.User.Identity?.IsAuthenticated == true ? access.OwnerId : Guid.Empty);
        });
    }

    internal static async Task RequireOwner(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.Headers.CacheControl = "no-store";
            if (context.RequestServices.GetRequiredService<CurrentOwner>().Id == Guid.Empty)
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
                await ApiError.ForStatus(401).ExecuteAsync(context);
                return;
            }
        }
        await next(context);
    }
}
