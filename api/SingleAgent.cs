namespace Aurora;

public record ChatInput(string? Message, int? TerminalId);
public record ChatResult(string Message, ReceiptResult? Receipts = null, AgendaResult? Agenda = null);

public sealed class SingleAgent(ReceiptTool receipts, AgendaTool agenda)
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
        return new("Pergunte “Quanto recebi hoje?” ou “Quanto ainda tenho a receber até o fim do mês?”");
    }
}
