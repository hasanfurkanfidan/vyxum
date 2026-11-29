using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Vyxum.Platform.Tests.Security;

public sealed class NetworkAccessProvisioningTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vyxum-netaccess-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(true, null, "http://0.0.0.0:5000")]
    [InlineData(false, null, "http://localhost:5000")]
    [InlineData(true, "http://localhost:5100", "http://0.0.0.0:5100")]
    [InlineData(false, "http://0.0.0.0:5100", "http://localhost:5100")]
    [InlineData(true, "garbage", "http://0.0.0.0:5000")]
    public void The_port_is_kept(bool enabled, string? current, string expected) =>
        NetworkAccessProvisioning.BuildUrls(enabled, current).ShouldBe(expected);

    [Theory]
    [InlineData("http://0.0.0.0:5000", true)]
    [InlineData("http://*:5000", true)]
    [InlineData("http://localhost:5000", false)]
    [InlineData("http://localhost:5000;http://+:5001", true)]
    [InlineData(null, false)]
    public void Open_to_the_network_is_recognised(string? urls, bool expected) =>
        NetworkAccessProvisioning.IsOpenToNetwork(urls).ShouldBe(expected);

    [Fact]
    public void The_choice_is_written_to_vyxum_json_and_the_agent_address_is_untouched()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "vyxum.json"), "{\"Urls\":\"http://localhost:5000\",\"Vyxum\":{\"Agent\":{\"ServerUrl\":\"http://localhost:5000\"}}}");
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Vyxum:DataDirectory"] = _folder });
        var file = VyxumSettingsFile.AddTo(configuration);

        NetworkAccessProvisioning.Apply(file, configuration, enabled: true).ShouldBe("http://0.0.0.0:5000");

        var written = File.ReadAllText(Path.Combine(_folder, "vyxum.json"));
        written.ShouldContain("http://0.0.0.0:5000");
        written.ShouldContain("\"ServerUrl\": \"http://localhost:5000\"");
    }
}
