using EasyLearn.Api;
using EasyLearn.Api.Conversations;
using EasyLearn.Api.Courses;
using EasyLearn.Api.Data;
using EasyLearn.Api.Imports;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi(options => options.AddSchemaTransformer((schema, context, _) =>
{
    // Nullable integers inherit the web serializer's string alternative even with strict property handling.
    if (context.JsonTypeInfo.Type == typeof(MistakeEndpoints.EditMistake) &&
        schema.Properties?["occurrences"] is OpenApiSchema count)
    {
        count.Type = JsonSchemaType.Integer | JsonSchemaType.Null;
        count.Pattern = null;
    }
    return Task.CompletedTask;
}));
builder.Services.AddSingleton<Readiness>();
builder.Services.AddSingleton<IAiGateway, DemoGateway>();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
OwnerAccess.Register(builder.Services);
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

app.UseAuthentication();
app.Use(OwnerAccess.RequireOwner);

app.MapGet("/health/live", () => TypedResults.Ok(new HealthStatus("live")));
app.MapGet("/health/ready", (Readiness readiness, CancellationToken ct) => readiness.CheckAsync(ct))
    .Produces<HealthStatus>().ProducesProblem(503);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
    if (db.OwnerId != Guid.Empty)
        await DevelopmentData.InitializeAsync(db, app.Lifetime.ApplicationStopping);
}

var api = app.MapGroup("/api").ProducesProblem(401);
api.MapCourses();
api.MapVocabulary();
api.MapMistakes();
api.MapCards();
api.MapActivity();
api.MapMessages();
api.MapImports();

app.Run();

public partial class Program { }
internal sealed record HealthStatus(string Status);
