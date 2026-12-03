using System.Text;
using System.Globalization;

namespace AVASyntheticPatients.Core;

/// <summary>A table to export: column headings and rows of text.</summary>
public sealed record ExportTable(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Writing tables to .csv or .xlsx.</summary>
public static class Export
{
    public static readonly string[] TableExtensions = [".csv", ".xlsx"];

    public static void Write(string path, ExportTable table)
    {
        if (Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var book = new ClosedXML.Excel.XLWorkbook();
            var name = new string(table.Title.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
            var sheet = book.Worksheets.Add(name.Length == 0 ? "Export" : name.Length > 31 ? name[..31] : name);
            for (var c = 0; c < table.Columns.Count; c++)
            {
                sheet.Cell(1, c + 1).Value = table.Columns[c];
                sheet.Cell(1, c + 1).Style.Font.Bold = true;
            }
            for (var r = 0; r < table.Rows.Count; r++)
                for (var c = 0; c < table.Rows[r].Count; c++)
                    sheet.Cell(r + 2, c + 1).Value = table.Rows[r][c];
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents(1, Math.Min(table.Rows.Count + 1, 200));
            book.SaveAs(path);
            return;
        }
        File.WriteAllText(path, Csv(table), new UTF8Encoding(true));
    }

    /// <summary>A table as CSV text: a heading row, then a row per row, quoted where it must be.</summary>
    public static string Csv(ExportTable table)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", table.Columns.Select(Csv))).Append("\r\n");
        foreach (var row in table.Rows) sb.Append(string.Join(",", row.Select(Csv))).Append("\r\n");
        return sb.ToString();
    }

    private static string Csv(string v) =>
        v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
}
