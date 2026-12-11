using Cordis.Scoping;

namespace Cordis.Remote;

/// <summary>A Host-admitted caller identity and its owned registration scope.</summary>
public sealed class TypertPeer : IAsyncDisposable
{
    private readonly Scope scope;

    /// <summary>Create a Peer inside the owner's execution domain. Wire data cannot select these options.</summary>
    public TypertPeer(Context owner, TypertPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Principal);
        if (!Enum.IsDefined(options.Interactions))
            throw new ArgumentOutOfRangeException(nameof(options));
        Principal = options.Principal;
        Interactions = options.Interactions;
        scope = Scope.Create(owner, this);
        Context = scope.Context;
        var lifetime = new CancellationTokenSource();
        CancellationToken = lifetime.Token;
        Context.Effect(
            () => (Action)(() =>
            {
                try
                {
                    lifetime.Cancel();
                }
                finally
                {
                    lifetime.Dispose();
                }
            }),
            "Typert Peer lifetime");
    }

    /// <summary>The immutable caller identity fixed by the Host at creation.</summary>
    public TypertPrincipal Principal
    {
        get;
    }

    /// <summary>Forwarded-event capacity; it does not grant business permissions.</summary>
    public TypertPeerInteractions Interactions
    {
        get;
    }

    /// <summary>Cancelled when this Peer scope ends, including owner withdrawal.</summary>
    public CancellationToken CancellationToken
    {
        get;
    }

    /// <summary>Opaque identity stable across this Connection's requests and physical sockets.</summary>
    public string Id
    {
        get;
    } = Guid.NewGuid().ToString();

    /// <summary>The child scope for Peer-owned registrations. Borrowers do not own this Context.</summary>
    public Context Context
    {
        get;
    }

    /// <summary>Release this scope and await its cleanup. Repeated disposal does not repeat cleanup.</summary>
    public ValueTask DisposeAsync() => scope.DisposeAsync();
}
