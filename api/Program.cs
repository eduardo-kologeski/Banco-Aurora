using System.Security.Claims;
using Aurora;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

PdfSharp.Fonts.GlobalFontSettings.FontResolver = new ReportFontResolver();
var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Aurora")
    ?? "Host=localhost;Database=aurora;Username=aurora;Password=aurora";
builder.Services.AddDbContext<AuroraDb>(options => options.UseNpgsql(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BusinessClock>();
builder.Services.AddScoped<DemoData>();
builder.Services.AddScoped<MerchantSales>();
builder.Services.AddScoped<Receipts>();
builder.Services.AddScoped<Agenda>();
builder.Services.AddScoped<AgendaTool>();
builder.Services.AddScoped<ReceiptTool>();
builder.Services.AddScoped<SingleAgent>();
builder.Services.AddScoped<Reports>();
builder.Services.AddScoped<ReportTool>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddScoped<AgentCoordinator>();
builder.Services.AddScoped<ReceivablesSpecialist>();
builder.Services.AddScoped<ReportsSpecialist>();
builder.Services.AddHttpClient<GeminiAgent>(http => http.Timeout = TimeSpan.FromSeconds(7));
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(
    new System.Text.Json.Serialization.JsonStringEnumConverter<ReportKind>(System.Text.Json.JsonNamingPolicy.CamelCase, false)));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "aurora.demo";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);

var app = builder.Build();
if (app.Configuration.GetValue<bool>("Database:Migrate") || args.Contains("--migrate-only"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AuroraDb>().Database.MigrateAsync();
    if (args.Contains("--migrate-only")) return;
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Correlation-Id"] = context.TraceIdentifier;
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = context.TraceIdentifier });
    try
    {
        await next();
    }
    catch (InvalidFilter ex)
    {
        await Results.Problem(ex.Message, statusCode: 400).ExecuteAsync(context);
    }
    catch (Exception ex) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
    {
        logger.LogError("Falha {ErrorType} na operação {Endpoint}. Correlação {CorrelationId}",
            ex.GetType().Name, context.GetEndpoint()?.DisplayName, context.TraceIdentifier);
        await Results.Problem("O serviço está indisponível. Tente novamente.", statusCode: 503).ExecuteAsync(context);
    }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api");
api.MapGet("/health", async (AuroraDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok", commit = app.Configuration["RENDER_GIT_COMMIT"] }) : Results.StatusCode(503));

api.MapPost("/session", async (LoginInput input, HttpContext context, AuroraDb db, CancellationToken ct) =>
{
    var user = await db.Users.FindAsync([input.Account ?? ""], ct);
    if (user is null) return Results.Unauthorized();

    var identity = new ClaimsIdentity([
        new Claim(ClaimTypes.Name, user.Login),
        new Claim("merchant", user.MerchantId.ToString(System.Globalization.CultureInfo.InvariantCulture))
    ], CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(new ClaimsPrincipal(identity));
    return Results.NoContent();
});

var portal = api.MapGroup("").RequireAuthorization();
portal.MapDelete("/session", async (HttpContext context) =>
{
    await context.SignOutAsync();
    return Results.NoContent();
});
portal.MapGet("/session", async (ClaimsPrincipal user, AuroraDb db, CancellationToken ct) =>
{
    var id = MerchantId(user);
    var merchant = await db.Merchants.Where(m => m.Id == id).Select(m => m.Name).SingleAsync(ct);
    var terminals = await db.Terminals.Where(t => t.MerchantId == id).OrderBy(t => t.Id)
        .Select(t => new { t.Id, t.Name }).ToListAsync(ct);
    return Results.Ok(new { merchant, terminals });
});
portal.MapGet("/receipts/today", async (int? terminalId, ClaimsPrincipal user, BusinessClock clock,
    DemoData demo, Receipts receipts, CancellationToken ct) =>
{
    var today = clock.Today;
    await demo.EnsureDay(today, ct);
    return Results.Ok(await receipts.Query(MerchantId(user), new(today, today, terminalId), ct));
});
portal.MapGet("/agenda", async (int? terminalId, ClaimsPrincipal user, BusinessClock clock,
    DemoData demo, Agenda agenda, CancellationToken ct) =>
{
    var today = clock.Today;
    await demo.EnsureDay(today, ct);
    return Results.Ok(await agenda.Query(MerchantId(user), new(today, Agenda.MonthEnd(today), terminalId), today, ct));
});
portal.MapPost("/chat", async (ChatInput input, ClaimsPrincipal user, BusinessClock clock,
    DemoData demo, ChatService agent, IConfiguration config, CancellationToken ct) =>
{
    if (input.Message is null || input.Message.Trim().Length is 0 or > 500)
        return Results.Problem("Envie uma mensagem entre 1 e 500 caracteres.", statusCode: 400);
    var today = clock.Today;
    if (SimulatedPlanner.IsTodayQuestion(input.Message) || SimulatedPlanner.IsAgendaQuestion(input.Message)
        || ReportIntent.IsReportRequest(input.Message) || input.Draft is not null
        || config.GetValue<bool>("Agent:Gemini:Enabled"))
        await demo.EnsureDay(today, ct);
    return Results.Ok(await agent.Reply(MerchantId(user), input, today, ct));
});

portal.MapGet("/reports/{format}/{kind}", async (string format, string kind, DateOnly start, DateOnly end, int? terminalId,
    ClaimsPrincipal user, BusinessClock clock, DemoData demo, Reports reports, CancellationToken ct) =>
{
    if (format is not ("csv" or "pdf")) return Results.NotFound();
    var type = kind switch
    {
        "credits" => ReportKind.Credits,
        "forecast" => ReportKind.Forecast,
        _ => throw new InvalidFilter("Tipo de relatório inválido.")
    };
    var today = clock.Today;
    await demo.EnsureDay(today, ct);
    var report = await reports.Query(MerchantId(user), new(type, start, end, terminalId), today, ct);
    var filename = $"aurora-{kind}-{Reports.Iso(start)}.{format}";
    return format == "pdf"
        ? Results.File(ReportPdf.Create(report), "application/pdf", filename)
        : Results.File(Reports.Csv(report), "text/csv; charset=utf-8", filename);
});

app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");
await app.RunAsync();

static int MerchantId(ClaimsPrincipal user) =>
    int.Parse(user.FindFirstValue("merchant")!, System.Globalization.CultureInfo.InvariantCulture);

record LoginInput(string? Account);
