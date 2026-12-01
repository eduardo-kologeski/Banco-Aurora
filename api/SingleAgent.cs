namespace Aurora;

public record ChatInput(string? Message, int? TerminalId, ReportDraft? Draft = null, AgentSelection? Previous = null);
public record ChatResult(string Message, ReceiptResult? Receipts = null, AgendaResult? Agenda = null,
    ReportLink? Report = null, ReportDraft? Draft = null, AgentSelection? Selection = null)
{
    public static ChatResult From(ReceiptResult result, AgentSelection selection) =>
        new(result.Rows.Count == 0 ? "Nenhum crédito encontrado no período." : "Créditos efetivados no período.",
            Receipts: result, Selection: selection);

    public static ChatResult From(AgendaResult result, AgentSelection selection) =>
        new(result.Rows.Count == 0 ? "Nenhum repasse previsto no período." : "Repasses líquidos previstos.",
            Agenda: result, Selection: selection);

    public static ChatResult From(ReportLink result, AgentSelection selection) =>
        new(result.Count == 0 ? "Nenhum registro no período. Os arquivos estão disponíveis." : "Arquivos disponíveis.",
            Report: result, Selection: selection);
}

public record ChatPlan(AgentSelection? Selection, ChatResult? Answer = null);

public static class SimulatedPlanner
{
    public static bool IsTodayQuestion(string message) =>
        message.Contains("hoje", StringComparison.OrdinalIgnoreCase)
        && message.Contains("recebi", StringComparison.OrdinalIgnoreCase);

    public static bool IsAgendaQuestion(string message) =>
        message.Contains("a receber", StringComparison.OrdinalIgnoreCase)
        && (message.Contains("fim do mês", StringComparison.OrdinalIgnoreCase)
            || message.Contains("final do mês", StringComparison.OrdinalIgnoreCase));

    public static ChatPlan Plan(ChatInput input, DateOnly today)
    {
        var message = input.Message ?? "";
        if (input.Draft is not null || ReportIntent.IsReportRequest(message))
        {
            var decision = ReportIntent.Parse(message, input.Draft, today);
            if (decision.Question is not null) return new(null, new(decision.Question, Draft: decision.Draft));

            var draft = decision.Draft!;
            return new(new("gerarRelatorio", draft.Start!.Value, draft.End!.Value, input.TerminalId, draft.Kind));
        }
        if (IsAgendaQuestion(message))
            return new(new("consultarAgendaRecebiveis", today, Agenda.MonthEnd(today), input.TerminalId));
        if (IsTodayQuestion(message))
            return new(new("consultarRecebimentos", today, today, input.TerminalId));

        return new(null, new("Pergunte “Quanto recebi hoje?” ou “Quanto ainda tenho a receber até o fim do mês?”. Você também pode pedir um CSV ou PDF."));
    }
}

public sealed class SingleAgent(ReceiptTool receipts, AgendaTool agenda, ReportTool reports)
{
    public async Task<ChatResult> Execute(int merchantId, AgentSelection selection, DateOnly today, CancellationToken ct)
    {
        var filter = new ReceiptInput(selection.Start, selection.End, selection.TerminalId);
        return selection.Tool switch
        {
            "gerarRelatorio" when selection.Kind is ReportKind kind => ChatResult.From(
                await reports.GerarRelatorio(merchantId, new(kind, filter.Start, filter.End, filter.TerminalId), today, ct), selection),
            "consultarAgendaRecebiveis" => ChatResult.From(
                await agenda.ConsultarAgendaRecebiveis(merchantId, filter, today, ct), selection),
            "consultarRecebimentos" => ChatResult.From(
                await receipts.ConsultarRecebimentos(merchantId, filter, ct), selection),
            _ => throw new InvalidFilter("Ferramenta inválida.")
        };
    }
}
