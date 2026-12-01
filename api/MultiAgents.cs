namespace Aurora;

public sealed class ReceivablesSpecialist(ReceiptTool receipts, AgendaTool agenda)
{
    public async Task<ChatResult> Execute(int merchantId, AgentSelection selection, DateOnly today, CancellationToken ct)
    {
        var filter = new ReceiptInput(selection.Start, selection.End, selection.TerminalId);
        return selection.Tool switch
        {
            "consultarAgendaRecebiveis" => ChatResult.From(
                await agenda.ConsultarAgendaRecebiveis(merchantId, filter, today, ct), selection),
            "consultarRecebimentos" => ChatResult.From(
                await receipts.ConsultarRecebimentos(merchantId, filter, ct), selection),
            _ => throw new InvalidFilter("Ferramenta inválida para o especialista de recebíveis.")
        };
    }
}

public sealed class ReportsSpecialist(ReportTool reports)
{
    public async Task<ChatResult> Execute(int merchantId, AgentSelection selection, DateOnly today, CancellationToken ct)
    {
        if (selection.Tool != "gerarRelatorio" || selection.Kind is not ReportKind kind)
            throw new InvalidFilter("Ferramenta inválida para o especialista de relatórios.");

        var input = new ReportInput(kind, selection.Start, selection.End, selection.TerminalId);
        return ChatResult.From(await reports.GerarRelatorio(merchantId, input, today, ct), selection);
    }
}

public sealed class AgentCoordinator(ReceivablesSpecialist receivables, ReportsSpecialist reports, ILogger<AgentCoordinator> log)
{
    public Task<ChatResult> Execute(int merchantId, AgentSelection selection, DateOnly today, CancellationToken ct)
    {
        var isReport = selection.Tool == "gerarRelatorio";
        log.LogInformation("Delegação {Specialist} para {Tool}", isReport ? "relatórios" : "recebíveis", selection.Tool);
        return isReport
            ? reports.Execute(merchantId, selection, today, ct)
            : receivables.Execute(merchantId, selection, today, ct);
    }
}
