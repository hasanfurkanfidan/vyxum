using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using Vyxum.Modules.Products;
using Vyxum.Platform;
using Vyxum.Platform.Abstractions;
using Xunit;

namespace Vyxum.Modules.Tests;

/// <summary>Excel product import: preview, import, template and the endpoints.</summary>
public class ProductImportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly object?[] Header = ["PLU", "Ürün adı", "Satış birimi", "Birim fiyat", "Hedef ağırlık", "Barkod", "Parti takibi", "Raf ömrü (gün)"];

    private static MemoryStream File(params object?[][] dataRows) =>
        new(TestWorkbook.Build([Header, .. dataRows]));

    private static Task<List<Product>> ProductsAsync(ProductsTestApp app) =>
        app.WithDbAsync(db => db.Products.AsNoTracking().OrderBy(p => p.Code).ToListAsync(Ct));

    private static async Task<List<ProductSaved>> SavedAsync(ProductsTestApp app) =>
        [.. (await app.OutboxAsync()).Where(m => m.EventName == "products.product-saved").Select(m => (ProductSaved)IntegrationEventSerializer.Deserialize(m.Payload, typeof(ProductSaved)))];

    private static Task<ProductImportPreview> PreviewAsync(ProductsTestApp app, Stream file, bool update = false) =>
        app.WithImportAsync(s => s.PreviewAsync(file, update, Ct));

    private static Task<ProductImportResult> ImportAsync(ProductsTestApp app, Stream file, bool update = false) =>
        app.WithImportAsync(s => s.ImportAsync(file, update, Ct));

    private static async Task SeedAsync(ProductsTestApp app)
    {
        var (response, _) = await app.SendAsync(HttpMethod.Post, "/api/products", new
        {
            code = "A100",
            name = "Old name",
            unitPrice = "10.00",
            packageTare = "0.012",
            shelfLifeDays = 30,
            barcodePrefix = "28",
            ingredients = "Milk",
            barcode = "111",
            lotTracking = true,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task New_rows_are_created_with_barcode_and_lot_tracking_and_published(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);

        var result = await ImportAsync(app, File(
            ["1001", "Kaju", "kg", "780,5", 0.25, "8690000020011", "Evet", 180],
            ["1002", "Çikolata", "adet", 12, 0.1, null, "hayır", null]));

        (result.Created, result.Updated, result.Errors).ShouldBe((2, 0, 0));
        var products = await ProductsAsync(app);
        var kaju = products.Single(p => p.Code == "1001");
        kaju.Name.ShouldBe("Kaju");
        kaju.UnitPrice.ShouldBe(780.5m);
        kaju.TargetWeight.ShouldBe(0.25m);
        kaju.Barcode.ShouldBe("8690000020011");
        kaju.LotTracking.ShouldBeTrue();
        kaju.ShelfLifeDays.ShouldBe(180);
        kaju.IsActive.ShouldBeTrue();
        var piece = products.Single(p => p.Code == "1002");
        piece.SaleUnit.ShouldBe(SaleUnit.Piece);
        piece.LotTracking.ShouldBeFalse();

        // ProductSaved once for each imported product.
        var saved = await SavedAsync(app);
        saved.Select(s => s.Code).Order().ShouldBe(["1001", "1002"]);
        saved.Single(s => s.Code == "1001").Barcode.ShouldBe("8690000020011");
        saved.Single(s => s.Code == "1001").LotTracking.ShouldBe(true);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_stock_code_column_is_imported_and_an_empty_cell_keeps_the_value(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        object?[] header = ["PLU", "Ürün adı", "Stok kodu (SKU)"];

        var created = await ImportAsync(app, new MemoryStream(TestWorkbook.Build([header, ["1001", "Kaju", " STK-1001 "], ["1002", "Fındık", null]])));
        (created.Created, created.Errors).ShouldBe((2, 0));
        var products = await ProductsAsync(app);
        products.Single(p => p.Code == "1001").Sku.ShouldBe("STK-1001");
        products.Single(p => p.Code == "1002").Sku.ShouldBeNull();
        (await SavedAsync(app)).Single(s => s.Code == "1001").Sku.ShouldBe("STK-1001");

        // With the update flag a filled cell replaces it, an empty cell keeps it, and the same value is "unchanged".
        var updated = await ImportAsync(app, new MemoryStream(TestWorkbook.Build([header, ["1001", "Kaju", null], ["1002", "Fındık", "STK-1002"]])), update: true);
        (updated.Updated, updated.Unchanged).ShouldBe((1, 1));
        products = await ProductsAsync(app);
        products.Single(p => p.Code == "1001").Sku.ShouldBe("STK-1001");
        products.Single(p => p.Code == "1002").Sku.ShouldBe("STK-1002");

        var again = await ImportAsync(app, new MemoryStream(TestWorkbook.Build([header, ["1002", "Fındık", "STK-1002"]])), update: true);
        (again.Updated, again.Unchanged).ShouldBe((0, 1));
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task Preview_writes_nothing_and_reports_each_row(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        await SeedAsync(app);
        var outboxBefore = (await app.OutboxAsync()).Count;

        var preview = await PreviewAsync(app, File(
            ["a100", "Existing", "kg", 5, null, null, null, null],
            ["B200", "Brand new", "kg", 5, null, null, null, null],
            ["C300", "", "kg", 5, null, null, null, null]));

        (preview.New, preview.Update, preview.Unchanged, preview.Skipped, preview.Errors).ShouldBe((1, 0, 0, 1, 1));
        preview.Rows.Select(r => (r.Row, r.Status)).ShouldBe(
        [
            (2, ProductImportStatus.Skip), (3, ProductImportStatus.New), (4, ProductImportStatus.Error),
        ]);
        preview.Rows[2].Errors!["name"].ShouldBe(["products.NameRequired"]);
        (await ProductsAsync(app)).Select(p => p.Code).ShouldBe(["A100"]);
        (await app.OutboxAsync()).Count.ShouldBe(outboxBefore);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task An_existing_code_is_skipped_by_default_ignoring_case(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        await SeedAsync(app);

        var result = await ImportAsync(app, File(["a100", "Changed", "kg", 99, null, null, null, null]));

        (result.Created, result.Updated, result.Skipped).ShouldBe((0, 0, 1));
        var product = (await ProductsAsync(app)).ShouldHaveSingleItem();
        product.Name.ShouldBe("Old name");
        product.UnitPrice.ShouldBe(10m);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task With_the_flag_an_existing_product_is_updated_and_empty_cells_keep_the_value(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        await SeedAsync(app);

        var result = await ImportAsync(app, File(["A100", "New name", null, 12.5, null, null, null, null]), update: true);

        (result.Created, result.Updated, result.Unchanged).ShouldBe((0, 1, 0));
        var product = (await ProductsAsync(app)).ShouldHaveSingleItem();
        product.Code.ShouldBe("A100");
        product.Name.ShouldBe("New name");
        product.UnitPrice.ShouldBe(12.5m);
        product.PackageTare.ShouldBe(0.012m);
        product.ShelfLifeDays.ShouldBe(30);
        product.BarcodePrefix.ShouldBe("28");
        product.Ingredients.ShouldBe("Milk");
        product.Barcode.ShouldBe("111");
        product.LotTracking.ShouldBeTrue();
        product.IsActive.ShouldBeTrue();
        (await SavedAsync(app)).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task An_update_that_changes_nothing_is_unchanged_and_an_inactive_product_stays_inactive(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        await SeedAsync(app);
        var id = (await ProductsAsync(app)).Single().Id;
        (await app.SendAsync(HttpMethod.Post, $"/api/products/{id}/deactivate")).Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var savedBefore = (await SavedAsync(app)).Count;

        var file = File(["A100", "Old name", null, 10, null, "111", "Evet", 30]);
        var preview = await PreviewAsync(app, file, update: true);
        preview.Unchanged.ShouldBe(1);
        file.Position = 0;
        var result = await ImportAsync(app, file, update: true);

        (result.Updated, result.Unchanged).ShouldBe((0, 1));
        (await ProductsAsync(app)).ShouldHaveSingleItem().IsActive.ShouldBeFalse();
        (await SavedAsync(app)).Count.ShouldBe(savedBefore);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_duplicate_code_in_the_file_is_an_error_and_invalid_rows_do_not_stop_valid_ones(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);

        var result = await ImportAsync(app, File(
            ["X1", "First", "kg", 1, null, null, null, null],
            ["x1", "Second", "kg", 2, null, null, null, null],
            ["X2", "Bad price", "kg", "abc", null, null, null, null],
            ["X3", "Piece without weight", "adet", 1, null, null, null, null],
            ["X4", "Good", "kg", 4, null, null, null, null]));

        (result.Created, result.Errors).ShouldBe((2, 3));
        result.ErrorRows.Select(r => r.Row).ShouldBe([3, 4, 5]);
        result.ErrorRows[0].Errors!["code"].ShouldBe(["products.ImportDuplicateCode"]);
        result.ErrorRows[1].Errors!["unitPrice"].ShouldBe(["products.InvalidNumber"]);
        result.ErrorRows[2].Errors!["targetWeight"].ShouldBe(["products.PieceNeedsWeight"]);
        (await ProductsAsync(app)).Select(p => p.Code).ShouldBe(["X1", "X4"]);
        (await ProductsAsync(app)).First().Name.ShouldBe("First");
        (await SavedAsync(app)).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_file_over_the_limits_is_rejected_before_anything_is_written(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);

        var bytes = TestWorkbook.Build([Header, ["1", "A", null, null, null, null, null, null]]);
        var ex = await Should.ThrowAsync<ProductImportFileException>(() =>
            app.WithImportAsync(s => s.ImportAsync(new MemoryStream(new byte[6 * 1024 * 1024]), false, Ct)));

        ex.Key.ShouldBe("products.ImportTooLarge");
        ex.StatusCode.ShouldBe(413);
        bytes.Length.ShouldBeLessThan(6 * 1024 * 1024);
        (await ProductsAsync(app)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("en")]
    public void The_template_reads_back_in_both_languages(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);

        using var stream = ProductImportTemplate.Create(culture);
        var file = ProductImportReader.Read(stream, 100);

        file.UnknownColumns.ShouldBeEmpty();
        var row = file.Rows.ShouldHaveSingleItem();
        row.Code.ShouldBe("1001");
        row.Name.ShouldBe(ProductsStrings.Get("ImportExampleName", culture));
        row.SaleUnit.ShouldBe(SaleUnit.Kg);
        row.UnitPrice.ShouldBe("780");
        row.UnitCost.ShouldBe("412.5");
        row.PackageTare.ShouldBe("0.012");
        row.ShelfLifeDays.ShouldBe(180);
        row.TargetWeight.ShouldBe("0.25");
        row.LowerTolerance.ShouldBe("0.005");
        row.UpperTolerance.ShouldBe("0.01");
        row.Barcode.ShouldBe("8690000020011");
        row.Sku.ShouldBe("CSW-1001");
        row.BarcodePrefix.ShouldBe("29");
        row.LotTracking.ShouldBe(true);
        row.Ingredients.ShouldBe(ProductsStrings.Get("ImportExampleIngredients", culture));
        row.ParseErrors.ShouldBeEmpty();
    }

    [Fact]
    public void The_template_header_is_in_the_chosen_language()
    {
        using var stream = ProductImportTemplate.Create(CultureInfo.GetCultureInfo("tr"));
        using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(stream, false);
        document.WorkbookPart.ShouldNotBeNull();
        var text = string.Concat(document.WorkbookPart.WorksheetParts.Single().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Text>().Take(2).Select(t => t.Text));

        text.ShouldBe("PLUÜrün adı");
    }

    private static HttpContent Form(byte[] file, bool? update = null)
    {
        var content = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(part, "file", "products.xlsx");
        if (update is { } flag)
        {
            content.Add(new StringContent(flag ? "true" : "false"), "updateExisting");
        }

        return content;
    }

    private static async Task<(HttpResponseMessage Response, JsonElement Body)> PostAsync(ProductsTestApp app, string url, HttpContent content)
    {
        var response = await app.Client.PostAsync(url, content, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response, string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_endpoints_preview_import_and_serve_the_template(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);
        await SeedAsync(app);
        var bytes = TestWorkbook.Build([Header, ["A100", "Existing", null, null, null, null, null, null], ["B200", "Fresh", "kg", "7,5", null, null, "x", null], ["C300", "", null, null, null, null, null, null]]);

        var (previewResponse, preview) = await PostAsync(app, "/api/products/import/preview", Form(bytes));
        previewResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        preview.GetProperty("new").GetInt32().ShouldBe(1);
        preview.GetProperty("skipped").GetInt32().ShouldBe(1);
        preview.GetProperty("errors").GetInt32().ShouldBe(1);
        preview.GetProperty("rows")[0].GetProperty("status").GetString().ShouldBe("Skip");
        preview.GetProperty("rows")[2].GetProperty("errors").GetProperty("name")[0].GetString().ShouldBe("products.NameRequired");
        (await ProductsAsync(app)).Count.ShouldBe(1);

        var (importResponse, imported) = await PostAsync(app, "/api/products/import", Form(bytes, update: false));
        importResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        imported.GetProperty("created").GetInt32().ShouldBe(1);
        imported.GetProperty("errorRows").GetArrayLength().ShouldBe(1);
        var product = (await ProductsAsync(app)).Single(p => p.Code == "B200");
        (product.UnitPrice, product.LotTracking).ShouldBe((7.5m, true));

        var template = await app.Client.GetAsync("/api/products/import/template", Ct);
        template.StatusCode.ShouldBe(HttpStatusCode.OK);
        template.Content.Headers.ContentType!.MediaType.ShouldBe(ProductImportTemplate.ContentType);
        var file = ProductImportReader.Read(new MemoryStream(await template.Content.ReadAsByteArrayAsync(Ct)), 10);
        file.Rows.ShouldHaveSingleItem().Code.ShouldBe("1001");
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_endpoints_answer_unusable_files_with_a_key(DatabaseProvider provider)
    {
        await using var app = await ProductsTestApp.StartAsync(provider);

        var (notXlsx, body) = await PostAsync(app, "/api/products/import/preview", Form("not a workbook"u8.ToArray()));
        notXlsx.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.GetProperty("code").GetString().ShouldBe("products.ImportNotXlsx");

        var (noFile, noFileBody) = await PostAsync(app, "/api/products/import", new MultipartFormDataContent { { new StringContent("true"), "updateExisting" } });
        noFile.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        noFileBody.GetProperty("code").GetString().ShouldBe("products.ImportNoFile");

        var (tooLarge, largeBody) = await PostAsync(app, "/api/products/import", Form(new byte[6 * 1024 * 1024]));
        tooLarge.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        largeBody.GetProperty("code").GetString().ShouldBe("products.ImportTooLarge");
    }
}
