using System.Globalization;
using System.Text;

namespace Vyxum.Modules.Products;

/// <summary>The columns of the Excel product import. The template writer and the reader both use this list, so they agree.</summary>
internal static class ProductImportColumns
{
    /// <summary>One column: the request field it fills, the resx key of its template header, and further accepted header names.</summary>
    internal sealed record Column(string Field, string HeaderKey, bool Required, string[] ExistingKeys, string[] Aliases);

    internal static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr");
    internal static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>All columns in template order.</summary>
    internal static readonly IReadOnlyList<Column> All =
    [
        new("code", "ImportColumnCode", true, ["Code"], ["PLU", "Kod", "Code", "Urun kodu", "Product code", "Stok kodu"]),
        new("name", "ImportColumnName", true, ["Name", "Product"], ["Urun", "Ad", "Name", "Product", "Stok adi"]),
        new("saleUnit", "ImportColumnSaleUnit", false, ["SaleUnit"], ["Birim", "Unit", "Sale unit"]),
        new("unitPrice", "ImportColumnUnitPrice", false, ["UnitPricePerKg"], ["Fiyat", "Price", "Birim fiyat", "Unit price"]),
        new("unitCost", "ImportColumnUnitCost", false, ["UnitCostPerKg"], ["Maliyet", "Cost", "Birim maliyet", "Unit cost"]),
        new("packageTare", "ImportColumnPackageTare", false, ["PackageTare"], ["Dara", "Tare", "Ambalaj darasi", "Package tare"]),
        new("shelfLifeDays", "ImportColumnShelfLifeDays", false, ["ShelfLife"], ["Raf omru", "Shelf life", "Raf omru gun"]),
        new("targetWeight", "ImportColumnTargetWeight", false, ["TargetWeight"], ["Hedef", "Target", "Hedef agirlik", "Target weight"]),
        new("lowerTolerance", "ImportColumnLowerTolerance", false, ["LowerTolerance"], ["Alt tolerans", "Lower tolerance"]),
        new("upperTolerance", "ImportColumnUpperTolerance", false, ["UpperTolerance"], ["Ust tolerans", "Upper tolerance"]),
        new("barcode", "ImportColumnBarcode", false, ["Barcode"], ["Barkod", "Barcode", "EAN"]),
        new("sku", "ImportColumnSku", false, ["Sku"], ["SKU", "Stok kodu (SKU)", "Stock code (SKU)", "Stock code"]),
        new("barcodePrefix", "ImportColumnBarcodePrefix", false, ["BarcodePrefix"], ["Barkod oneki", "Barcode prefix", "Prefix"]),
        new("lotTracking", "ImportColumnLotTracking", false, ["LotTracking"], ["Parti", "Lot", "Lot tracking", "Parti takibi"]),
        new("ingredients", "ImportColumnIngredients", false, ["Ingredients"], ["Icindekiler", "Ingredients", "Contents"]),
    ];

    /// <summary>Normalized header text to column, built from the resx files in both languages plus the aliases.</summary>
    internal static readonly IReadOnlyDictionary<string, Column> ByHeader = BuildLookup();

    /// <summary>
    /// Lowercase letters and digits only, with Turkish letters folded to ASCII, so "Hedef Ağırlık (kg)", "HEDEF AĞIRLIK" and
    /// "hedef agirlik kg" all give the same text.
    /// </summary>
    internal static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            var c = raw switch
            {
                'ı' or 'İ' or 'I' => 'i',
                'ş' or 'Ş' => 's',
                'ç' or 'Ç' => 'c',
                'ğ' or 'Ğ' => 'g',
                'ö' or 'Ö' => 'o',
                'ü' or 'Ü' => 'u',
                _ => char.ToLowerInvariant(raw),
            };
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static Dictionary<string, Column> BuildLookup()
    {
        var lookup = new Dictionary<string, Column>(StringComparer.Ordinal);
        void Add(string? text, Column column)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            lookup.TryAdd(Normalize(text), column);
            // The same text without a bracketed part, so "Hedef ağırlık (kg)" also matches "Hedef ağırlık".
            var open = text.IndexOf('(', StringComparison.Ordinal);
            if (open > 0)
            {
                lookup.TryAdd(Normalize(text[..open]), column);
            }
        }

        foreach (var column in All)
        {
            foreach (var culture in new[] { Turkish, English })
            {
                Add(ProductsStrings.Get(column.HeaderKey, culture), column);
                foreach (var key in column.ExistingKeys)
                {
                    Add(ProductsStrings.Get(key, culture), column);
                }
            }

            foreach (var alias in column.Aliases)
            {
                Add(alias, column);
            }
        }

        return lookup;
    }
}
