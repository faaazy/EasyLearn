using EasyLearn.Api;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Courses;
using EasyLearn.Api.Data;
using EasyLearn.Api.Imports;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<IAiGateway, DemoGateway>();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddScoped(provider =>
{
    var config = provider.GetRequiredService<IConfiguration>();
    var development = provider.GetRequiredService<IHostEnvironment>().IsDevelopment();
    return new CurrentOwner(development && Guid.TryParse(config["DevelopmentOwnerId"], out var id)
        ? id : Guid.Empty);
});
builder.Services.AddDbContext<LearningDb>((provider, options) =>
{
    var config = provider.GetRequiredService<IConfiguration>();
    options.UseNpgsql(config.GetConnectionString("Default"),
        postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", LearningDb.Schema));
});

var app = builder.Build();
app.UseRequestLocalization("ru", "en");
app.UseExceptionHandler(error => error.Run(context =>
    ApiError.Create(500, "Ошибка сервера. Повторите запрос.", "Server error. Try again.")
        .ExecuteAsync(context)));
app.UseStatusCodePages(context =>
    ApiError.ForStatus(context.HttpContext.Response.StatusCode).ExecuteAsync(context.HttpContext));

app.MapGet("/health/live", () => TypedResults.Ok(new HealthStatus("live")));
app.MapGet("/health/ready", async (LearningDb db, CancellationToken ct) =>
{
    if (!await db.Database.CanConnectAsync(ct) ||
        (await db.Database.GetPendingMigrationsAsync(ct)).Any())
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    return Results.Ok(new HealthStatus("ready"));
}).Produces<HealthStatus>().ProducesProblem(503);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
    if (db.OwnerId != Guid.Empty)
        await DevelopmentData.InitializeAsync(db, app.Lifetime.ApplicationStopping);
}

var api = app.MapGroup("/api").ProducesProblem(401);
api.AddEndpointFilter((context, next) =>
{
    context.HttpContext.Response.Headers.CacheControl = "no-store";
    var owner = context.HttpContext.RequestServices.GetRequiredService<CurrentOwner>();
    return owner.Id == Guid.Empty
        ? ValueTask.FromResult<object?>(Results.Unauthorized())
        : next(context);
});

api.MapCourses();
api.MapMessages();
api.MapImports();

app.Run();

public partial class Program { }
internal sealed record HealthStatus(string Status);
