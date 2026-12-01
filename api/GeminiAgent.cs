using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Aurora;

public record AgentSelection(string Tool, DateOnly Start, DateOnly End, int? TerminalId, ReportKind? Kind = null);

public sealed class GeminiAgent(HttpClient http, IConfiguration config, ILogger<GeminiAgent> log)
{
    public async Task<AgentSelection?> Select(ChatInput input, DateOnly today, IReadOnlyList<Terminal> terminals,
        CancellationToken ct)
    {
        var key = config["Agent:Gemini:ApiKey"];
        var model = config["Agent:Gemini:Model"];
        if (!config.GetValue<bool>("Agent:Gemini:Enabled") || string.IsNullOrWhiteSpace(key)
            || string.IsNullOrWhiteSpace(model) || input.Draft is not null) return null;

        var names = new[] { "consultarRecebimentos", "consultarAgendaRecebiveis", "gerarRelatorio" };
        var instructions = $"""
            Interprete a pergunta de um lojista fictício em português. Hoje em São Paulo é {Reports.Iso(today)}.
            Use no máximo uma função. Datas são inclusivas (AAAA-MM-DD).
            Ao receber uma continuação, preserve a função e as datas anteriores, salvo mudança solicitada.
            Preserve a maquininha informada no filtro, salvo pedido explícito por outra maquininha ou por todas.
            Resolva maquininhas somente pelos nomes fornecidos e use o ID 0 para todas.
            Se tipo ou período forem ambíguos, responda sem chamar função.
            """;
        var properties = new
        {
            start = new { type = "STRING", description = "Início em AAAA-MM-DD" },
            end = new { type = "STRING", description = "Fim em AAAA-MM-DD" },
            terminalId = new { type = "INTEGER", description = "ID da maquininha ou 0 para todas" },
            kind = new { type = "STRING", @enum = new[] { "credits", "forecast" } }
        };
        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = instructions } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = JsonSerializer.Serialize(new
                { input.Message, input.TerminalId, input.Previous, terminals = terminals.Select(t => new { t.Id, t.Name }) }) } } } },
            tools = new[] { new { functionDeclarations = new[] {
                new { name = names[0], description = "Consultar créditos efetivados",
                    parameters = new { type = "OBJECT", properties = (object)new { properties.start, properties.end, properties.terminalId },
                        required = new[] { "start", "end", "terminalId" } } },
                new { name = names[1], description = "Consultar agenda de repasses pendentes",
                    parameters = new { type = "OBJECT", properties = (object)new { properties.start, properties.end, properties.terminalId },
                        required = new[] { "start", "end", "terminalId" } } },
                new { name = names[2], description = "Gerar relatório em CSV ou PDF dos créditos ou repasses previstos",
                    parameters = new { type = "OBJECT", properties = (object)properties,
                        required = new[] { "start", "end", "terminalId", "kind" } } }
            } } }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
        { Content = JsonContent.Create(payload) };
        request.Headers.Add("x-goog-api-key", key);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Gemini indisponível. Status {StatusCode}", (int)response.StatusCode);
                return null;
            }
            using var reply = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var parts = reply.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
            AgentSelection? selection = null;
            foreach (var part in parts.EnumerateArray())
            {
                if (!part.TryGetProperty("functionCall", out var call)) continue;
                if (selection is not null) return null;
                var name = call.GetProperty("name").GetString();
                if (name is null || !names.Contains(name)) return null;
                var args = call.GetProperty("args");
                var start = ParseDate(args.GetProperty("start"));
                var end = ParseDate(args.GetProperty("end"));
                if ((end.DayNumber - start.DayNumber) is < 0 or > 366) return null;
                var id = args.GetProperty("terminalId").GetInt32();
                if (id != 0 && terminals.All(t => t.Id != id)) return null;
                ReportKind? kind = null;
                if (name == names[2])
                {
                    kind = args.GetProperty("kind").GetString() switch
                    {
                        "credits" => ReportKind.Credits,
                        "forecast" => ReportKind.Forecast,
                        _ => throw new FormatException()
                    };
                }
                selection = new(name, start, end, id == 0 ? null : id, kind);
            }
            return selection;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException
                or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            log.LogWarning("Gemini indisponível. Falha {ErrorType}", ex.GetType().Name);
            return null;
        }
    }

    private static DateOnly ParseDate(JsonElement element) =>
        DateOnly.ParseExact(element.GetString() ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public sealed class ChatService(SingleAgent single, AgentCoordinator coordinator, GeminiAgent gemini, AuroraDb db, IConfiguration config)
{
    public async Task<ChatResult> Reply(int merchantId, ChatInput input, DateOnly today, CancellationToken ct)
    {
        AgentSelection? selection = null;
        if (config.GetValue<bool>("Agent:Gemini:Enabled"))
        {
            var terminals = await db.Terminals.Where(t => t.MerchantId == merchantId).ToListAsync(ct);
            if (input.TerminalId is int id && terminals.All(t => t.Id != id))
                throw new InvalidFilter("Maquininha inválida para este estabelecimento.");
            selection = await gemini.Select(input, today, terminals, ct);
        }

        if (selection is null)
        {
            var plan = SimulatedPlanner.Plan(input, today);
            if (plan.Answer is not null) return plan.Answer;
            selection = plan.Selection!;
        }

        return string.Equals(config["Agent:Mode"], "multi", StringComparison.OrdinalIgnoreCase)
            ? await coordinator.Execute(merchantId, selection, today, ct)
            : await single.Execute(merchantId, selection, today, ct);
    }
}
