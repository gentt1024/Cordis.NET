using Cordis.Scoping;
using System.Text.Json;

namespace Cordis.Remote;

/// <summary>A Host-owned Peer bound to a Gateway. Admitted requests and sockets borrow this connection.</summary>
public sealed class TypertHostConnection : IAsyncDisposable
{
    private readonly TypertGateway gateway;

    /// <summary>Create a connection for an explicitly Host-admitted identity and interaction capacity.</summary>
    public TypertHostConnection(Context owner, TypertGateway gateway, TypertPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(owner);
        this.gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        Peer = new(owner, options);
    }

    /// <summary>The explicitly admitted Peer, shared by requests and sockets.</summary>
    public TypertPeer Peer
    {
        get;
    }

    /// <summary>Dispatch a request as this Connection's Peer.</summary>
    public Task<TypertRemoteResult> InvokeAsync(
        string endpoint,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        return gateway.InvokeAsync(endpoint, arguments, Peer, cancellationToken);
    }

    /// <summary>Dispatch a logical stream as this Connection's Peer.</summary>
    public IAsyncEnumerable<TypertRemoteResult> StreamAsync(
        string endpoint,
        JsonElement arguments,
        CancellationToken cancellationToken = default,
        IAsyncEnumerable<JsonElement>? uplink = null)
    {
        return gateway.StreamAsync(endpoint, arguments, Peer, cancellationToken, uplink);
    }

    /// <summary>Release the Peer scope and its registrations. Borrowed Gateway and root remain owned by their providers.</summary>
    public ValueTask DisposeAsync() => Peer.DisposeAsync();
}
