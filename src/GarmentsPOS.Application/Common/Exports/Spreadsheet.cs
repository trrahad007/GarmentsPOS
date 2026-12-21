namespace GarmentsPOS.Application.Common.Exports;

/// <summary>How a column's values are written and formatted.</summary>
public enum SpreadsheetColumnKind
{
    Text,
    Integer,
    Money,
    Percent,
    Date,
}

public sealed record SpreadsheetColumn(string Header, SpreadsheetColumnKind Kind = SpreadsheetColumnKind.Text);

/// <summary>
/// One worksheet: columns and rows of values (string, int, decimal, DateOnly or null). Percent values are written as
/// given (e.g. 13.3 means 13.3%). Optional notes are written above the table (range, basis of the figures).
/// </summary>
public sealed record SpreadsheetSheet(string Name, IReadOnlyList<SpreadsheetColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<string>? Notes = null);

public sealed record Spreadsheet(string Title, IReadOnlyList<SpreadsheetSheet> Sheets);

/// <summary>Writes a spreadsheet as an .xlsx file (Infrastructure: ClosedXML).</summary>
public interface ISpreadsheetWriter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    byte[] Write(Spreadsheet spreadsheet);
}
