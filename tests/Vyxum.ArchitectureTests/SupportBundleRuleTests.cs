using System.Reflection;
using Shouldly;
using Vyxum.Platform;
using Vyxum.Platform.Abstractions;
using Xunit;

namespace Vyxum.ArchitectureTests;

/// <summary>Modules add support diagnostics through the abstraction only; the platform knows no module's contributor.</summary>
public class SupportBundleRuleTests
{
    private static readonly Assembly Abstractions = typeof(IModule).Assembly;
    private static readonly Assembly Platform = typeof(ModuleCatalog).Assembly;

    [Fact]
    public void The_contributor_contract_lives_in_the_abstractions_assembly()
    {
        typeof(ISupportBundleContributor).Assembly.ShouldBe(Abstractions);
        typeof(ISupportBundleWriter).Assembly.ShouldBe(Abstractions);
    }

    [Fact]
    public void The_platform_implements_no_contributor_and_so_knows_no_module_diagnostics()
    {
        Platform.GetTypes().Where(t => !t.IsInterface && typeof(ISupportBundleContributor).IsAssignableFrom(t)).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_support_classes_reference_the_contributor_contract_in_the_platform()
    {
        var users = Platform.GetTypes()
            .Where(t => t.Namespace == "Vyxum.Platform" && !t.Name.StartsWith("Support", StringComparison.Ordinal) && !t.Name.StartsWith('<'))
            .Where(t => t.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .OfType<MethodBase>()
                .SelectMany(m => m.GetParameters().Select(p => p.ParameterType))
                .Any(p => p == typeof(ISupportBundleContributor) || p == typeof(IEnumerable<ISupportBundleContributor>)))
            .Select(t => t.Name)
            .ToList();
        users.ShouldBeEmpty();
    }
}
