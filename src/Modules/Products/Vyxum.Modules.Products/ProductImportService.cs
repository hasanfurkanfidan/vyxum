using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Vyxum.Modules.Products;

/// <summary>What an import does with one row.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ProductImportStatus>))]
public enum ProductImportStatus
{
    /// <summary>A new product is made.</summary>
    New,

    /// <summary>The existing product changes.</summary>
    Update,

    /// <summary>The existing product already has these values.</summary>
    Unchanged,

    /// <summary>The product exists and updating was not chosen.</summary>
    Skip,

    /// <summary>The row has errors and is left out.</summary>
    Error,
}

/// <summary>One row of the preview or of the result.</summary>
/// <param name="Row">The row number in Excel.</param>
/// <param name="Code">PLU code as written in the file.</param>
/// <param name="Name">Product name as written in the file.</param>
/// <param name="Status">What happens with the row.</param>
/// <param name="Errors">Field name to resx keys; null unless <paramref name="Status"/> is <see cref="ProductImportStatus.Error"/>.</param>
public sealed record ProductImportRowResult(int Row, string? Code, string? Name, ProductImportStatus Status, IReadOnlyDictionary<string, string[]>? Errors);

/// <summary>What an import would do. Nothing is written.</summary>
/// <param name="New">Rows that make a product.</param>
/// <param name="Update">Rows that change a product.</param>
/// <param name="Unchanged">Rows of products that already have these values.</param>
/// <param name="Skipped">Rows of existing products left alone.</param>
/// <param name="Errors">Rows with errors.</param>
/// <param name="UnknownColumns">Header texts of the file that were ignored.</param>
/// <param name="Rows">Every data row in file order.</param>
public sealed record ProductImportPreview(
    int New,
    int Update,
    int Unchanged,
    int Skipped,
    int Errors,
    IReadOnlyList<string> UnknownColumns,
    IReadOnlyList<ProductImportRowResult> Rows);

/// <summary>What an import did.</summary>
/// <param name="Created">Products made.</param>
/// <param name="Updated">Products changed.</param>
/// <param name="Unchanged">Rows of products that already had these values.</param>
/// <param name="Skipped">Rows of existing products left alone.</param>
/// <param name="Errors">Rows with errors, left out.</param>
/// <param name="UnknownColumns">Header texts of the file that were ignored.</param>
/// <param name="ErrorRows">The rows with errors.</param>
public sealed record ProductImportResult(
    int Created,
    int Updated,
    int Unchanged,
    int Skipped,
    int Errors,
    IReadOnlyList<string> UnknownColumns,
    IReadOnlyList<ProductImportRowResult> ErrorRows);

/// <summary>
/// Imports product cards from an Excel file. Validation is the same as for a single product (<see cref="ProductService"/>).
/// The service keeps no state: the preview and the import both read the file again.
/// </summary>
public sealed class ProductImportService(ProductsDbContext db, IOptions<ProductImportOptions> options)
{
    private sealed record Planned(ProductImportRowResult Result, ProductService.Values? Values, Product? Product);

    /// <summary>Reads the file and says what an import would do, without writing anything.</summary>
    public async Task<ProductImportPreview> PreviewAsync(Stream file, bool updateExisting, CancellationToken cancellationToken = default)
    {
        var (parsed, planned) = await PlanAsync(file, updateExisting, track: false, cancellationToken);
        var rows = planned.Select(p => p.Result).ToList();
        int Count(ProductImportStatus status) => rows.Count(r => r.Status == status);
        return new ProductImportPreview(
            Count(ProductImportStatus.New), Count(ProductImportStatus.Update), Count(ProductImportStatus.Unchanged),
            Count(ProductImportStatus.Skip), Count(ProductImportStatus.Error), parsed.UnknownColumns, rows);
    }

    /// <summary>
    /// Imports every row that is new or (with <paramref name="updateExisting"/>) changes a product, in one transaction, and publishes
    /// <see cref="ProductSaved"/> for each. Rows with errors are left out; the others are still imported. Nothing is deleted and
    /// <c>IsActive</c> never changes.
    /// </summary>
    public async Task<ProductImportResult> ImportAsync(Stream file, bool updateExisting, CancellationToken cancellationToken = default)
    {
        var (parsed, planned) = await PlanAsync(file, updateExisting, track: true, cancellationToken);
        var now = DateTime.UtcNow;
        var created = 0;
        var updated = 0;
        foreach (var item in planned)
        {
            switch (item.Result.Status)
            {
                case ProductImportStatus.New:
                    var product = new Product { Id = Guid.NewGuid(), Code = item.Values!.Code, Name = item.Values.Name, IsActive = true, CreatedAtUtc = now };
                    ProductService.Apply(product, item.Values, now);
                    db.Products.Add(product);
                    db.Publish(ProductService.ToSaved(product));
                    created++;
                    break;
                case ProductImportStatus.Update:
                    ProductService.Apply(item.Product!, item.Values!, now);
                    db.Publish(ProductService.ToSaved(item.Product!));
                    updated++;
                    break;
            }
        }

        if (created + updated > 0)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Probably another request took one of the codes in the meantime; nothing was saved.
                db.ChangeTracker.Clear();
                throw new ProductImportFileException("products.ImportConflict", StatusCodes.Conflict);
            }
        }

        var results = planned.Select(p => p.Result).ToList();
        int Count(ProductImportStatus status) => results.Count(r => r.Status == status);
        return new ProductImportResult(
            created, updated, Count(ProductImportStatus.Unchanged), Count(ProductImportStatus.Skip), Count(ProductImportStatus.Error),
            parsed.UnknownColumns, [.. results.Where(r => r.Status == ProductImportStatus.Error)]);
    }

    private async Task<(ProductImportFile Parsed, List<Planned> Planned)> PlanAsync(Stream file, bool updateExisting, bool track, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var limits = options.Value;
        if (file.CanSeek && file.Length > limits.MaxFileBytes)
        {
            throw new ProductImportFileException("products.ImportTooLarge", StatusCodes.TooLarge);
        }

        var parsed = ProductImportReader.Read(file, limits.MaxRows);

        // Codes are compared ignoring case on every provider, like ProductService does.
        IQueryable<Product> query = track ? db.Products : db.Products.AsNoTracking();
        var existing = new Dictionary<string, Product>(StringComparer.Ordinal);
        foreach (var product in await query.ToListAsync(cancellationToken))
        {
            existing.TryAdd(product.Code.ToLowerInvariant(), product);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var planned = new List<Planned>(parsed.Rows.Count);
        foreach (var row in parsed.Rows)
        {
            planned.Add(PlanRow(row, existing, seen, updateExisting));
        }

        return (parsed, planned);
    }

    private static Planned PlanRow(ProductImportRow row, Dictionary<string, Product> existing, HashSet<string> seen, bool updateExisting)
    {
        var errors = new Dictionary<string, string[]>(row.ParseErrors);
        Planned Fail() => new(new ProductImportRowResult(row.RowNumber, row.Code, row.Name, ProductImportStatus.Error, errors), null, null);

        var code = row.Code?.Trim() ?? string.Empty;
        var key = code.ToLowerInvariant();
        if (code.Length > 0 && !seen.Add(key))
        {
            errors["code"] = ["products.ImportDuplicateCode"];
            return Fail();
        }

        existing.TryGetValue(key, out var current);
        if (current is not null && !updateExisting)
        {
            // Left alone, so its other cells are not checked.
            return new Planned(new ProductImportRowResult(row.RowNumber, row.Code, row.Name, ProductImportStatus.Skip, null), null, null);
        }

        var input = current is null ? NewInput(row) : MergedInput(current, row);
        var values = ProductService.Validate(input, errors);
        if (values is null || errors.Count > 0)
        {
            return Fail();
        }

        if (current is null)
        {
            return new Planned(new ProductImportRowResult(row.RowNumber, row.Code, row.Name, ProductImportStatus.New, null), values, null);
        }

        var status = Matches(current, values) ? ProductImportStatus.Unchanged : ProductImportStatus.Update;
        return new Planned(new ProductImportRowResult(row.RowNumber, row.Code, row.Name, status, null), values, current);
    }

    private static ProductInput NewInput(ProductImportRow row) => new(
        row.Code, row.Name, row.UnitPrice, row.PackageTare, row.ShelfLifeDays, row.BarcodePrefix, row.Ingredients,
        row.TargetWeight, row.LowerTolerance, row.UpperTolerance, row.SaleUnit, row.UnitCost, row.Barcode, row.LotTracking, row.Sku);

    /// <summary>The existing product's values, overridden by the cells that are not empty. The code stays as saved.</summary>
    private static ProductInput MergedInput(Product p, ProductImportRow row) => new(
        p.Code,
        row.Name ?? p.Name,
        row.UnitPrice ?? ProductService.Format(p.UnitPrice),
        row.PackageTare ?? ProductService.Format(p.PackageTare),
        row.ShelfLifeDays ?? p.ShelfLifeDays,
        row.BarcodePrefix ?? p.BarcodePrefix,
        row.Ingredients ?? p.Ingredients,
        row.TargetWeight ?? ProductService.Format(p.TargetWeight),
        row.LowerTolerance ?? ProductService.Format(p.LowerTolerance),
        row.UpperTolerance ?? ProductService.Format(p.UpperTolerance),
        row.SaleUnit ?? p.SaleUnit,
        row.UnitCost ?? ProductService.Format(p.UnitCost),
        row.Barcode ?? p.Barcode,
        row.LotTracking ?? p.LotTracking,
        row.Sku ?? p.Sku);

    private static bool Matches(Product p, ProductService.Values v) =>
        p.Name == v.Name && p.UnitPrice == v.UnitPrice && p.PackageTare == v.PackageTare && p.ShelfLifeDays == v.ShelfLifeDays
        && p.BarcodePrefix == v.BarcodePrefix && p.Ingredients == v.Ingredients && p.TargetWeight == v.TargetWeight
        && p.LowerTolerance == v.LowerTolerance && p.UpperTolerance == v.UpperTolerance && p.SaleUnit == v.SaleUnit
        && p.UnitCost == v.UnitCost && p.Barcode == v.Barcode && p.LotTracking == v.LotTracking && p.Sku == v.Sku;

    private static class StatusCodes
    {
        public const int Conflict = 409;
        public const int TooLarge = 413;
    }
}
