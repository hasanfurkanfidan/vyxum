using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Vyxum.Modules.Products;

/// <summary>Writes the empty import workbook: a bold, frozen header row in the user's language and one example row.</summary>
public static class ProductImportTemplate
{
    /// <summary>Media type of the file.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>File name offered for download.</summary>
    public const string FileName = "product-import-template.xlsx";

    private const uint BoldStyle = 1;

    private static readonly double[] Widths = [10, 28, 14, 16, 16, 16, 14, 16, 14, 14, 18, 18, 14, 14, 30];

    /// <summary>Builds the template with headers and the example in <paramref name="culture"/>; the stream is positioned at its start.</summary>
    public static MemoryStream Create(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        string Text(string key) => ProductsStrings.Get(key, culture) ?? key;

        var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, autoSave: true))
        {
            var workbookPart = document.AddWorkbookPart();
            var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
            workbookPart.Workbook = new Workbook(new Sheets(new Sheet { Id = workbookPart.GetIdOfPart(sheetPart), SheetId = 1, Name = Text("Breadcrumb") }));
            workbookPart.AddNewPart<WorkbookStylesPart>().Stylesheet = new Stylesheet(
                new Fonts(new Font(), new Font(new Bold())) { Count = 2U },
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2U },
                new Borders(new Border()) { Count = 1U },
                new CellStyleFormats(new CellFormat()) { Count = 1U },
                new CellFormats(new CellFormat(), new CellFormat { FontId = 1U, ApplyFont = true }) { Count = 2U });

            var columns = new Columns();
            for (var i = 0; i < Widths.Length; i++)
            {
                columns.Append(new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = Widths[i], CustomWidth = true });
            }

            var header = new Row { RowIndex = 1U };
            foreach (var (column, index) in ProductImportColumns.All.Select((c, i) => (c, i)))
            {
                header.Append(TextCell(index, 1, Text(column.HeaderKey), BoldStyle));
            }

            // An example product sold by weight, with a barcode, a stock code and lot tracking.
            var example = new Row { RowIndex = 2U };
            Cell[] exampleCells =
            [
                TextCell(0, 2, "1001"),
                TextCell(1, 2, Text("ImportExampleName")),
                TextCell(2, 2, Text("ImportKg")),
                NumberCell(3, 2, "780"),
                NumberCell(4, 2, "412.5"),
                NumberCell(5, 2, "0.012"),
                NumberCell(6, 2, "180"),
                NumberCell(7, 2, "0.25"),
                NumberCell(8, 2, "0.005"),
                NumberCell(9, 2, "0.01"),
                TextCell(10, 2, "8690000020011"),
                TextCell(11, 2, "CSW-1001"),
                TextCell(12, 2, "29"),
                TextCell(13, 2, Text("ImportYes")),
                TextCell(14, 2, Text("ImportExampleIngredients")),
            ];
            example.Append(exampleCells);

            sheetPart.Worksheet = new Worksheet(
                new SheetViews(new SheetView(new Pane { VerticalSplit = 1D, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0U }),
                columns,
                new SheetData(header, example));
        }

        stream.Position = 0;
        return stream;
    }

    private static Cell TextCell(int column, uint row, string text, uint style = 0)
    {
        var cell = new Cell
        {
            CellReference = $"{(char)('A' + column)}{row}",
            DataType = CellValues.InlineString,
            InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }),
        };
        if (style != 0)
        {
            cell.StyleIndex = style;
        }

        return cell;
    }

    private static Cell NumberCell(int column, uint row, string invariantNumber) =>
        new() { CellReference = $"{(char)('A' + column)}{row}", CellValue = new CellValue(invariantNumber) };
}
