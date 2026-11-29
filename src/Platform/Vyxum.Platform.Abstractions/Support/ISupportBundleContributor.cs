namespace Vyxum.Platform.Abstractions;

/// <summary>
/// Lets a module add diagnostics to the support bundle (Settings > About). Register an implementation with
/// <c>services.AddSingleton&lt;ISupportBundleContributor, MyContributor&gt;()</c>; the platform finds it without knowing
/// the module. Entries land in <c>modules/&lt;Name&gt;/</c> of the zip. Write no customer business data (no records, no
/// product lists): counts and settings only. Secrets are masked by the platform (values under keys such as password,
/// secret, key or token), but do not rely on that: leave secrets out.
/// </summary>
public interface ISupportBundleContributor
{
    /// <summary>
    /// The folder name of the module's entries: lowercase letters, digits and hyphens (for example <c>labels</c>);
    /// other characters are replaced.
    /// </summary>
    string Name { get; }

    /// <summary>Writes the module's entries. A failure is noted in the bundle and does not stop the bundle.</summary>
    Task WriteAsync(ISupportBundleWriter writer, CancellationToken cancellationToken);
}

/// <summary>Where a contributor writes its entries.</summary>
public interface ISupportBundleWriter
{
    /// <summary>Adds a text entry (UTF-8). <paramref name="fileName"/> is a plain file name without folders.</summary>
    Task AddTextAsync(string fileName, string text, CancellationToken cancellationToken = default);

    /// <summary>Adds <paramref name="value"/> as an indented JSON entry. <paramref name="fileName"/> is a plain file name without folders.</summary>
    Task AddJsonAsync(string fileName, object value, CancellationToken cancellationToken = default);
}
