using Microsoft.EntityFrameworkCore;

namespace Aurora;

public record AgendaResult(DateOnly Start, DateOnly End, int? TerminalId, string? Terminal,
    decimal Total, IReadOnlyList<ReceiptRow> Rows, decimal OverdueTotal, IReadOnlyList<ReceiptRow> Overdue);

public sealed class Agenda(AuroraDb db, MerchantSales sales)
{
    public static DateOnly MonthEnd(DateOnly day) =>
        new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month));

    public async Task<AgendaResult> Query(int merchantId, ReceiptInput input, DateOnly today, CancellationToken ct)
    {
        var scope = await sales.Resolve(merchantId, input, ct);
        var rows = await (from r in db.Receivables
                          join s in scope.Sales on r.SaleId equals s.Id
                          join t in db.Terminals on s.TerminalId equals t.Id
                          where !r.Cancelled && r.Credited == null &&
                              (r.Scheduled < today || (r.Scheduled >= input.Start && r.Scheduled <= input.End))
                          orderby r.Scheduled, r.SaleId, r.Installment
                          select new ReceiptRow(r.SaleId, r.Installment, r.Scheduled, t.Name, r.Net))
            .ToListAsync(ct);
        var upcoming = rows.Where(r => r.Date >= today).ToArray();
        var overdue = rows.Where(r => r.Date < today).ToArray();
        return new(input.Start, input.End, input.TerminalId, scope.Terminal,
            upcoming.Sum(r => r.Net), upcoming, overdue.Sum(r => r.Net), overdue);
    }
}

public sealed class AgendaTool(Agenda agenda, ILogger<AgendaTool> log)
{
    public Task<AgendaResult> ConsultarAgendaRecebiveis(int merchantId, ReceiptInput input, DateOnly today, CancellationToken ct)
    {
        log.LogInformation("Ferramenta {Tool}", "consultarAgendaRecebiveis");
        return agenda.Query(merchantId, input, today, ct);
    }
}
