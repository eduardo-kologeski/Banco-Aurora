using Microsoft.EntityFrameworkCore;

namespace Aurora;

public record ReceiptInput(DateOnly Start, DateOnly End, int? TerminalId);
public record ReceiptRow(string SaleId, int Installment, DateOnly Date, string Terminal, decimal Net);
public record ReceiptResult(DateOnly Start, DateOnly End, int? TerminalId, string? Terminal,
    decimal Total, decimal Sold, IReadOnlyList<ReceiptRow> Rows);

public sealed class InvalidFilter(string message) : Exception(message);

public sealed class Receipts(AuroraDb db)
{
    public async Task<ReceiptResult> Query(int merchantId, ReceiptInput input, CancellationToken ct)
    {
        if (input.Start > input.End)
            throw new InvalidFilter("O início deve ser anterior ou igual ao fim do período.");

        var terminals = db.Terminals.Where(t => t.MerchantId == merchantId);
        Terminal? terminal = null;
        if (input.TerminalId is int id)
        {
            terminal = await terminals.SingleOrDefaultAsync(t => t.Id == id, ct)
                ?? throw new InvalidFilter("Maquininha inválida para este estabelecimento.");
            terminals = terminals.Where(t => t.Id == id);
        }

        var sales = from sale in db.Sales
                    join t in terminals on sale.TerminalId equals t.Id
                    select new { sale, t.Name };

        var sold = await sales.Where(x => x.sale.Date >= input.Start && x.sale.Date <= input.End)
            .SumAsync(x => x.sale.Gross, ct);

        var rows = await (from r in db.Receivables
                          join s in sales on r.SaleId equals s.sale.Id
                          where r.Credited >= input.Start && r.Credited <= input.End
                          orderby r.Credited, r.SaleId, r.Installment
                          select new ReceiptRow(r.SaleId, r.Installment, r.Credited!.Value, s.Name, r.Net))
            .ToListAsync(ct);

        return new(input.Start, input.End, input.TerminalId, terminal?.Name, rows.Sum(r => r.Net), sold, rows);
    }
}

public sealed class ReceiptTool(Receipts receipts, ILogger<ReceiptTool> log)
{
    public Task<ReceiptResult> ConsultarRecebimentos(int merchantId, ReceiptInput input, CancellationToken ct)
    {
        log.LogInformation("Ferramenta {Tool}", "consultarRecebimentos");
        return receipts.Query(merchantId, input, ct);
    }
}

public record ChatInput(string? Message, int? TerminalId);
public record ChatResult(string Message, ReceiptResult? Receipts = null);

public sealed class SingleAgent(ReceiptTool tool)
{
    public static bool IsTodayQuestion(string message) =>
        message.Contains("hoje", StringComparison.OrdinalIgnoreCase)
        && message.Contains("recebi", StringComparison.OrdinalIgnoreCase);

    public async Task<ChatResult> Reply(int merchantId, ChatInput input, DateOnly today, CancellationToken ct)
    {
        if (!IsTodayQuestion(input.Message ?? ""))
            return new("Para consultar os créditos de hoje, pergunte “Quanto recebi hoje?”.");

        var result = await tool.ConsultarRecebimentos(merchantId, new(today, today, input.TerminalId), ct);
        return new(result.Rows.Count == 0 ? "Nenhum crédito encontrado no período." : "Créditos efetivados no período.", result);
    }
}
