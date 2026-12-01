namespace Aurora;

public record ChatInput(string? Message, int? TerminalId, ReportDraft? Draft = null, AgentSelection? Previous = null);
public record ChatResult(string Message, ReceiptResult? Receipts = null, AgendaResult? Agenda = null,
    ReportLink? Report = null, ReportDraft? Draft = null, AgentSelection? Selection = null);

public sealed class SingleAgent(ReceiptTool receipts, AgendaTool agenda, ReportTool reports)
{
    public static bool IsTodayQuestion(string message) =>
        message.Contains("hoje", StringComparison.OrdinalIgnoreCase)
        && message.Contains("recebi", StringComparison.OrdinalIgnoreCase);

    public static bool IsAgendaQuestion(string message) =>
        message.Contains("a receber", StringComparison.OrdinalIgnoreCase)
        && (message.Contains("fim do mês", StringComparison.OrdinalIgnoreCase)
            || message.Contains("final do mês", StringComparison.OrdinalIgnoreCase));

    public Task<ChatResult> Reply(int merchantId, ChatInput input, DateOnly today, CancellationToken ct)
    {
        var message = input.Message ?? "";
        if (input.Draft is not null || ReportIntent.IsReportRequest(message))
        {
            var decision = ReportIntent.Parse(message, input.Draft, today);
            if (decision.Question is not null) return Task.FromResult(new ChatResult(decision.Question, Draft: decision.Draft));

            var draft = decision.Draft!;
            return Execute(merchantId, new("gerarRelatorio", draft.Start!.Value, draft.End!.Value, input.TerminalId, draft.Kind),
                today, ct);
        }
        if (IsAgendaQuestion(message))
            return Execute(merchantId, new("consultarAgendaRecebiveis", today, Agenda.MonthEnd(today), input.TerminalId),
                today, ct);
        if (IsTodayQuestion(message))
            return Execute(merchantId, new("consultarRecebimentos", today, today, input.TerminalId), today, ct);

        return Task.FromResult(new ChatResult("Pergunte “Quanto recebi hoje?” ou “Quanto ainda tenho a receber até o fim do mês?”. Você também pode pedir um CSV ou PDF."));
    }

    public async Task<ChatResult> Execute(int merchantId, AgentSelection selection, DateOnly today, CancellationToken ct)
    {
        var filter = new ReceiptInput(selection.Start, selection.End, selection.TerminalId);
        switch (selection.Tool)
        {
            case "gerarRelatorio" when selection.Kind is ReportKind kind:
                var report = await reports.GerarRelatorio(merchantId,
                    new(kind, filter.Start, filter.End, filter.TerminalId), today, ct);
                return new(report.Count == 0 ? "Nenhum registro no período. Os arquivos estão disponíveis." : "Arquivos disponíveis.",
                    Report: report, Selection: selection);
            case "consultarAgendaRecebiveis":
                var forecast = await agenda.ConsultarAgendaRecebiveis(merchantId, filter, today, ct);
                return new(forecast.Rows.Count == 0 ? "Nenhum repasse previsto no período." : "Repasses líquidos previstos.",
                    Agenda: forecast, Selection: selection);
            case "consultarRecebimentos":
                var credits = await receipts.ConsultarRecebimentos(merchantId, filter, ct);
                return new(credits.Rows.Count == 0 ? "Nenhum crédito encontrado no período." : "Créditos efetivados no período.",
                    Receipts: credits, Selection: selection);
            default:
                throw new InvalidFilter("Ferramenta inválida.");
        }
    }
}
