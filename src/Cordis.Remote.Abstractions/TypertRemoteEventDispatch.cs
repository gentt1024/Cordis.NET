using System.Text.Json;

namespace Cordis.Remote;

/// <summary>One application-selected notification or scoped waterfall sent to the Gateway.</summary>
public abstract record TypertRemoteEventDispatch(string Event);

/// <summary>A projected waterfall request. The application source owns its Context and continuation.</summary>
public sealed record TypertRemoteEventInvocation(
    string Event,
    Context Context,
    string AgentId,
    JsonElement Request,
    CancellationToken CancellationToken,
    Action<TypertRemoteEventOutcome> Resolve,
    Action<Exception> Reject) : TypertRemoteEventDispatch(Event);

/// <summary>A Client result, including absence, or delegation to the next Host listener.</summary>
public abstract record TypertRemoteEventOutcome
{
    private TypertRemoteEventOutcome()
    {
    }

    /// <summary>Continue the Host waterfall.</summary>
    public sealed record Next : TypertRemoteEventOutcome;

    /// <summary>Return the wire value. JsonValueKind.Undefined preserves an absent result.</summary>
    public sealed record Result(JsonElement Value) : TypertRemoteEventOutcome;
}
