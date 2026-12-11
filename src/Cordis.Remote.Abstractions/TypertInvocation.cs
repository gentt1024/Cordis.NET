using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cordis.Remote;

/// <summary>Direct, generated invocation of a current service instance.</summary>
public delegate Task<object?> TypertUnaryInvoker(
    object service,
    IReadOnlyList<object?> arguments,
    CancellationToken cancellationToken);

/// <summary>Direct, generated iteration of a current service instance.</summary>
public delegate IAsyncEnumerable<object?> TypertStreamInvoker(
    object service,
    IReadOnlyList<object?> arguments,
    CancellationToken cancellationToken);

/// <summary>Visible Service-to-Gateway binding, independent of its generated descriptors.</summary>
public sealed record TypertRemoteBinding(
    string Service,
    string Namespace,
    IReadOnlyDictionary<string, TypertUnaryInvoker> Methods,
    IReadOnlyDictionary<string, TypertStreamInvoker> Streams);

/// <summary>A service explicitly exporting generated Remote methods.</summary>
public interface ITypertRemoteService
{
    /// <summary>Gets the service's explicit native binding.</summary>
    TypertRemoteBinding TypertRemote
    {
        get;
    }
}

/// <summary>Invocation information scoped to one asynchronous native method call.</summary>
public sealed record TypertInvocation(Context Context, string Endpoint, CancellationToken CancellationToken)
{
    internal TypertUplinkReader? Input
    {
        get;
        init;
    }

    /// <summary>Take this stream's single typed uplink consumer. Generated bindings supply it to the marked author parameter.</summary>
    public IAsyncEnumerable<T> ReadUplink<T>() =>
        (Input ?? throw new InvalidOperationException("This invocation has no stream input.")).Take<T>();

    /// <summary>The Peer supplied by the caller for this invocation.</summary>
    public TypertPeer? Peer
    {
        get;
        init;
    }

    private static readonly AsyncLocal<TypertInvocation?> CurrentCall = new();

    /// <summary>Gets the current call. Native methods use this instead of JavaScript's rebound this.ctx.</summary>
    public static TypertInvocation? Current => CurrentCall.Value;

    internal static IDisposable Enter(TypertInvocation invocation)
    {
        var previous = CurrentCall.Value;
        CurrentCall.Value = invocation;
        return new CallScope(previous);
    }

    private sealed class CallScope(TypertInvocation? previous) : IDisposable
    {
        public void Dispose() => CurrentCall.Value = previous;
    }
}

/// <summary>Remote error code, message and JSON details available to carriers.</summary>
public sealed record TypertRemoteFailure(string Code, string Message, JsonElement? Details)
{
    /// <summary>
    /// The exception caught by the local Gateway. Direct CLR calls return it in the failure envelope
    /// where the upstream JavaScript Gateway would throw. Wire responses contain only the Remote fields.
    /// </summary>
    [JsonIgnore]
    public Exception? Cause
    {
        get;
        internal init;
    }
}

/// <summary>The native carrier's success or error envelope.</summary>
public sealed record TypertRemoteResult(bool Ok, JsonElement? Value, TypertRemoteFailure? Error)
{
    /// <summary>Typed bytes extracted from a successful unary result, relative to its value.</summary>
    public IReadOnlyList<TypertBinaryAttachment> Attachments
    {
        get;
        init;
    } = [];

    /// <summary>Create a successful encoded result.</summary>
    public static TypertRemoteResult Success(JsonElement value) => new(
        true,
        value.ValueKind == JsonValueKind.Undefined ? null : value,
        null);

    /// <summary>Create an encoded failure preserving a Remote owner's code and JSON details.</summary>
    public static TypertRemoteResult Failure(Exception error)
    {
        var remote = error as RemoteError;
        return new(
            false,
            null,
            new(remote?.Code ?? "gateway/internal", error.Message, remote?.Details)
            {
                Cause = error
            });
    }
}
