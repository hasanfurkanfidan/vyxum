using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Vyxum.Modules.Tests;

/// <summary>A number cell written exactly as this text, like Excel stores it (for example <c>1.2E-2</c>).</summary>
internal sealed record RawNumber(string Text);

/// <summary>Builds small .xlsx files for the import tests.</summary>
internal static class TestWorkbook
{
    /// <summary>
    /// One array per row; null skips the cell. A string is an inline string (or a shared string when <paramref name="sharedStrings"/>),
    /// a double, decimal or int a number, a bool a boolean cell.
    /// </summary>
    public static byte[] Build(object?[][] rows, bool sharedStrings = false)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbookPart = document.AddWorkbookPart();
            var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
            workbookPart.Workbook = new Workbook(new Sheets(new Sheet { Id = workbookPart.GetIdOfPart(sheetPart), SheetId = 1, Name = "Sheet1" }));

            var shared = new List<string>();
            var data = new SheetData();
            for (var r = 0; r < rows.Length; r++)
            {
                var row = new Row { RowIndex = (uint)(r + 1) };
                for (var c = 0; c < rows[r].Length; c++)
                {
                    if (rows[r][c] is not { } value)
                    {
                        continue;
                    }

                    var cell = new Cell { CellReference = $"{(char)('A' + c)}{r + 1}" };
                    switch (value)
                    {
                        case string text when sharedStrings:
                            cell.DataType = CellValues.SharedString;
                            cell.CellValue = new CellValue(shared.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            shared.Add(text);
                            break;
                        case string text:
                            cell.DataType = CellValues.InlineString;
                            cell.InlineString = new InlineString(new Text(text));
                            break;
                        case RawNumber raw:
                            cell.CellValue = new CellValue(raw.Text);
                            break;
                        case bool flag:
                            cell.DataType = CellValues.Boolean;
                            cell.CellValue = new CellValue(flag ? "1" : "0");
                            break;
                        default:
                            cell.CellValue = new CellValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
                            break;
                    }

                    row.Append(cell);
                }

                data.Append(row);
            }

            sheetPart.Worksheet = new Worksheet(data);
            if (sharedStrings)
            {
                var table = workbookPart.AddNewPart<SharedStringTablePart>();
                table.SharedStringTable = new SharedStringTable(shared.Select(s => new SharedStringItem(new Text(s))));
            }
        }

        return stream.ToArray();
    }
}
