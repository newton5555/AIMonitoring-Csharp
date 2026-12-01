using AIMonitoring.Service;
using Microsoft.AspNetCore.Connections;
using System.Net.Sockets;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class StartupFailureTests
{
    [Fact]
    public void WrappedBindFailureIsDistinguishedFromOtherIoFailures()
    {
        var bind = new IOException("wrapped", new AddressInUseException("occupied"));
        Assert.True(StartupFailure.IsAddressInUse(bind));
        Assert.True(StartupFailure.IsAddressInUse(new AggregateException(new IOException(), bind)));
        Assert.True(StartupFailure.IsAddressInUse(new SocketException((int)SocketError.AddressAlreadyInUse)));
        Assert.False(StartupFailure.IsAddressInUse(new IOException("unrelated")));
        Assert.False(StartupFailure.IsAddressInUse(new IOException("wrapped", new SocketException((int)SocketError.AccessDenied))));
    }
}
