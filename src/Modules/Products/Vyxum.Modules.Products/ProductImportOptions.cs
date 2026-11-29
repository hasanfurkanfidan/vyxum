namespace Vyxum.Modules.Products;

/// <summary>Limits of the Excel product import, bound from <c>Vyxum:Products:Import</c>.</summary>
public sealed class ProductImportOptions
{
    /// <summary>Configuration section.</summary>
    public const string SectionName = "Vyxum:Products:Import";

    /// <summary>Largest accepted file in bytes. Default 5 MB.</summary>
    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Most data rows (rows below the header, empty rows not counted) one file may hold. Default 5000.</summary>
    public int MaxRows { get; set; } = 5000;
}
