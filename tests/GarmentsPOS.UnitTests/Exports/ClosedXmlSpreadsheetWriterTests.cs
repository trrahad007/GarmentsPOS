using ClosedXML.Excel;
using GarmentsPOS.Application.Common.Exports;
using GarmentsPOS.Infrastructure.Exports;

namespace GarmentsPOS.UnitTests.Exports;

/// <summary>The Excel writer (RPT-06): typed cells, safe text, sheet names.</summary>
public sealed class ClosedXmlSpreadsheetWriterTests
{
    private static XLWorkbook Open(byte[] bytes) => new(new MemoryStream(bytes));

    [Fact]
    public void Values_keep_their_types_and_formats()
    {
        var sheet = new SpreadsheetSheet("Data",
            [new("Name"), new("Units", SpreadsheetColumnKind.Integer), new("Amount", SpreadsheetColumnKind.Money), new("Rate", SpreadsheetColumnKind.Percent), new("Date", SpreadsheetColumnKind.Date)],
            [["Polo", 3, 1234.5m, 13.3m, new DateOnly(2026, 12, 21)], ["No rate", 0, -20m, null, null]],
            ["Dates: December"]);

        using var workbook = Open(new ClosedXmlSpreadsheetWriter().Write(new Spreadsheet("Sales report", [sheet])));

        var ws = workbook.Worksheet("Data");
        Assert.Equal("Sales report", ws.Cell(1, 1).GetString());
        Assert.Equal("Dates: December", ws.Cell(2, 1).GetString());
        Assert.Equal("Amount", ws.Cell(4, 3).GetString()); // title, note, blank line, header
        Assert.Equal(1234.5, ws.Cell(5, 3).GetDouble());
        Assert.Equal(3, ws.Cell(5, 2).GetDouble());
        Assert.Equal(0.133, ws.Cell(5, 4).GetDouble(), 3);
        Assert.Equal(new DateTime(2026, 12, 21), ws.Cell(5, 5).GetDateTime());
        Assert.Equal(-20, ws.Cell(6, 3).GetDouble());
        Assert.True(ws.Cell(6, 4).IsEmpty());
        Assert.True(ws.AutoFilter.IsEnabled);
    }

    [Fact]
    public void Text_that_looks_like_a_formula_stays_text()
    {
        var sheet = new SpreadsheetSheet("Data", [new("Name")], [["=HYPERLINK(\"http://x\")"], ["+880 1712"], ["Plain"]]);

        using var workbook = Open(new ClosedXmlSpreadsheetWriter().Write(new Spreadsheet("T", [sheet])));

        var ws = workbook.Worksheet(1);
        Assert.False(ws.Cell(4, 1).HasFormula);
        Assert.Equal("=HYPERLINK(\"http://x\")", ws.Cell(4, 1).GetString());
        Assert.True(ws.Cell(4, 1).Style.IncludeQuotePrefix);
        Assert.True(ws.Cell(5, 1).Style.IncludeQuotePrefix);
        Assert.False(ws.Cell(6, 1).Style.IncludeQuotePrefix);
    }

    [Fact]
    public void Sheet_names_are_cleaned_shortened_and_unique()
    {
        var empty = new List<SpreadsheetColumn>();
        var sheets = new[] { "By day", "By day", "Refusal reasons / why: [all]", new string('x', 40) }
            .Select(n => new SpreadsheetSheet(n, empty, [])).ToList();

        using var workbook = Open(new ClosedXmlSpreadsheetWriter().Write(new Spreadsheet("T", sheets)));

        Assert.Equal(["By day", "By day 2", "Refusal reasons  why all", new string('x', 31)], workbook.Worksheets.Select(w => w.Name));
    }
}
