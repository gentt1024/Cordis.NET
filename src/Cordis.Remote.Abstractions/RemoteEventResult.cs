using Cordis.Scoping;
using System.Text.Json;

namespace Cordis.Remote;

/// <summary>A typed waterfall result, retaining the continuation marker separately from every business value.</summary>
public readonly struct RemoteEventResult<T>
{
    private readonly T? value;

    private RemoteEventResult(T value)
    {
        this.value = value;
        HasValue = true;
    }

    /// <summary>Whether this listener answered, including a null or RemoteOptional.Undefined answer.</summary>
    public bool HasValue
    {
        get;
    }

    /// <summary>The listener's answer.</summary>
    public T Value =>
        HasValue ? value! : throw new InvalidOperationException("The waterfall continued without an answer.");

    /// <summary>Return a business value without changing its presence or null semantics.</summary>
    public static implicit operator RemoteEventResult<T>(T value) => new(value);
}

/// <summary>Registers an event listener in the caller's Cordis context.</summary>
public interface ITypertEventSubscriptions
{
    /// <summary>Subscribe to the named event for the lifetime of the caller.</summary>
    EffectHandle On(Context caller, string eventName, CordisEventHandler listener);
}

/// <summary>Typed listener plumbing emitted from the common event declaration.</summary>
public static class TypertEventListeners
{
    /// <summary>Register a typed scoped listener using the current reverse Context adapter.</summary>
    public static EffectHandle On<TRequest, TResult>(
        ITypertEventSubscriptions client,
        Context owner,
        string name,
        TypertCodec requestCodec,
        TypertCodec resultCodec,
        Func<Context, TRequest, Func<Task<RemoteEventResult<TResult>>>, CancellationToken,
            Task<RemoteEventResult<TResult>>> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        return client.On(owner, name, (evt, args) => Invoke(evt, (TypertRemoteEventRequest)args[0]!));

        async Task<object?> Invoke(EventContext evt, TypertRemoteEventRequest request)
        {
            var result = await listener(
                request.Agent,
                (TRequest)requestCodec.DecodeOutput(request.Data)!,
                Next,
                request.CancellationToken);
            return result.HasValue ? resultCodec.EncodeInput(result.Value) : NextMarker;

            async Task<RemoteEventResult<TResult>> Next()
            {
                var raw = await AwaitAsync(evt.Next());
                return ReferenceEquals(raw, NextMarker)
                    ? default(RemoteEventResult<TResult>)
                    : (TResult)resultCodec.DecodeOutput(raw is JsonElement json ? json : default)!;
            }
        }
    }

    internal static readonly object NextMarker = new();

    /// <summary>Bind a selected scoped declaration to the Host's subject projection.</summary>
    public static TypertRemoteEventDefinition Waterfall<TSubject, TRequest, TResult>(
        string name,
        TypertCodec request,
        TypertCodec result,
        Func<TSubject, TypertRemoteEventTarget> project)
        where TSubject : class
    {
        ArgumentNullException.ThrowIfNull(project);
        return new(name, [])
        {
            Request = request,
            Result = result,
            Subscribe = (owner, eventName, publish) => owner.On(
                eventName,
                (evt, args) => Invoke(eventName, evt, args, publish))
        };

        async Task<object?> Invoke(
            string eventName,
            EventContext evt,
            object?[] args,
            Action<TypertRemoteEventDispatch> publish)
        {
            var key = Scope.CarrierKeyOf(evt.Receiver);
            if (key is null)
                return await AwaitAsync(evt.Next());
            if (args.Length != 1 ||
                args[0] is not ValueTuple<TSubject, TRequest, CancellationToken> invocation ||
                !ReferenceEquals(key, invocation.Item1))
                throw new InvalidOperationException("A scoped event payload must carry its routing subject.");
            var target = project(invocation.Item1);
            var payload = request.Encode(invocation.Item2);
            ValidateRequest(payload);
            var completion =
                new TaskCompletionSource<TypertRemoteEventOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            publish(
                new TypertRemoteEventInvocation(
                    eventName,
                    target.Context,
                    target.AgentId,
                    payload,
                    invocation.Item3,
                    value => completion.TrySetResult(value),
                    error => completion.TrySetException(error)));
            return await completion.Task is TypertRemoteEventOutcome.Result answer
                ? result.Decode(answer.Value)
                : await AwaitAsync(evt.Next());
        }
    }

    /// <summary>Await an event result through the existing Cordis waterfall dispatcher.</summary>
    public static async Task<T> AwaitResult<T>(object? value) => (T)(await AwaitAsync(value))!;

    internal static async Task<object?> AwaitAsync(object? value) => value switch
    {
        Task<object?> task => await task,
        ValueTask<object?> task => await task,
        _ => value
    };

    internal static void ValidateRequest(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object || request.TryGetProperty("agent", out _) ||
            request.TryGetProperty("signal", out _))
            throw new JsonException("Remote event request must contain only projected JSON fields.");
        TypertCodec.ValidateUplinkItem(request);
    }
}
