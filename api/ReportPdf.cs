using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Aurora;

public static class ReportPdf
{
    private static readonly CultureInfo Brazilian = CultureInfo.GetCultureInfo("pt-BR");

    public static byte[] Create(ReportResult result)
    {
        using var document = new PdfDocument();
        document.Info.Title = "Banco Aurora | Relatório de maquininhas";
        var title = new XFont("AuroraSans", 22, XFontStyleEx.Bold);
        var regular = new XFont("AuroraSans", 10);
        var bold = new XFont("AuroraSans", 10, XFontStyleEx.Bold);
        var ink = new XSolidBrush(XColor.FromArgb(23, 36, 45));
        var green = new XSolidBrush(XColor.FromArgb(6, 62, 51));

        const int rowsPerPage = 28;
        var pageCount = Math.Max(1, (result.Rows.Count + rowsPerPage - 1) / rowsPerPage);
        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            using var canvas = XGraphics.FromPdfPage(page);
            canvas.DrawString("Banco Aurora", title, green, 40, 61);
            canvas.DrawString(result.Filter.Kind == ReportKind.Credits ? "Créditos efetivados" : "Repasses previstos",
                bold, ink, 40, 85);
            canvas.DrawString($"Período de {Date(result.Filter.Start)} a {Date(result.Filter.End)}", regular, ink, 40, 103);
            canvas.DrawString($"Maquininha: {result.Terminal ?? "Todas"}", regular, ink, 40, 121);
            canvas.DrawString($"Total líquido: {Money(result.Total)}", bold, green, 40, 146);
            canvas.DrawRectangle(green, 40, 159, 515, 22);
            var headings = new[] { "Venda", "Parcela", "Data", "Maquininha", "Líquido" };
            var offsets = new[] { 48, 252, 311, 390, 492 };
            for (var column = 0; column < headings.Length; column++)
                canvas.DrawString(headings[column], bold, XBrushes.White, offsets[column], 174);

            var y = 199;
            foreach (var row in result.Rows.Skip(pageIndex * rowsPerPage).Take(rowsPerPage))
            {
                canvas.DrawString(row.SaleId, regular, ink, offsets[0], y);
                canvas.DrawString(row.Installment.ToString(Brazilian), regular, ink, offsets[1], y);
                canvas.DrawString(Date(row.Date), regular, ink, offsets[2], y);
                canvas.DrawString(row.Terminal, regular, ink, offsets[3], y);
                canvas.DrawString(Money(row.Net), regular, ink, offsets[4], y);
                y += 20;
            }
            if (result.Rows.Count == 0)
                canvas.DrawString("Nenhum registro encontrado no período.", regular, ink, 48, y);

            canvas.DrawString($"Demonstração · Dados fictícios     Página {pageIndex + 1}/{pageCount}",
                regular, ink, 40, 799);
        }

        using var output = new MemoryStream();
        document.Save(output, closeStream: false);
        return output.ToArray();
    }

    private static string Money(decimal value) => value.ToString("C", Brazilian);
    private static string Date(DateOnly value) => value.ToString("dd/MM/yyyy", Brazilian);
}

public sealed class ReportFontResolver : IFontResolver
{
    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        familyName == "AuroraSans" && !italic ? new(bold ? "bold" : "regular") : null;

    public byte[] GetFont(string faceName)
    {
        var path = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), faceName == "bold" ? "arialbd.ttf" : "arial.ttf")
            : "/usr/share/fonts/truetype/liberation2/LiberationSans-" + (faceName == "bold" ? "Bold.ttf" : "Regular.ttf");
        return File.ReadAllBytes(path);
    }
}
