namespace Vyxum.Modules.Products;

/// <summary>The whole import file is unusable. <see cref="Key"/> is the resx key (with module prefix) the UI translates.</summary>
public sealed class ProductImportFileException(string key, int statusCode = 400) : Exception($"Product import file rejected: {key}")
{
    /// <summary>Resx key with module prefix, e.g. <c>products.ImportNotXlsx</c>.</summary>
    public string Key { get; } = key;

    /// <summary>HTTP status the endpoint answers with.</summary>
    public int StatusCode { get; } = statusCode;
}
