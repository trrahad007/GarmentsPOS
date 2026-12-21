using ClosedXML.Excel;
using GarmentsPOS.Application.Common.Exports;

namespace GarmentsPOS.Infrastructure.Exports;

/// <summary>
/// Writes <see cref="Spreadsheet"/>s with ClosedXML: a bold title and notes, a bold header row with a filter, frozen
/// panes, typed cells (numbers stay numbers) and fitted column widths. Text cells that start like a formula get Excel's
/// hidden quote prefix, so a product or customer name can never run as a formula when the file is opened.
/// </summary>
public sealed class ClosedXmlSpreadsheetWriter : ISpreadsheetWriter
{
    private const string MoneyFormat = "#,##0.00;-#,##0.00";
    private const int MaxSheetNameLength = 31;

    public byte[] Write(Spreadsheet spreadsheet)
    {
        ArgumentNullException.ThrowIfNull(spreadsheet);
        using var workbook = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in spreadsheet.Sheets)
        {
            var worksheet = workbook.Worksheets.Add(SheetName(sheet.Name, used));
            var row = 1;
            worksheet.Cell(row, 1).Value = spreadsheet.Title;
            worksheet.Cell(row, 1).Style.Font.Bold = true;
            worksheet.Cell(row, 1).Style.Font.FontSize = 14;
            row++;
            foreach (var note in sheet.Notes ?? [])
            {
                SetText(worksheet.Cell(row++, 1), note);
            }

            row++;
            var headerRow = row;
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                var cell = worksheet.Cell(row, c + 1);
                cell.Value = sheet.Columns[c].Header;
                cell.Style.Font.Bold = true;
                if (sheet.Columns[c].Kind != SpreadsheetColumnKind.Text)
                {
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
            }

            foreach (var values in sheet.Rows)
            {
                row++;
                for (var c = 0; c < sheet.Columns.Count && c < values.Count; c++)
                {
                    Set(worksheet.Cell(row, c + 1), sheet.Columns[c].Kind, values[c]);
                }
            }

            if (sheet.Columns.Count > 0)
            {
                worksheet.Range(headerRow, 1, Math.Max(row, headerRow), sheet.Columns.Count).SetAutoFilter();
                worksheet.SheetView.FreezeRows(headerRow);
                worksheet.Columns(1, sheet.Columns.Count).AdjustToContents(headerRow, row, 8, 60);
            }
        }

        if (spreadsheet.Sheets.Count == 0)
        {
            workbook.Worksheets.Add("Report").Cell(1, 1).Value = spreadsheet.Title;
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Set(IXLCell cell, SpreadsheetColumnKind kind, object? value)
    {
        switch (value)
        {
            case null:
                return;
            case decimal d when kind == SpreadsheetColumnKind.Money:
                cell.Value = d;
                cell.Style.NumberFormat.Format = MoneyFormat;
                return;
            case decimal d when kind == SpreadsheetColumnKind.Percent:
                cell.Value = d / 100m;
                cell.Style.NumberFormat.Format = "0.0%";
                return;
            case decimal d:
                cell.Value = d;
                return;
            case int i:
                cell.Value = i;
                cell.Style.NumberFormat.Format = "#,##0";
                return;
            case DateOnly date:
                cell.Value = date.ToDateTime(TimeOnly.MinValue);
                cell.Style.DateFormat.Format = "d mmm yyyy";
                return;
            default:
                SetText(cell, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                return;
        }
    }

    /// <summary>Writes text as text; text a spreadsheet could read as a formula (=, +, -, @, tab, CR) gets the quote prefix.</summary>
    internal static void SetText(IXLCell cell, string text)
    {
        cell.Value = text;
        if (LooksLikeFormula(text))
        {
            cell.Style.IncludeQuotePrefix = true;
        }
    }

    internal static bool LooksLikeFormula(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string(name.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray()).Trim();
        clean = string.IsNullOrEmpty(clean) ? "Sheet" : clean;
        clean = clean.Length > MaxSheetNameLength ? clean[..MaxSheetNameLength] : clean;
        var candidate = clean;
        for (var n = 2; !used.Add(candidate); n++)
        {
            var suffix = $" {n}";
            candidate = (clean.Length + suffix.Length > MaxSheetNameLength ? clean[..(MaxSheetNameLength - suffix.Length)] : clean) + suffix;
        }

        return candidate;
    }
}
