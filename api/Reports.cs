using System.Globalization;
using System.Text;

namespace Aurora;

public enum ReportKind { Credits, Forecast }
public record ReportInput(ReportKind Kind, DateOnly Start, DateOnly End, int? TerminalId);
public record ReportResult(ReportInput Filter, string? Terminal, decimal Total, IReadOnlyList<ReceiptRow> Rows);
public record ReportLink(ReportKind Kind, DateOnly Start, DateOnly End, int? TerminalId, string? Terminal,
    decimal Total, int Count, string Url, string PdfUrl);
public record ReportDraft(ReportKind? Kind = null, DateOnly? Start = null, DateOnly? End = null);
public record ReportDecision(ReportDraft? Draft, string? Question);

public sealed class Reports(Receipts receipts, Agenda agenda)
{
    public async Task<ReportResult> Query(int merchantId, ReportInput input, DateOnly today, CancellationToken ct)
    {
        if (input.End.DayNumber - input.Start.DayNumber > 366)
            throw new InvalidFilter("Escolha um período de até 367 dias.");
        var filter = new ReceiptInput(input.Start, input.End, input.TerminalId);
        if (input.Kind == ReportKind.Forecast)
        {
            var result = await agenda.Query(merchantId, filter, today, ct);
            return new(input, result.Terminal, result.Total, result.Rows);
        }
        var credits = await receipts.Query(merchantId, filter, ct);
        return new(input, credits.Terminal, credits.Total, credits.Rows);
    }

    public static byte[] Csv(ReportResult result)
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var csv = new StringBuilder("\uFEFF");
        void Row(params string[] values) => csv.AppendJoin(';', values.Select(Quote)).Append("\r\n");
        string Money(decimal value) => value.ToString("0.00", culture);
        var input = result.Filter;
        Row("Tipo", input.Kind == ReportKind.Credits ? "Créditos efetivados" : "Repasses previstos");
        Row("Início", Iso(input.Start));
        Row("Fim", Iso(input.End));
        Row("Maquininha", result.Terminal ?? "Todas");
        Row("Moeda", "BRL");
        Row("Venda", "Parcela", "Data", "Maquininha", "Líquido");
        foreach (var row in result.Rows)
            Row(row.SaleId, row.Installment.ToString(CultureInfo.InvariantCulture), Iso(row.Date), row.Terminal, Money(row.Net));
        Row("Total", "", "", "", Money(result.Total));
        return Encoding.UTF8.GetBytes(csv.ToString());
    }

    public static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Quote(string cell)
    {
        if (cell.Length > 0 && ("=+-@\t\r\n".Contains(cell[0]) || cell.TrimStart().StartsWith('=')))
            cell = "'" + cell;
        return "\"" + cell.Replace("\"", "\"\"") + "\"";
    }
}

public sealed class ReportTool(Reports reports, ILogger<ReportTool> log)
{
    public async Task<ReportLink> GerarRelatorio(int merchantId, ReportInput input, DateOnly today, CancellationToken ct)
    {
        log.LogInformation("Ferramenta {Tool}", "gerarRelatorio");
        var result = await reports.Query(merchantId, input, today, ct);
        var kind = input.Kind == ReportKind.Credits ? "credits" : "forecast";
        var url = $"/api/reports/csv/{kind}?start={Reports.Iso(input.Start)}&end={Reports.Iso(input.End)}";
        if (input.TerminalId is int id) url += $"&terminalId={id}";
        return new(input.Kind, input.Start, input.End, input.TerminalId, result.Terminal, result.Total, result.Rows.Count, url, url.Replace("/csv/", "/pdf/", StringComparison.Ordinal));
    }
}

public static partial class ReportIntent
{
    public static bool IsReportRequest(string message) =>
        Has(message, "csv") || Has(message, "pdf") || Has(message, "exporte") || Has(message, "exportar") || Has(message, "relatório");

    public static ReportDecision Parse(string message, ReportDraft? previous, DateOnly today)
    {
        var credits = Has(message, "recebi") || Has(message, "créditos") || Has(message, "efetivos");
        var forecast = Has(message, "a receber") || Has(message, "previstos") || Has(message, "previsão");
        ReportKind? kind = (credits, forecast) switch
        {
            (true, false) => ReportKind.Credits,
            (false, true) => ReportKind.Forecast,
            (true, true) => null,
            _ => previous?.Kind
        };

        var dates = IsoDate().Matches(message);
        (DateOnly? start, DateOnly? end) = (previous?.Start, previous?.End);
        if (dates.Count > 0)
        {
            start = DateOnly.TryParseExact(dates[0].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var a)
                ? a : null;
            end = dates.Count switch
            {
                1 => start,
                2 when DateOnly.TryParseExact(dates[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var b) => b,
                _ => null
            };
        }
        else if (Has(message, "fim do mês") || Has(message, "final do mês"))
            (start, end) = (today, Agenda.MonthEnd(today));
        else if (Has(message, "hoje"))
            (start, end) = (today, today);

        if (start > end) (start, end) = (null, null);
        var draft = new ReportDraft(kind, start, end);
        return new(draft, (kind, start, end) switch
        {
            (null, null, _) or (null, _, null) => "Você quer créditos efetivados ou repasses previstos? De qual período?",
            (null, _, _) => "Você quer créditos efetivados ou repasses previstos?",
            (_, null, _) or (_, _, null) => "Qual período? Informe hoje, até o fim do mês ou datas no formato AAAA-MM-DD.",
            _ => null
        });
    }

    private static bool Has(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);

    [System.Text.RegularExpressions.GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}\b")]
    private static partial System.Text.RegularExpressions.Regex IsoDate();
}
