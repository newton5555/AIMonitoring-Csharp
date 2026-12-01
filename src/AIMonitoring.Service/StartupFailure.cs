using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;

namespace AIMonitoring.Service;

/// <summary>Classify startup errors without logging arbitrary exception text or secrets.</summary>
public static class StartupFailure
{
    public static bool IsAddressInUse(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error is AddressInUseException ||
            error is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
            return true;
        if (error is AggregateException aggregate)
            return aggregate.InnerExceptions.Any(IsAddressInUse);
        return error.InnerException is { } inner && IsAddressInUse(inner);
    }
}
