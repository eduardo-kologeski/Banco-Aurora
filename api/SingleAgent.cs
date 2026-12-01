namespace Aurora;

public record ChatInput(string? Message, int? TerminalId, ReportDraft? Draft = null);
public record ChatResult(string Message, ReceiptResult? Receipts = null, AgendaResult? Agenda = null,
    ReportLink? Report = null, ReportDraft? Draft = null);

public sealed class SingleAgent(ReceiptTool receipts, AgendaTool agenda, ReportTool reports)
{
    public static bool IsTodayQuestion(string message) =>
        message.Contains("hoje", StringComparison.OrdinalIgnoreCase)
        && message.Contains("recebi", StringComparison.OrdinalIgnoreCase);

    public static bool IsAgendaQuestion(string message) =>
        message.Contains("a receber", StringComparison.OrdinalIgnoreCase)
        && (message.Contains("fim do mês", StringComparison.OrdinalIgnoreCase)
            || message.Contains("final do mês", StringComparison.OrdinalIgnoreCase));

    public async Task<ChatResult> Reply(int merchantId, ChatInput input, DateOnly today, CancellationToken ct)
    {
        var message = input.Message ?? "";
        if (input.Draft is not null || ReportIntent.IsReportRequest(message))
        {
            var decision = ReportIntent.Parse(message, input.Draft, today);
            if (decision.Question is not null) return new(decision.Question, Draft: decision.Draft);

            var draft = decision.Draft!;
            var filter = new ReportInput(draft.Kind!.Value, draft.Start!.Value, draft.End!.Value, input.TerminalId);
            var report = await reports.GerarRelatorio(merchantId, filter, today, ct);
            return new(report.Count == 0 ? "Nenhum registro no período. Os arquivos estão disponíveis." : "Arquivos disponíveis.",
                Report: report);
        }
        if (IsAgendaQuestion(message))
        {
            var result = await agenda.ConsultarAgendaRecebiveis(
                merchantId, new(today, Agenda.MonthEnd(today), input.TerminalId), today, ct);
            return new(result.Rows.Count == 0 ? "Nenhum repasse previsto no período." : "Repasses líquidos previstos.",
                Agenda: result);
        }
        if (IsTodayQuestion(message))
        {
            var result = await receipts.ConsultarRecebimentos(merchantId, new(today, today, input.TerminalId), ct);
            return new(result.Rows.Count == 0 ? "Nenhum crédito encontrado no período." : "Créditos efetivados no período.", result);
        }
        return new("Pergunte “Quanto recebi hoje?” ou “Quanto ainda tenho a receber até o fim do mês?”. Você também pode pedir um CSV ou PDF.");
    }
}
