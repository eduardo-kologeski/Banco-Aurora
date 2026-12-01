using System.Net;
using System.Text;
using Aurora;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aurora.Tests;

public class GeminiTests
{
    [Theory]
    [InlineData("consultarRecebimentos", null)]
    [InlineData("consultarAgendaRecebiveis", null)]
    [InlineData("gerarRelatorio", ReportKind.Forecast)]
    public async Task Reads_scoped_function_call(string tool, ReportKind? kind)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            candidates = new[] { new { content = new { parts = new[] { new { functionCall = new
            {
                name = tool,
                args = new { start = "2026-12-01", end = "2026-12-01", terminalId = 11, kind = "forecast" }
            } } } } } }
        });
        using var http = new HttpClient(new Stub(HttpStatusCode.OK, json));
        var result = await Agent(http).Select(new("E só na maquininha do balcão?", null), Day,
            [new Terminal(11, 1, "Balcão")], default);
        Assert.Equal(new AgentSelection(tool, Day, Day, 11, kind), result);
    }

    [Fact]
    public async Task Quota_error_triggers_fallback()
    {
        using var http = new HttpClient(new Stub(HttpStatusCode.TooManyRequests, "{}"));
        Assert.Null(await Agent(http).Select(new("Quanto recebi hoje?", null), Day, [], default));
    }

    private static readonly DateOnly Day = new(2026, 12, 1);

    private static GeminiAgent Agent(HttpClient http) => new(http, new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Agent:Gemini:Enabled"] = "true",
            ["Agent:Gemini:ApiKey"] = "fake",
            ["Agent:Gemini:Model"] = "example"
        }).Build(), NullLogger<GeminiAgent>.Instance);

    private sealed class Stub(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("fake", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
            var payload = await request.Content!.ReadAsStringAsync(ct);
            Assert.Contains("functionDeclarations", payload);
            return new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
