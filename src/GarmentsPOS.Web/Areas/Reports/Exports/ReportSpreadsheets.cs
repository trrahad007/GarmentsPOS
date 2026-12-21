using GarmentsPOS.Application.Common.Exports;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using GarmentsPOS.Web.Formatting;
using K = GarmentsPOS.Application.Common.Exports.SpreadsheetColumnKind;

namespace GarmentsPOS.Web.Areas.Reports.Exports;

/// <summary>
/// Turns report results into spreadsheets (RPT-06). Each mapping works from the same object the page shows, so a
/// column hidden on the page (profit, money owed) is left out of the file too.
/// </summary>
public static class ReportSpreadsheets
{
    public static string FileName(string report, DateRange range) =>
        $"{report}-{range.From:yyyy-MM-dd}-to-{range.To:yyyy-MM-dd}.xlsx";

    private static SpreadsheetColumn C(string header, K kind = K.Text) => new(header, kind);

    private static IReadOnlyList<object?> R(params object?[] values) => values;

    private static List<string> Notes(DateRange range, params string[] more) => [$"Dates: {DateRangeFilter.Describe(range)} (Dhaka business days)", .. more];

    public static Spreadsheet Sales(SalesSummary s, bool ownOnly, bool showProfit)
    {
        var notes = Notes(s.Range, "Amounts exclude VAT; returns count on the day they were completed.", ownOnly ? "Your own sales only." : "All salespeople.");
        List<SpreadsheetColumn> dayColumns = [C("Date", K.Date), C("Sales", K.Integer), C("Units", K.Integer), C("Gross sales", K.Money), C("Returns", K.Integer), C("Returns value", K.Money), C("Net sales", K.Money), C("VAT", K.Money)];
        if (showProfit)
        {
            dayColumns.AddRange([C("Cost of goods", K.Money), C("Gross profit", K.Money)]);
        }

        var days = s.Days.Select(d =>
        {
            List<object?> row = [d.Date, d.Sales, d.Units, d.GrossSales, d.ReturnsCount, d.Returns, d.NetRevenue, d.Tax];
            if (showProfit)
            {
                row.AddRange([d.CostOfGoodsSold, d.GrossProfit]);
            }

            return (IReadOnlyList<object?>)row;
        }).ToList();

        return new Spreadsheet("Sales report", [
            new SpreadsheetSheet("By day", dayColumns, days, notes),
            new SpreadsheetSheet("Top products", [C("Product"), C("Units", K.Integer), C("Net sales", K.Money)],
                s.TopProducts.Select(p => R(p.ProductName, p.Units, p.NetRevenue)).ToList(), notes),
            new SpreadsheetSheet("By category", [C("Category"), C("Units", K.Integer), C("Net sales", K.Money)],
                s.Categories.Select(c => R(c.Category, c.Units, c.NetRevenue)).ToList(), notes),
            new SpreadsheetSheet("Payments", [C("Method"), C("Amount", K.Money)],
                s.Payments.Select(p => R(p.Method, p.Amount)).ToList(), notes),
        ]);
    }

    public static Spreadsheet ProfitAndLoss(ProfitAndLossReport r)
    {
        var notes = Notes(r.Range, "Amounts exclude VAT (BUSINESS_WORKFLOWS §9).");
        var summary = new List<IReadOnlyList<object?>>
        {
            R("Gross sales", r.GrossSales), R("Returns", -r.Returns), R("Net revenue", r.NetRevenue),
            R("Cost of goods sold", -r.CostOfGoodsSold), R("Gross profit", r.GrossProfit),
            R("Stock losses", -r.StockLosses), R("Expenses", -r.TotalExpenses), R("Net profit", r.NetProfit),
            R("VAT collected (not income)", r.VatCollected),
        };
        return new Spreadsheet("Profit and loss", [
            new SpreadsheetSheet("Summary", [C("Line"), C("Amount", K.Money)], summary, notes),
            new SpreadsheetSheet("By day", [C("Date", K.Date), C("Net revenue", K.Money), C("Cost of goods", K.Money), C("Gross profit", K.Money), C("Stock losses", K.Money), C("Expenses", K.Money), C("Net profit", K.Money)],
                r.Days.Select(d => R(d.Date, d.NetRevenue, d.CostOfGoodsSold, d.GrossProfit, d.StockLosses, d.Expenses, d.NetProfit)).ToList(), notes),
            new SpreadsheetSheet("Expenses", [C("Category"), C("Amount", K.Money)],
                r.Expenses.Select(e => R(e.Category, e.Amount)).ToList(), notes),
        ]);
    }

    public static Spreadsheet Purchasing(PurchasingReport r)
    {
        var notes = Notes(r.Range, "Orders by order date; receipts by day received; returns by approval day.",
            r.ShowsMoneyOwed ? "Owed now is today's balance, whatever the dates." : "Payments and balances are not included for your role.");
        List<SpreadsheetColumn> columns = [C("Supplier"), C("Code"), C("Orders", K.Integer), C("Ordered", K.Money), C("Receipts", K.Integer), C("Late", K.Integer),
            C("Accepted", K.Money), C("Units accepted", K.Integer), C("Units refused", K.Integer), C("Refused %", K.Percent), C("Returned", K.Money)];
        if (r.ShowsMoneyOwed)
        {
            columns.AddRange([C("Paid", K.Money), C("Owed now", K.Money)]);
        }

        var rows = r.Suppliers.Select(s =>
        {
            List<object?> row = [s.Supplier, s.Code, s.Orders, s.Ordered, s.Receipts, s.LateReceipts, s.Accepted, s.UnitsAccepted, s.UnitsRejected, s.RejectionRatePercent, s.Returned];
            if (r.ShowsMoneyOwed)
            {
                row.AddRange([s.Paid, s.OwedNow]);
            }

            return (IReadOnlyList<object?>)row;
        }).ToList();

        return new Spreadsheet("Purchasing report", [
            new SpreadsheetSheet("By supplier", columns, rows, notes),
            new SpreadsheetSheet("Refusal reasons", [C("Reason"), C("Units", K.Integer)], r.RejectionReasons.Select(x => R(x.Reason, x.Units)).ToList(), notes),
        ]);
    }

    public static Spreadsheet Inventory(InventoryReport r)
    {
        var valueNotes = new List<string> { "Stock value as of now, at average cost and at today's selling prices." };
        var notes = Notes(r.Range, "Movements valued at their recorded unit cost.");
        List<SpreadsheetColumn> groupColumns = [C("Name"), C("Items", K.Integer), C("Units", K.Integer), C("At cost", K.Money), C("At selling price", K.Money), C("Margin %", K.Percent)];
        return new Spreadsheet("Inventory report", [
            new SpreadsheetSheet("By warehouse", groupColumns, r.ByWarehouse.Select(g => R(g.Name, g.Items, g.Units, g.CostValue, g.RetailValue, g.MarginPercent)).ToList(), valueNotes),
            new SpreadsheetSheet("By category", groupColumns, r.ByCategory.Select(g => R(g.Name, g.Items, g.Units, g.CostValue, g.RetailValue, g.MarginPercent)).ToList(), valueNotes),
            new SpreadsheetSheet("Movements", [C("Movement"), C("Times", K.Integer), C("Units in", K.Integer), C("Units out", K.Integer), C("At recorded cost", K.Money)],
                r.Movements.Select(m => R(StockLabels.TypeName(m.Type), m.Movements, m.UnitsIn, m.UnitsOut, m.Value)).ToList(), notes),
            new SpreadsheetSheet("Not sold", [C("SKU"), C("Product"), C("On hand", K.Integer), C("At cost", K.Money), C("Last sold", K.Date)],
                r.SlowMovers.Select(s => R(s.Sku, s.Product, s.OnHand, s.CostValue, s.LastSold)).ToList(),
                Notes(r.Range, $"Items in stock with no completed sale in these dates, largest value first (top {r.SlowMovers.Count} of {r.SlowMoverItems}).")),
        ]);
    }

    public static Spreadsheet Employees(EmployeeSalesReport r)
    {
        var notes = Notes(r.Range, "Amounts exclude VAT; discounts are as given at the till (VAT included).");
        List<SpreadsheetColumn> columns = [C("Salesperson"), C("Code"), C("Sales", K.Integer), C("Units", K.Integer), C("Gross sales", K.Money), C("Returns", K.Integer), C("Returns value", K.Money),
            C("Net sales", K.Money), C("Average sale", K.Money), C("Return rate %", K.Percent), C("Discounts", K.Money), C("Approved discounts", K.Integer), C("Cancelled", K.Integer),
            C("Sessions closed", K.Integer), C("Over / short", K.Money)];
        if (r.ShowsProfit)
        {
            columns.Add(C("Gross profit", K.Money));
        }

        var rows = r.Employees.Select(e =>
        {
            List<object?> row = [e.Name, e.Code, e.Sales, e.Units, e.GrossSales, e.Returns, e.ReturnsValue, e.NetSales, e.AverageSale, e.ReturnRatePercent,
                e.Discounts, e.OverrideSales, e.CancelledSales, e.SessionsClosed, e.CashVariance];
            if (r.ShowsProfit)
            {
                row.Add(e.GrossProfit);
            }

            return (IReadOnlyList<object?>)row;
        }).ToList();

        return new Spreadsheet("Employee sales", [new SpreadsheetSheet("By salesperson", columns, rows, notes)]);
    }
}
