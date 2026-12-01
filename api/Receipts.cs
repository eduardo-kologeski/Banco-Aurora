using Microsoft.EntityFrameworkCore;

namespace Aurora;

public record ReceiptInput(DateOnly Start, DateOnly End, int? TerminalId);
public record ReceiptRow(string SaleId, int Installment, DateOnly Date, string Terminal, decimal Net);
public record ReceiptResult(DateOnly Start, DateOnly End, int? TerminalId, string? Terminal,
    decimal Total, decimal Sold, IReadOnlyList<ReceiptRow> Rows);

public sealed class InvalidFilter(string message) : Exception(message);

public record SalesScope(string? Terminal, IQueryable<Sale> Sales);

public sealed class MerchantSales(AuroraDb db)
{
    public async Task<SalesScope> Resolve(int merchantId, ReceiptInput input, CancellationToken ct)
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

        var sales = db.Sales.Where(s => terminals.Any(t => t.Id == s.TerminalId));
        return new(terminal?.Name, sales);
    }
}

public sealed class Receipts(AuroraDb db, MerchantSales sales)
{
    public async Task<ReceiptResult> Query(int merchantId, ReceiptInput input, CancellationToken ct)
    {
        var scope = await sales.Resolve(merchantId, input, ct);
        var sold = await scope.Sales.Where(x => x.Date >= input.Start && x.Date <= input.End)
            .SumAsync(x => x.Gross, ct);

        var rows = await (from r in db.Receivables
                          join s in scope.Sales on r.SaleId equals s.Id
                          join t in db.Terminals on s.TerminalId equals t.Id
                          where r.Credited >= input.Start && r.Credited <= input.End
                          orderby r.Credited, r.SaleId, r.Installment
                          select new ReceiptRow(r.SaleId, r.Installment, r.Credited!.Value, t.Name, r.Net))
            .ToListAsync(ct);

        return new(input.Start, input.End, input.TerminalId, scope.Terminal, rows.Sum(r => r.Net), sold, rows);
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
