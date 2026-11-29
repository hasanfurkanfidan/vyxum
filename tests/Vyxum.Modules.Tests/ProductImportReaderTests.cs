using Shouldly;
using Vyxum.Modules.Products;
using Xunit;

namespace Vyxum.Modules.Tests;

public class ProductImportReaderTests
{
    private static ProductImportFile Read(object?[][] rows, int maxRows = 100, bool shared = false) =>
        ProductImportReader.Read(new MemoryStream(TestWorkbook.Build(rows, shared)), maxRows);

    [Fact]
    public void Turkish_headers_are_read()
    {
        var file = Read([
            ["PLU", "Ürün adı", "Satış birimi", "Birim fiyat (kg başına)", "Birim maliyet (kg başına)", "Ambalaj darası (kg)", "Raf ömrü (gün)", "Hedef ağırlık (kg)", "Alt tolerans (kg)", "Üst tolerans (kg)", "Barkod", "Barkod öneki", "Parti takibi", "İçindekiler"],
            ["1001", "Kaju", "adet", "780,5", "412.5", "0,012", "180", "0.25", "0,005", "0,01", "869", "29", "Evet", "Kaju*, tuz"],
        ]);

        var row = file.Rows.ShouldHaveSingleItem();
        row.RowNumber.ShouldBe(2);
        row.Code.ShouldBe("1001");
        row.Name.ShouldBe("Kaju");
        row.SaleUnit.ShouldBe(SaleUnit.Piece);
        row.UnitPrice.ShouldBe("780.5");
        row.UnitCost.ShouldBe("412.5");
        row.PackageTare.ShouldBe("0.012");
        row.ShelfLifeDays.ShouldBe(180);
        row.TargetWeight.ShouldBe("0.25");
        row.LowerTolerance.ShouldBe("0.005");
        row.UpperTolerance.ShouldBe("0.01");
        row.Barcode.ShouldBe("869");
        row.BarcodePrefix.ShouldBe("29");
        row.LotTracking.ShouldBe(true);
        row.Ingredients.ShouldBe("Kaju*, tuz");
        row.ParseErrors.ShouldBeEmpty();
        file.UnknownColumns.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Stok kodu (SKU)")]
    [InlineData("Stock code (SKU)")]
    [InlineData("SKU")]
    [InlineData("stock code")]
    public void The_stock_code_column_is_found_by_its_headers(string header)
    {
        var file = Read([["PLU", "Name", header], ["1001", "Kaju", " STK-9 "]]);

        file.UnknownColumns.ShouldBeEmpty();
        file.Rows.ShouldHaveSingleItem().Sku.ShouldBe("STK-9");
    }

    [Fact]
    public void A_bare_stok_kodu_header_still_means_the_plu()
    {
        var file = Read([["Stok kodu", "Ürün adı", "SKU"], ["1001", "Kaju", "STK-9"]]);

        var row = file.Rows.ShouldHaveSingleItem();
        row.Code.ShouldBe("1001");
        row.Sku.ShouldBe("STK-9");
    }

    [Fact]
    public void English_headers_are_read_with_shared_strings_and_any_case()
    {
        var file = Read([
            ["code", "PRODUCT NAME", "Sold by", "Unit price", "lot tracking", "Colour"],
            ["A1", "Cheese", "KG", "12.5", "no", "red"],
        ], shared: true);

        var row = file.Rows.ShouldHaveSingleItem();
        row.Code.ShouldBe("A1");
        row.Name.ShouldBe("Cheese");
        row.SaleUnit.ShouldBe(SaleUnit.Kg);
        row.UnitPrice.ShouldBe("12.5");
        row.LotTracking.ShouldBe(false);
        file.UnknownColumns.ShouldBe(["Colour"]);
    }

    [Fact]
    public void Column_order_does_not_matter_and_diacritics_are_ignored()
    {
        var file = Read([
            ["URUN ADI", "Hedef agirlik", "plu"],
            ["Fındık", "0,5", "7"],
        ]);

        var row = file.Rows.ShouldHaveSingleItem();
        (row.Code, row.Name, row.TargetWeight).ShouldBe(("7", "Fındık", "0.5"));
    }

    [Fact]
    public void The_header_is_the_first_non_empty_row_and_empty_rows_are_skipped()
    {
        var file = Read([
            [],
            ["Kod", "Ad"],
            [null, null],
            ["1", "A"],
            [],
            ["2", "B"],
        ]);

        file.Rows.Select(r => (r.RowNumber, r.Code)).ShouldBe([(4, "1"), (6, "2")]);
    }

    [Theory]
    [InlineData("1,5", "1.5")]
    [InlineData("1.5", "1.5")]
    [InlineData("1.234,5", "1234.5")]
    [InlineData("1,234.5", "1234.5")]
    [InlineData("12", "12")]
    [InlineData("abc", "abc")]
    public void Text_numbers_take_comma_or_dot(string text, string expected)
    {
        var file = Read([["PLU", "Name", "Unit price"], ["1", "A", text]]);

        file.Rows.ShouldHaveSingleItem().UnitPrice.ShouldBe(expected);
    }

    [Fact]
    public void Numeric_cells_have_no_float_noise()
    {
        var file = Read([
            ["PLU", "Name", "Package tare", "Unit price", "Shelf life", "Target weight", "Barcode"],
            [417, "A", new RawNumber("1.2E-2"), new RawNumber("0.30000000000000004"), 180, 0.25, new RawNumber("8690000020011")],
        ]);

        var row = file.Rows.ShouldHaveSingleItem();
        row.Code.ShouldBe("417");
        row.PackageTare.ShouldBe("0.012");
        row.UnitPrice.ShouldBe("0.3");
        row.ShelfLifeDays.ShouldBe(180);
        row.TargetWeight.ShouldBe("0.25");
        row.Barcode.ShouldBe("8690000020011");
    }

    [Theory]
    [InlineData("Evet", true)]
    [InlineData("hayır", false)]
    [InlineData("Yes", true)]
    [InlineData("NO", false)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("true", true)]
    [InlineData("X", true)]
    [InlineData("x", true)]
    public void Lot_tracking_text_is_understood(string text, bool expected)
    {
        var file = Read([["PLU", "Name", "Lot tracking"], ["1", "A", text]]);

        file.Rows.ShouldHaveSingleItem().LotTracking.ShouldBe(expected);
    }

    [Fact]
    public void Lot_tracking_takes_boolean_and_numeric_cells_and_blank_is_unset()
    {
        var file = Read([
            ["PLU", "Name", "Lot tracking"],
            ["1", "A", true],
            ["2", "B", false],
            ["3", "C", 1],
            ["4", "D", null],
            ["5", "E", "maybe"],
        ]);

        file.Rows.Select(r => r.LotTracking).ShouldBe([true, false, true, null, null]);
        file.Rows[4].ParseErrors["lotTracking"].ShouldBe(["products.ImportInvalidYesNo"]);
    }

    [Fact]
    public void An_unknown_sale_unit_is_a_row_error_and_blank_is_unset()
    {
        var file = Read([["PLU", "Name", "Sold by"], ["1", "A", "litre"], ["2", "B", null], ["3", "C", "pcs"]]);

        file.Rows[0].ParseErrors["saleUnit"].ShouldBe(["products.ImportInvalidSaleUnit"]);
        file.Rows[1].SaleUnit.ShouldBeNull();
        file.Rows[2].SaleUnit.ShouldBe(SaleUnit.Piece);
    }

    [Fact]
    public void A_missing_required_column_rejects_the_file()
    {
        var ex = Should.Throw<ProductImportFileException>(() => Read([["PLU", "Price"], ["1", "2"]]));

        ex.Key.ShouldBe("products.ImportMissingColumns");
        Should.Throw<ProductImportFileException>(() => Read([["Name", "Price"], ["A", "2"]])).Key.ShouldBe("products.ImportMissingColumns");
        Should.Throw<ProductImportFileException>(() => Read([[], []])).Key.ShouldBe("products.ImportMissingColumns");
    }

    [Fact]
    public void Bytes_that_are_not_an_xlsx_are_rejected_with_a_key()
    {
        foreach (var bytes in new[] { "hello"u8.ToArray(), [], new byte[] { 0x50, 0x4B, 3, 4, 1, 2, 3 } })
        {
            Should.Throw<ProductImportFileException>(() => ProductImportReader.Read(new MemoryStream(bytes), 10)).Key.ShouldBe("products.ImportNotXlsx");
        }
    }

    [Fact]
    public void Too_many_rows_are_rejected()
    {
        var rows = new List<object?[]> { new object?[] { "PLU", "Name" } };
        rows.AddRange(Enumerable.Range(1, 4).Select(i => new object?[] { i.ToString(System.Globalization.CultureInfo.InvariantCulture), "P" }));

        Read([.. rows], maxRows: 4).Rows.Count.ShouldBe(4);
        Should.Throw<ProductImportFileException>(() => Read([.. rows], maxRows: 3)).Key.ShouldBe("products.ImportTooManyRows");
    }
}
