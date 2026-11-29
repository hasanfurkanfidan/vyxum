using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Tests.Modules;
using Xunit;

namespace Vyxum.Platform.Tests.Data;

public class ModuleStartOrderTests
{
    [Fact]
    public void The_database_initializer_starts_before_the_background_work_of_any_module()
    {
        var module = new TestModule(
            new ModuleManifest { Id = "worker", Version = new Version(1, 0) },
            (services, _) => services.AddHostedService<ModuleWorker>());
        var services = new ServiceCollection();

        services.AddVyxumPlatform(new ConfigurationBuilder().Build(), [module]);

        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService)).ToList();
        var initializer = hosted.FindIndex(d => d.ImplementationType == typeof(ModuleDatabaseInitializerService));
        var worker = hosted.FindIndex(d => d.ImplementationType == typeof(ModuleWorker));
        initializer.ShouldBeGreaterThanOrEqualTo(0);
        worker.ShouldBeGreaterThanOrEqualTo(0);
        initializer.ShouldBeLessThan(worker, "hosted services start in registration order, and a module worker needs the tables");
    }

    private sealed class ModuleWorker : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }
}
