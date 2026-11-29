using System.Globalization;
using System.IO.Packaging;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Vyxum.Modules.Products;

/// <summary>One data row of an import file. Empty cells are null. Numbers are invariant-culture text.</summary>
/// <param name="RowNumber">The row number in Excel, starting at 1 (the header is usually row 1).</param>
/// <param name="Code">PLU code.</param>
/// <param name="Name">Product name.</param>
/// <param name="SaleUnit">Sale unit; null when the cell is empty.</param>
/// <param name="UnitPrice">Price per kg.</param>
/// <param name="UnitCost">Cost per kg.</param>
/// <param name="PackageTare">Package tare in kg.</param>
/// <param name="ShelfLifeDays">Shelf life in days.</param>
/// <param name="TargetWeight">Target weight in kg.</param>
/// <param name="LowerTolerance">Lower tolerance in kg.</param>
/// <param name="UpperTolerance">Upper tolerance in kg.</param>
/// <param name="Barcode">Barcode.</param>
/// <param name="BarcodePrefix">Barcode prefix.</param>
/// <param name="LotTracking">Lot tracking; null when the cell is empty.</param>
/// <param name="Ingredients">Ingredients.</param>
/// <param name="Sku">Stock code (SKU).</param>
/// <param name="ParseErrors">Cells whose text is not a known value: field name to resx keys.</param>
public sealed record ProductImportRow(
    int RowNumber,
    string? Code,
    string? Name,
    SaleUnit? SaleUnit,
    string? UnitPrice,
    string? UnitCost,
    string? PackageTare,
    int? ShelfLifeDays,
    string? TargetWeight,
    string? LowerTolerance,
    string? UpperTolerance,
    string? Barcode,
    string? BarcodePrefix,
    bool? LotTracking,
    string? Ingredients,
    string? Sku,
    IReadOnlyDictionary<string, string[]> ParseErrors);

/// <summary>The rows of an import file and the header texts that matched no column.</summary>
/// <param name="Rows">Data rows in file order; empty rows are left out.</param>
/// <param name="UnknownColumns">Header texts that were ignored.</param>
public sealed record ProductImportFile(IReadOnlyList<ProductImportRow> Rows, IReadOnlyList<string> UnknownColumns);

/// <summary>Reads the first worksheet of an .xlsx file into <see cref="ProductImportRow"/>s. Columns are found by header text.</summary>
public static class ProductImportReader
{
    private static readonly string[] TrueTexts = ["evet", "e", "yes", "y", "true", "1", "x", "var"];
    private static readonly string[] FalseTexts = ["hayir", "h", "no", "n", "false", "0", "yok"];

    /// <summary>Reads the file. Throws <see cref="ProductImportFileException"/> when it is not a usable .xlsx.</summary>
    /// <param name="stream">The file, seekable.</param>
    /// <param name="maxRows">Most data rows allowed.</param>
    public static ProductImportFile Read(Stream stream, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            return ReadCore(stream, maxRows);
        }
        catch (Exception e) when (e is OpenXmlPackageException or InvalidDataException or FileFormatException or XmlException
            or IOException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new ProductImportFileException("products.ImportNotXlsx");
        }
    }

    private static ProductImportFile ReadCore(Stream stream, int maxRows)
    {
        using var document = SpreadsheetDocument.Open(stream, false);
        var workbookPart = document.WorkbookPart ?? throw new ProductImportFileException("products.ImportNotXlsx");
        var sheet = workbookPart.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault()
            ?? throw new ProductImportFileException("products.ImportNotXlsx");
        if (sheet.Id?.Value is not { } sheetId || workbookPart.GetPartById(sheetId) is not WorksheetPart sheetPart)
        {
            throw new ProductImportFileException("products.ImportNotXlsx");
        }

        var shared = ReadSharedStrings(workbookPart);
        var rows = new List<ProductImportRow>();
        var unknown = new List<string>();
        Dictionary<int, ProductImportColumns.Column>? map = null;
        var fallbackRow = 0;

        using var reader = OpenXmlReader.Create(sheetPart);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement)
            {
                continue;
            }

            var row = (Row)reader.LoadCurrentElement()!;
            fallbackRow++;
            var number = row.RowIndex?.Value is { } index ? (int)index : fallbackRow;
            var cells = ReadCells(row, shared);
            if (cells.Values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            if (map is null)
            {
                map = MapHeader(cells, unknown);
                continue;
            }

            if (rows.Count >= maxRows)
            {
                throw new ProductImportFileException("products.ImportTooManyRows");
            }

            rows.Add(ToRow(number, cells, map));
        }

        return map is null ? throw new ProductImportFileException("products.ImportMissingColumns") : new ProductImportFile(rows, unknown);
    }

    private static Dictionary<int, ProductImportColumns.Column> MapHeader(Dictionary<int, string> cells, List<string> unknown)
    {
        var map = new Dictionary<int, ProductImportColumns.Column>();
        foreach (var (index, text) in cells.OrderBy(c => c.Key))
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (ProductImportColumns.ByHeader.TryGetValue(ProductImportColumns.Normalize(text), out var column) && !map.ContainsValue(column))
            {
                map[index] = column;
            }
            else
            {
                unknown.Add(text.Trim());
            }
        }

        if (!map.ContainsValue(ProductImportColumns.All[0]) || !map.ContainsValue(ProductImportColumns.All[1]))
        {
            throw new ProductImportFileException("products.ImportMissingColumns");
        }

        return map;
    }

    private static ProductImportRow ToRow(int number, Dictionary<int, string> cells, Dictionary<int, ProductImportColumns.Column> map)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (index, column) in map)
        {
            values[column.Field] = cells.TryGetValue(index, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        }

        string? Text(string field) => values.GetValueOrDefault(field);
        string? Number(string field) => NormalizeNumber(Text(field));

        var errors = new Dictionary<string, string[]>();

        SaleUnit? saleUnit = null;
        if (Text("saleUnit") is { } unitText)
        {
            saleUnit = ParseSaleUnit(unitText);
            if (saleUnit is null)
            {
                errors["saleUnit"] = ["products.ImportInvalidSaleUnit"];
            }
        }

        bool? lot = null;
        if (Text("lotTracking") is { } lotText)
        {
            lot = ParseYesNo(lotText);
            if (lot is null)
            {
                errors["lotTracking"] = ["products.ImportInvalidYesNo"];
            }
        }

        int? shelfLife = null;
        if (Number("shelfLifeDays") is { } shelfText)
        {
            if (decimal.TryParse(shelfText, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var days)
                && days == decimal.Truncate(days) && Math.Abs(days) <= int.MaxValue)
            {
                shelfLife = (int)days;
            }
            else
            {
                errors["shelfLifeDays"] = ["products.InvalidNumber"];
            }
        }

        return new ProductImportRow(
            number, Text("code"), Text("name"), saleUnit, Number("unitPrice"), Number("unitCost"), Number("packageTare"), shelfLife,
            Number("targetWeight"), Number("lowerTolerance"), Number("upperTolerance"), Text("barcode"), Text("barcodePrefix"), lot, Text("ingredients"), Text("sku"), errors);
    }

    private static SaleUnit? ParseSaleUnit(string text) => ProductImportColumns.Normalize(text) switch
    {
        "kg" or "kilo" or "kilogram" or "kgm" => SaleUnit.Kg,
        "adet" or "ad" or "piece" or "pieces" or "pcs" or "pc" or "ea" or "each" => SaleUnit.Piece,
        _ => null,
    };

    private static bool? ParseYesNo(string text)
    {
        var normalized = ProductImportColumns.Normalize(text);
        return TrueTexts.Contains(normalized) ? true : FalseTexts.Contains(normalized) ? false : null;
    }

    /// <summary>
    /// Turns "1,5", "1.5", "1.234,5" and "1,234.5" into "1.5", "1.5", "1234.5" and "1234.5": when both separators appear the last one is
    /// the decimal separator. Text that is not a number is returned unchanged, so validation reports it.
    /// </summary>
    internal static string? NormalizeNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        var lastDot = trimmed.LastIndexOf('.');
        var lastComma = trimmed.LastIndexOf(',');
        if (lastDot < 0 && lastComma < 0)
        {
            return trimmed;
        }

        if (lastDot >= 0 && lastComma >= 0)
        {
            var decimalAt = Math.Max(lastDot, lastComma);
            var other = lastDot > lastComma ? ',' : '.';
            return trimmed[..decimalAt].Replace(other.ToString(), string.Empty, StringComparison.Ordinal) + "." + trimmed[(decimalAt + 1)..];
        }

        // Only one kind of separator: a comma is the decimal separator.
        return trimmed.Replace(',', '.');
    }

    private static List<string> ReadSharedStrings(WorkbookPart workbookPart)
    {
        var list = new List<string>();
        if (workbookPart.SharedStringTablePart is not { } part)
        {
            return list;
        }

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
            {
                list.Add(((SharedStringItem)reader.LoadCurrentElement()!).InnerText);
            }
        }

        return list;
    }

    private static Dictionary<int, string> ReadCells(Row row, List<string> shared)
    {
        var cells = new Dictionary<int, string>();
        var next = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            var column = cell.CellReference?.Value is { } reference ? ColumnIndex(reference) : next;
            next = column + 1;
            if (column < 0)
            {
                continue;
            }

            var text = CellText(cell, shared);
            if (text is not null)
            {
                cells[column] = text;
            }
        }

        return cells;
    }

    private static string? CellText(Cell cell, List<string> shared)
    {
        var type = cell.DataType?.Value;
        if (type == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText;
        }

        var value = cell.CellValue?.Text;
        if (value is null)
        {
            return null;
        }

        if (type == CellValues.SharedString)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < shared.Count ? shared[index] : null;
        }

        if (type == CellValues.Boolean)
        {
            return value is "1" ? "true" : "false";
        }

        if (type == CellValues.String || type == CellValues.Error || type == CellValues.Date)
        {
            return value;
        }

        // A number: Excel keeps up to 17 digits ("0.012" may be stored as 1.2E-2 or with float noise), so go through 15 digits.
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) && Math.Abs(number) < 1e27)
        {
            return ((decimal)number).ToString(CultureInfo.InvariantCulture);
        }

        return value;
    }

    private static int ColumnIndex(string reference)
    {
        var index = 0;
        var letters = 0;
        foreach (var c in reference)
        {
            if (!char.IsAsciiLetter(c))
            {
                break;
            }

            index = (index * 26) + (char.ToUpperInvariant(c) - 'A' + 1);
            letters++;
        }

        return letters == 0 ? -1 : index - 1;
    }
}
