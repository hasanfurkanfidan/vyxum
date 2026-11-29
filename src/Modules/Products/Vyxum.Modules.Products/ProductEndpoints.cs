using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Modules.Products;

internal static class ProductEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/products");
        var edit = endpoints.MapGroup("/api/products").AddEndpointFilter(RequireEdit);

        group.MapGet("/", async (ProductService products, string? search, bool? includeInactive, CancellationToken ct) =>
            Results.Ok(await products.ListAsync(search, includeInactive ?? false, ct)));

        group.MapGet("/{id:guid}", async (ProductService products, Guid id, CancellationToken ct) =>
            await products.GetAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

        edit.MapPost("/", async (ProductService products, ProductInput input, CancellationToken ct) =>
        {
            var result = await products.CreateAsync(input, ct);
            return result.Succeeded
                ? Results.Created($"/api/products/{result.Product!.Id}", result.Product)
                : ToHttp(result);
        });

        edit.MapPut("/{id:guid}", async (ProductService products, Guid id, ProductInput input, CancellationToken ct) =>
            ToHttp(await products.UpdateAsync(id, input, ct)));

        edit.MapPost("/{id:guid}/deactivate", async (ProductService products, Guid id, CancellationToken ct) =>
            ToHttp(await products.DeactivateAsync(id, ct)));

        edit.MapGet("/import/template", () =>
            Results.File(ProductImportTemplate.Create(CultureInfo.CurrentUICulture), ProductImportTemplate.ContentType, ProductImportTemplate.FileName));

        edit.MapPost("/import/preview", async (HttpRequest request, ProductImportService import, IOptions<ProductImportOptions> options, CancellationToken ct) =>
            await RunImportAsync(request, options.Value, async (file, update) => Results.Ok(await import.PreviewAsync(file, update, ct)), ct));

        edit.MapPost("/import", async (HttpRequest request, ProductImportService import, IOptions<ProductImportOptions> options, CancellationToken ct) =>
            await RunImportAsync(request, options.Value, async (file, update) => Results.Ok(await import.ImportAsync(file, update, ct)), ct));

        edit.MapPost("/{id:guid}/activate", async (ProductService products, Guid id, CancellationToken ct) =>
            ToHttp(await products.ActivateAsync(id, ct)));
    }

    /// <summary>Changes need <c>products.edit</c>; without a users module everybody has it.</summary>
    private static async ValueTask<object?> RequireEdit(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.RequestServices.GetRequiredService<IAuthorization>().IsAllowed(ProductsModule.EditPermission)
            ? await next(context)
            : Results.Json(new { code = ProductsStrings.KeyPrefix + ".NotAllowed" }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Reads the multipart form (<c>file</c>, <c>updateExisting</c>) and runs <paramref name="run"/> on a seekable copy of the file.
    /// A file that cannot be used answers with a coded error. The form is read by hand, so no anti-forgery token is expected; the
    /// request header the whole API requires for changes still applies.
    /// </summary>
    private static async Task<IResult> RunImportAsync(HttpRequest request, ProductImportOptions limits, Func<Stream, bool, Task<IResult>> run, CancellationToken ct)
    {
        static IResult Coded(string key, int status) => Results.Json(new { code = key }, statusCode: status);

        if (!request.HasFormContentType)
        {
            return Coded("products.ImportNoFile", StatusCodes.Status400BadRequest);
        }

        // A little more than the file itself: the form fields and boundaries.
        if (request.ContentLength > limits.MaxFileBytes + 64 * 1024)
        {
            return Coded("products.ImportTooLarge", StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            var form = await request.ReadFormAsync(ct);
            if (form.Files.GetFile("file") is not { Length: > 0 } file)
            {
                return Coded("products.ImportNoFile", StatusCodes.Status400BadRequest);
            }

            if (file.Length > limits.MaxFileBytes)
            {
                return Coded("products.ImportTooLarge", StatusCodes.Status413PayloadTooLarge);
            }

            var update = form["updateExisting"].ToString() is var text && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text is "1" or "on");
            using var copy = new MemoryStream();
            await using (var source = file.OpenReadStream())
            {
                await source.CopyToAsync(copy, ct);
            }

            copy.Position = 0;
            return await run(copy, update);
        }
        catch (ProductImportFileException e)
        {
            return Coded(e.Key, e.StatusCode);
        }
        catch (InvalidDataException)
        {
            return Coded("products.ImportNoFile", StatusCodes.Status400BadRequest);
        }
    }

    private static IResult ToHttp(ProductResult result) =>
        result.NotFound ? Results.NotFound()
        : result.Errors is { } errors ? Results.ValidationProblem(errors.ToDictionary(e => e.Key, e => e.Value))
        : Results.Ok(result.Product);
}
