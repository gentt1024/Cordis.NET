using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cordis.Composition;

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

/// <summary>Carrier-independent Remote dispatch over live Cordis services and generated Typert contracts.</summary>
/// <remarks>
/// Preparation validates ordinary JSON and authorizes resources before resolving Context and admitting the Service.
/// It then starts all lookup resolvers and returns the first
/// observed resolution failure without cancelling other started resolvers; their late failures remain observed.
/// Pending resolvers can retain their provider until they settle, including after a failed request has returned.
/// </remarks>
public sealed partial class TypertGateway(Context caller, TypertRegistry registry)
{
    /// <summary>Invoke as the explicit Host-created Peer, checking admission before argument preparation.</summary>
    public Task<TypertRemoteResult> InvokeAsync(
        string endpoint,
        JsonElement arguments,
        TypertPeer peer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(peer);
        return InvokeCoreAsync(endpoint, arguments, cancellationToken, peer);
    }

    private async Task<TypertRemoteResult> InvokeCoreAsync(
        string endpoint,
        JsonElement arguments,
        CancellationToken cancellationToken,
        TypertPeer peer)
    {
        TypertRemoteResult? result = null;
        try
        {
            await RunCallAsync(async _ =>
            {
                AdmitPeer(peer, endpoint);
                if (endpoint == TypertEventProtocol.Result)
                {
                    await ReceiveRemoteEventResultAsync(arguments, peer);
                    result = TypertRemoteResult.Success(default);
                    return;
                }

                var prepared = await PrepareAsync(endpoint, arguments, peer, cancellationToken);
                if (prepared.Descriptor.IsStream)
                    throw Fault("gateway/signature-invalid", endpoint, "A stream method requires the stream carrier.");
                if (!prepared.Binding.Methods.TryGetValue(prepared.Descriptor.Method, out var invoke))
                    throw Fault(
                        "gateway/method-unavailable",
                        endpoint,
                        "The active binding has no method for this descriptor.");
                object? value;
                using (TypertInvocation.Enter(
                           new(prepared.Receiver, endpoint, cancellationToken)
                           {
                               Peer = peer
                           }))
                {
                    try
                    {
                        value = await invoke(prepared.Service, prepared.Arguments, cancellationToken);
                    }
                    catch (Exception error) when (cancellationToken.IsCancellationRequested)
                    {
                        throw Fault("gateway/cancelled", endpoint, "The Remote invocation was cancelled.", error);
                    }
                }

                result = Encode(prepared.Descriptor, value, unary: true);
            });
            return result!;
        }
        catch (Exception error)
        {
            return TypertRemoteResult.Failure(error);
        }
    }

    /// <summary>Iterate as an explicit Host-created Peer. Peer closure cancels this stream.</summary>
    public IAsyncEnumerable<TypertRemoteResult> StreamAsync(
        string endpoint,
        JsonElement arguments,
        TypertPeer peer,
        CancellationToken cancellationToken = default,
        IAsyncEnumerable<JsonElement>? uplink = null)
    {
        ArgumentNullException.ThrowIfNull(peer);
        return StreamCoreAsync(endpoint, arguments, cancellationToken, peer, uplink);
    }

    private async IAsyncEnumerable<TypertRemoteResult> StreamCoreAsync(
        string endpoint,
        JsonElement arguments,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        TypertPeer peer,
        IAsyncEnumerable<JsonElement>? uplink = null)
    {
        Exception? admissionFailure = null;
        try
        {
            await caller.RunAsync(_ =>
            {
                AdmitPeer(peer, endpoint);
                return Task.CompletedTask;
            });
        }
        catch (Exception error)
        {
            admissionFailure = error;
        }

        if (admissionFailure is not null)
        {
            if (uplink is not null)
                _ = ReleaseUnusedUplinkAsync(uplink);
            yield return TypertRemoteResult.Failure(admissionFailure);
            yield break;
        }

        using var lifetime =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, peer!.CancellationToken);
        if (endpoint == TypertEventProtocol.Stream)
        {
            if (uplink is not null)
                _ = ReleaseUnusedUplinkAsync(uplink);
            await foreach (var frame in ReadRemoteEventsAsync(arguments, peer, lifetime.Token))
                yield return frame;
            yield break;
        }

        Prepared? prepared = null;
        TypertUplinkReader? input = null;
        Exception? inputFailure = null;
        IAsyncEnumerator<object?>? iterator = null;
        Task<bool>? pendingMove = null;
        Exception? failure = null;
        try
        {
            await RunCallAsync(async _ =>
            {
                AdmitPeer(peer, endpoint);
                prepared = await PrepareAsync(endpoint, arguments, peer, cancellationToken);
                if (!prepared.Descriptor.IsStream ||
                    !prepared.Binding.Streams.TryGetValue(prepared.Descriptor.Method, out var invoke))
                    throw Fault("gateway/signature-invalid", endpoint, "This endpoint has no active stream binding.");
                input = new(
                    uplink ?? EmptyUplink(),
                    value => prepared.Descriptor.Uplink is { } codec
                        ? Decode(codec, value, endpoint, "uplink")
                        : value,
                    lifetime.Token,
                    error =>
                    {
                        Interlocked.CompareExchange(ref inputFailure, error, null);
                        lifetime.Cancel();
                    });
                using (TypertInvocation.Enter(
                           new(prepared!.Receiver, endpoint, lifetime.Token)
                           {
                               Peer = peer,
                               Input = input
                           }))
                {
                    IAsyncEnumerable<object?> source;
                    try
                    {
                        source = invoke(prepared.Service, prepared.Arguments, lifetime.Token);
                    }
                    catch (Exception error) when (lifetime.IsCancellationRequested)
                    {
                        throw Fault("gateway/cancelled", endpoint, "The Remote stream was cancelled.", error);
                    }

                    iterator = source.GetAsyncEnumerator(lifetime.Token);
                }
            });
        }
        catch (Exception error)
        {
            failure = error;
        }

        if (failure is not null)
        {
            if (input is not null)
                await input.DisposeAsync();
            else if (uplink is not null)
                _ = ReleaseUnusedUplinkAsync(uplink);
            yield return TypertRemoteResult.Failure(failure);
            yield break;
        }

        try
        {
            while (true)
            {
                var moved = false;
                TypertRemoteResult? item = null;
                try
                {
                    await RunCallAsync(async _ =>
                    {
                        lifetime.Token.ThrowIfCancellationRequested();
                        object? value = null;
                        using (TypertInvocation.Enter(
                                   new(prepared!.Receiver, endpoint, lifetime.Token)
                                   {
                                       Peer = peer,
                                       Input = input
                                   }))
                        {
                            pendingMove = iterator!.MoveNextAsync().AsTask();
                            moved = await pendingMove.WaitAsync(lifetime.Token);
                            pendingMove = null;
                            if (inputFailure is { } rejected)
                                ExceptionDispatchInfo.Throw(rejected);
                            lifetime.Token.ThrowIfCancellationRequested();
                            if (moved)
                                value = iterator!.Current;
                        }

                        if (moved)
                            item = Encode(prepared.Descriptor, value);
                    });
                }
                catch (Exception error)
                {
                    failure = inputFailure ?? (error is OperationCanceledException && lifetime.IsCancellationRequested
                        ? Fault(
                            "gateway/cancelled",
                            endpoint,
                            "The Remote stream was cancelled.",
                            error)
                        : error);
                }

                if (failure is not null)
                    break;
                if (item is not null)
                    yield return item;
                if (!moved)
                    yield break;
            }
        }
        finally
        {
            try
            {
                try
                {
                    if (input is not null)
                        await input.DisposeAsync();
                }
                finally
                {
                    await lifetime.CancelAsync();
                }
            }
            finally
            {
                if (iterator is not null)
                    await RunCallAsync(async _ =>
                    {
                        using (TypertInvocation.Enter(
                                   new(prepared!.Receiver, endpoint, lifetime.Token)
                                   {
                                       Peer = peer,
                                       Input = input
                                   }))
                        {
                            if (pendingMove is not null)
                            {
                                try
                                {
                                    await pendingMove;
                                }
                                catch (Exception)
                                {
                                }
                            }

                            await iterator.DisposeAsync();
                        }
                    });
            }
        }

        if (failure is not null)
            yield return TypertRemoteResult.Failure(failure);
    }

    private static void AdmitPeer(TypertPeer peer, string endpoint)
    {
        if (peer.CancellationToken.IsCancellationRequested)
            throw Fault("gateway/peer-disposed", endpoint, "The calling Peer has been disposed.");
        if (endpoint is TypertEventProtocol.Stream or TypertEventProtocol.Result &&
            peer.Interactions != TypertPeerInteractions.Answer)
            throw Fault(
                "gateway/interactions-forbidden",
                endpoint,
                "Forwarded Remote events require interactions=answer.");
        if (endpoint == TypertEventProtocol.Result && peer.Principal.Kind != "owner")
            throw Fault("gateway/invocation-unavailable", endpoint, "Only owners can answer Remote events.");
    }

    private async Task RunCallAsync(Func<Context, Task> operation)
    {
        // A host entry normally completes a cancelled Task with its token. Remote calls also own the original error.
        OperationCanceledException? cancelled = null;
        await caller.RunAsync(async context =>
        {
            try
            {
                await operation(context);
            }
            catch (OperationCanceledException error)
            {
                cancelled = error;
            }
        });
        if (cancelled is not null)
            ExceptionDispatchInfo.Throw(cancelled);
    }

    private static async Task ReleaseUnusedUplinkAsync(IAsyncEnumerable<JsonElement> source)
    {
        try
        {
            await Task.Yield();
            await source.GetAsyncEnumerator().DisposeAsync();
        }
        catch (Exception)
        {
            // The unused input releases independently of the call outcome.
        }
    }

    private static async IAsyncEnumerable<JsonElement> EmptyUplink()
    {
        await Task.CompletedTask;
        yield break;
    }

    private async Task<Prepared> PrepareAsync(
        string endpoint,
        JsonElement arguments,
        TypertPeer peer,
        CancellationToken cancellationToken)
    {
        var descriptor = registry.GetLocal(endpoint) ?? throw Fault(
            registry.HasSeenLocal(endpoint) ? "gateway/definition-unavailable" : "gateway/invocation-unavailable",
            endpoint,
            "There is no active generated definition for this endpoint.");
        var checks = new List<Action>();
        var descriptorToken = registry.LocalToken(endpoint);
        checks.Add(() =>
        {
            if (!ReferenceEquals(descriptorToken, registry.LocalToken(endpoint)))
                throw Fault(
                    "gateway/definition-unavailable",
                    endpoint,
                    "The definition was withdrawn during this call.");
        });
        var expected = descriptor.Parameters.Select(parameter => parameter.Wire).ToHashSet(StringComparer.Ordinal);
        if (descriptor.Invocation is { } contextInvocation)
            expected.Add(contextInvocation.Wire);
        if (arguments.ValueKind != JsonValueKind.Object)
            throw Fault("gateway/arguments-invalid", endpoint, "Arguments must be a named JSON object.");
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in arguments.EnumerateObject())
            if (!expected.Contains(field.Name) || !actual.Add(field.Name))
                throw Fault(
                    "gateway/arguments-invalid",
                    endpoint,
                    "Arguments contain an unexpected or repeated field.");
        foreach (var field in expected)
            if (!actual.Contains(field) && !descriptor.Parameters.Any(parameter =>
                    parameter.Wire == field && parameter.AcceptsUndefined && parameter.Lookup is null))
                throw Fault("gateway/arguments-invalid", endpoint, "A required wire field is absent.");
        var validated = ValidateArguments(descriptor, arguments);
        if (peer.Principal.Kind != "owner")
            Authorize(peer, descriptor, validated, cancellationToken);
        Context receiver = caller;
        if (descriptor.Invocation is { } selection)
        {
            var provider = registry.GetHostContext(selection.Context) ?? throw Fault(
                "gateway/context-unavailable",
                endpoint,
                "The Context provider is unavailable.",
                field: selection.Wire);
            var providerToken = registry.HostContextToken(selection.Context);
            checks.Add(() =>
            {
                if (!ReferenceEquals(providerToken, registry.HostContextToken(selection.Context)))
                    throw Fault(
                        "gateway/context-unavailable",
                        endpoint,
                        "The Context provider was withdrawn during this call.",
                        field: selection.Wire);
            });
            Match(provider.Wire, provider.WireTypeSymbol, selection.Wire, selection.Codec, endpoint);
            var identity = Decode(selection.Codec, arguments.GetProperty(selection.Wire), endpoint, selection.Wire);
            try
            {
                receiver = await provider.Resolve(identity) ?? throw Fault(
                    "gateway/context-not-found",
                    endpoint,
                    "The identity resolved to no Context.",
                    field: selection.Wire);
            }
            catch (RemoteError)
            {
                throw;
            }
            catch (Exception error)
            {
                throw Fault("gateway/context-failed", endpoint, "The Context resolver failed.", error, selection.Wire);
            }

            if (!ReferenceEquals(receiver.Root, caller.Root))
                throw Fault(
                    "gateway/provider-mismatch",
                    endpoint,
                    "The receiver Context belongs to another Cordis execution domain.");
        }

        var registration = receiver.Reflect.GetRegistration(descriptor.Service);
        var service = receiver.Get<object>(descriptor.Service, strict: false) ?? throw Fault(
            "gateway/service-unavailable",
            endpoint,
            "The live Cordis service is unavailable.");
        if (service is not ITypertRemoteService remote || remote.TypertRemote.Service != descriptor.Service ||
            remote.TypertRemote.Namespace != descriptor.Namespace)
            throw Fault("gateway/binding-invalid", endpoint, "The service has no matching explicit Remote binding.");
        var decoded = await ResolveParametersAsync(descriptor, validated, checks);
        checks.Add(() =>
        {
            var currentService = receiver.Get<object>(descriptor.Service, strict: false);
            var currentRegistration = receiver.Reflect.GetRegistration(descriptor.Service);
            if (currentService is null ||
                !ReferenceEquals(registration.Identity, currentRegistration.Identity) ||
                !ReferenceEquals(registration.Value, currentRegistration.Value))
                throw Fault("gateway/service-unavailable", endpoint, "The service was withdrawn during this call.");
        });
        // Check contributions together at admission. The admitted method and its iterator own their result.
        foreach (var check in checks)
            check();
        return new(descriptor, receiver, service, remote.TypertRemote, decoded);
    }

    private Task<object?[]> ResolveParametersAsync(
        TypertInvocationDescriptor descriptor,
        IReadOnlyDictionary<string, object?> arguments,
        List<Action> checks)
    {
        var endpoint = descriptor.Endpoint;
        var decoded = new object?[descriptor.Parameters.Count];
        if (decoded.Length == 0)
            return Task.FromResult(decoded);
        var completion = new TaskCompletionSource<object?[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var remaining = decoded.Length;
        // Like upstream Promise.all: start every resolver, fail on the first observed rejection,
        // and observe already-started work without cancelling it or waiting for it to fail.
        for (var index = 0;index < decoded.Length;index++)
            _ = ResolveAsync(index);
        return completion.Task;

        async Task ResolveAsync(int index)
        {
            try
            {
                decoded[index] = await ResolveParameterAsync(descriptor.Parameters[index], arguments, endpoint, checks);
                if (--remaining == 0)
                    completion.TrySetResult(decoded);
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        }
    }

    private async Task<object?> ResolveParameterAsync(
        TypertInvocationParameter parameter,
        IReadOnlyDictionary<string, object?> arguments,
        string endpoint,
        List<Action> checks)
    {
        if (!arguments.TryGetValue(parameter.Wire, out var validated))
            return Undefined.Value;
        if (parameter.Lookup is not { } key)
            return validated;
        var value = Decode(parameter.Codec, (JsonElement)validated!, endpoint, parameter.Wire);
        var provider = registry.GetLookup(key) ?? throw Fault(
            "gateway/lookup-unavailable",
            endpoint,
            "The lookup provider is unavailable.",
            field: parameter.Wire);
        var providerToken = registry.LookupToken(key);
        checks.Add(() =>
        {
            if (!ReferenceEquals(providerToken, registry.LookupToken(key)))
                throw Fault(
                    "gateway/lookup-unavailable",
                    endpoint,
                    "The lookup provider was withdrawn during this call.",
                    field: parameter.Wire);
        });
        Match(provider.Wire, provider.WireTypeSymbol, parameter.Wire, parameter.Codec, endpoint);
        try
        {
            return await provider.Resolve(value) ?? throw Fault(
                "gateway/lookup-not-found",
                endpoint,
                "The identity resolved to no object.",
                field: parameter.Wire);
        }
        catch (RemoteError)
        {
            throw;
        }
        catch (Exception error)
        {
            throw Fault("gateway/lookup-failed", endpoint, "The lookup resolver failed.", error, parameter.Wire);
        }
    }

    private static void Match(string wire, string symbol, string expectedWire, TypertCodec codec, string endpoint)
    {
        if (wire != expectedWire || symbol != codec.TypeSymbol)
            throw Fault(
                "gateway/provider-mismatch",
                endpoint,
                "The provider wire declaration differs from the generated contract.",
                field: expectedWire);
    }

    private static object? Decode(TypertCodec codec, JsonElement value, string endpoint, string field)
    {
        try
        {
            return codec.Decode(value);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw Fault(
                "gateway/input-invalid",
                endpoint,
                "An argument failed the generated boundary codec.",
                error,
                field);
        }
    }

    private static TypertRemoteResult Encode(TypertInvocationDescriptor descriptor, object? value, bool unary = false)
    {
        try
        {
            return unary
                ? descriptor.Result.EncodeResult(value)
                : TypertRemoteResult.Success(descriptor.Result.Encode(value));
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidCastException)
        {
            throw Fault(
                "gateway/result-invalid",
                descriptor.Endpoint,
                "The result failed its generated boundary codec.",
                error);
        }
    }

    private static RemoteError Fault(
        string code,
        string endpoint,
        string message,
        Exception? cause = null,
        string? field = null)
    {
        using var details = JsonDocument.Parse(
            "{\"endpoint\":" + JsonSerializer.Serialize(endpoint, TypertJson.Default.String) +
            (field is null ? "" : ",\"field\":" + JsonSerializer.Serialize(field, TypertJson.Default.String)) + "}");
        return new(code, message, details.RootElement.Clone(), cause);
    }

    private sealed record Prepared(
        TypertInvocationDescriptor Descriptor,
        Context Receiver,
        object Service,
        TypertRemoteBinding Binding,
        IReadOnlyList<object?> Arguments);
}
