using System.Net;
using Microsoft.AspNetCore.Http;
using Shouldly;
using Xunit;

namespace Vyxum.Platform.Tests.Devices;

/// <summary>"Local" must hold for the server's own browser and never for another machine when the server listens on all interfaces.</summary>
public class LocalCallerTests
{
    private static bool IsLocal(string? remote, string? local)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        context.Connection.LocalIpAddress = local is null ? null : IPAddress.Parse(local);
        return AgentConnectionGate.IsLocal(context.Connection);
    }

    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("::1", "::1")]
    [InlineData("::ffff:127.0.0.1", "::ffff:192.168.1.10")]
    [InlineData("192.168.1.10", "192.168.1.10")]
    [InlineData("::ffff:192.168.1.10", "192.168.1.10")]
    [InlineData(null, null)]
    public void The_server_itself_is_local(string? remote, string? local) => IsLocal(remote, local).ShouldBeTrue();

    [Theory]
    [InlineData("192.168.1.50", "192.168.1.10")]
    [InlineData("192.168.1.50", "0.0.0.0")]
    [InlineData("10.0.0.7", null)]
    [InlineData("::ffff:192.168.1.50", "192.168.1.10")]
    [InlineData("fe80::1234", "fe80::1")]
    public void Another_machine_is_not_local(string remote, string? local) => IsLocal(remote, local).ShouldBeFalse();
}
