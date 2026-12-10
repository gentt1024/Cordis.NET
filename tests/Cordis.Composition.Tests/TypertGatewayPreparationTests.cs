using Cordis.Remote;
using System.Text.Json;
using Xunit;

namespace Cordis.Composition.Tests;

public sealed class TypertGatewayPreparationTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false, "gateway/service-unavailable")]
    [InlineData(true, "gateway/binding-invalid")]
    public async Task Service_admission_precedes_parameter_decoding_and_lookup(bool invalidBinding, string code)
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var calls = 0;
        await root.RunAsync(ctx =>
        {
            registry.Register(ctx, Contribution());
            registry.RegisterLookup(
                ctx,
                "left",
                Provider(
                    "left",
                    _ =>
                    {
                        calls++;
                        return ValueTask.FromResult<object?>(1);
                    }));
            if (invalidBinding)
                ctx.Provide("test:pair", new object());
            return Task.CompletedTask;
        });
        var gateway = new TypertGateway(root, registry);
        // Both valid and invalid input must lose to service admission.
        foreach (var value in new[] { "1", "\"invalid\"" })
        {
            var result = await gateway.InvokeAsync("pair/add", Json("{\"left\":" + value + ",\"right\":2}"), peer);
            Assert.Equal(code, result.Error?.Code);
        }

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Independent_lookups_start_before_either_settles_and_preserve_argument_order()
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var service = new PairService();
        var left = new LookupGate();
        var right = new LookupGate();
        await RegisterAsync(root, registry, service, left, right);
        var call = new TypertGateway(root, registry).InvokeAsync("pair/add", Json("{\"left\":1,\"right\":2}"), peer);
        try
        {
            await left.Started.Task.WaitAsync(Limit);
            await right.Started.Task.WaitAsync(Limit);
            Assert.False(call.IsCompleted);
            right.Result.SetResult(20);
            left.Result.SetResult(10);
            var result = await call.WaitAsync(Limit);
            Assert.True(result.Ok);
            Assert.Equal(1020, result.Value!.Value.GetInt32());
            Assert.Equal(1, service.Calls);
        }
        finally
        {
            left.Result.TrySetResult(10);
            right.Result.TrySetResult(20);
            await call.WaitAsync(Limit);
        }
    }

    [Fact]
    public async Task First_observed_failure_returns_without_cancelling_or_waiting_for_the_other_lookup()
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var service = new PairService();
        var left = new LookupGate();
        var right = new LookupGate();
        await RegisterAsync(root, registry, service, left, right);
        using var cancellation = new CancellationTokenSource();
        var call = new TypertGateway(root, registry).InvokeAsync(
            "pair/add",
            Json("{\"left\":1,\"right\":2}"),
            peer,
            cancellation.Token);
        try
        {
            await left.Started.Task.WaitAsync(Limit);
            await right.Started.Task.WaitAsync(Limit);
            cancellation.Cancel();
            right.Result.SetException(new InvalidOperationException("right failed first"));
            var result = await call.WaitAsync(Limit);
            Assert.Equal("gateway/lookup-failed", result.Error?.Code);
            Assert.Equal("right", result.Error!.Details!.Value.GetProperty("field").GetString());
            Assert.False(left.Finished.Task.IsCompleted);
            Assert.Equal(0, service.Calls);
            // The already-started resolver remains cooperative; its later failure is observed.
            left.Result.SetException(new InvalidOperationException("late left failure"));
            await left.Finished.Task.WaitAsync(Limit);
            await root.RunAsync(_ => Task.CompletedTask);
            Assert.Equal(0, service.Calls);
        }
        finally
        {
            left.Result.TrySetResult(10);
            right.Result.TrySetResult(20);
            await call.WaitAsync(Limit);
        }
    }

    [Fact]
    public async Task An_immediate_decode_failure_still_starts_later_parameter_resolution()
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var service = new PairService();
        var left = new LookupGate();
        var right = new LookupGate();
        await RegisterAsync(root, registry, service, left, right);
        var call = new TypertGateway(root, registry).InvokeAsync(
            "pair/add",
            Json("{\"left\":\"bad\",\"right\":2}"),
            peer);
        try
        {
            Assert.Equal("gateway/input-invalid", (await call.WaitAsync(Limit)).Error?.Code);
            await right.Started.Task.WaitAsync(Limit);
            Assert.False(left.Started.Task.IsCompleted);
            Assert.Equal(0, service.Calls);
        }
        finally
        {
            right.Result.TrySetResult(20);
            if (right.Started.Task.IsCompleted)
                await right.Finished.Task.WaitAsync(Limit);
        }
    }

    [Theory]
    [InlineData("definition", "gateway/definition-unavailable")]
    [InlineData("lookup", "gateway/lookup-unavailable")]
    [InlineData("service", "gateway/service-unavailable")]
    public async Task Withdrawal_during_parallel_resolution_rejects_dispatch(string withdrawn, string code)
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var service = new PairService();
        var left = new LookupGate();
        var right = new LookupGate();
        var handles = await RegisterAsync(root, registry, service, left, right);
        var call = new TypertGateway(root, registry).InvokeAsync("pair/add", Json("{\"left\":1,\"right\":2}"), peer);
        try
        {
            await left.Started.Task.WaitAsync(Limit);
            await right.Started.Task.WaitAsync(Limit);
            await root.RunAsync(async _ => await handles[withdrawn].DisposeAsync());
            left.Result.SetResult(10);
            right.Result.SetResult(20);
            Assert.Equal(code, (await call.WaitAsync(Limit)).Error?.Code);
            Assert.Equal(0, service.Calls);
        }
        finally
        {
            left.Result.TrySetResult(10);
            right.Result.TrySetResult(20);
            await call.WaitAsync(Limit);
        }
    }

    [Fact]
    public async Task Nested_and_overlapping_admitted_calls_keep_their_peer_and_finish_once_after_withdrawal()
    {
        await using var root = new Context();
        await using var first = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        await using var second = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        var gateway = new TypertGateway(root, registry);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var businessError = new RemoteError("example/finished", "Business method failed.");
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = new PairService(async arguments =>
        {
            var value = (int)arguments[0]!;
            var invocation = TypertInvocation.Current!;
            calls++;
            if (value == 1)
            {
                Assert.Same(first, invocation.Peer);
                var nested = await gateway.InvokeAsync("pair/add", Json("{\"left\":2,\"right\":0}"), second);
                Assert.True(nested.Ok);
                Assert.Same(invocation, TypertInvocation.Current);
                entered.SetResult();
                await release.Task;
                Assert.Same(invocation, TypertInvocation.Current);
                throw businessError;
            }

            Assert.Same(second, invocation.Peer);
            if (value == 3)
            {
                bothEntered.SetResult();
                await release.Task;
            }

            Assert.Same(invocation, TypertInvocation.Current);
            return value;
        });
        // Each call needs its own value. Keep the descriptor's argument layout without lookup providers.
        EffectHandle definition = null!;
        await root.RunAsync(ctx =>
        {
            var descriptor = Contribution().Invocations.Single() with
            {
                Parameters = [new("left", "left", Integer()), new("right", "right", Integer())]
            };
            definition = registry.Register(ctx, new TypertContribution("pair", [descriptor]));
            ctx.Provide("test:pair", service);
            return Task.CompletedTask;
        });
        var failing = gateway.InvokeAsync("pair/add", Json("{\"left\":1,\"right\":0}"), first);
        await entered.Task.WaitAsync(Limit);
        var succeeding = gateway.InvokeAsync("pair/add", Json("{\"left\":3,\"right\":0}"), second);
        try
        {
            await bothEntered.Task.WaitAsync(Limit);
            await root.RunAsync(async _ => await definition.DisposeAsync());
        }
        finally
        {
            release.TrySetResult();
        }

        var failure = (await failing.WaitAsync(Limit)).Error!;
        Assert.Equal("example/finished", failure.Code);
        Assert.Same(businessError, failure.Cause);
        Assert.Equal(3, (await succeeding.WaitAsync(Limit)).Value!.Value.GetInt32());
        Assert.Equal(3, calls);
        Assert.Null(TypertInvocation.Current);
        Assert.Equal(
            "gateway/definition-unavailable",
            (await gateway.InvokeAsync("pair/add", Json("{\"left\":4,\"right\":0}"), second)).Error?.Code);
    }

    [Theory]
    [InlineData(false, "gateway/internal")]
    [InlineData(true, "gateway/cancelled")]
    public async Task Business_cancellation_preserves_the_exception_and_uses_the_invocation_signal(
        bool cancel,
        string code)
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        using var signal = new CancellationTokenSource();
        var error = new OperationCanceledException("Service stopped.");
        var registry = new TypertRegistry(root);
        var service = new PairService(_ =>
        {
            if (cancel)
                signal.Cancel();
            return Task.FromException<object?>(error);
        });
        await root.RunAsync(ctx =>
        {
            var descriptor = Contribution().Invocations.Single() with
            {
                Parameters = []
            };
            registry.Register(ctx, new TypertContribution("pair", [descriptor]));
            ctx.Provide("test:pair", service);
            return Task.CompletedTask;
        });

        var result = await new TypertGateway(root, registry).InvokeAsync("pair/add", Json("{}"), peer, signal.Token);
        Assert.Equal(code, result.Error?.Code);
        Assert.Same(error, cancel ? result.Error!.Cause?.InnerException : result.Error!.Cause);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Admitted_iterator_keeps_its_invocation_for_current_read_and_cleanup_after_withdrawal(
        bool failCleanup)
    {
        await using var root = new Context();
        await using var peer = await RemoteTestPeer.CreateAsync(root, TypertPrincipal.Owner);
        var registry = new TypertRegistry(root);
        EffectHandle definition = null!;
        var cleanup = failCleanup ? new OperationCanceledException("Service cleanup interrupted.") : null;
        var iterator = new InvocationStream(peer, cleanup);
        await root.RunAsync(ctx =>
        {
            var descriptor = new TypertInvocationDescriptor("pair#watch", "test:pair", "pair", "watch", [], Integer())
            {
                IsStream = true
            };
            definition = registry.Register(ctx, new TypertContribution("pair", [descriptor]));
            ctx.Provide("test:pair", iterator);
            return Task.CompletedTask;
        });
        var gateway = new TypertGateway(root, registry);
        await using var reader = gateway.StreamAsync("pair/watch", Json("{}"), peer).GetAsyncEnumerator();
        var reading = reader.MoveNextAsync().AsTask();
        try
        {
            await iterator.Started.Task.WaitAsync(Limit);
            await root.RunAsync(async _ => await definition.DisposeAsync());
        }
        finally
        {
            iterator.Release.TrySetResult();
        }

        Assert.True(await reading.WaitAsync(Limit));
        Assert.True(reader.Current.Ok);
        Assert.Equal(17, reader.Current.Value!.Value.GetInt32());
        if (cleanup is null)
            Assert.False(await reader.MoveNextAsync());
        else
            Assert.Same(
                cleanup,
                await Assert.ThrowsAsync<OperationCanceledException>(() => reader.MoveNextAsync().AsTask()));
        Assert.Equal(1, iterator.Disposals);
        Assert.Null(TypertInvocation.Current);
    }

    private sealed class InvocationStream(TypertPeer expected, Exception? cleanup) : ITypertRemoteService,
        IAsyncEnumerable<object?>, IAsyncEnumerator<object?>
    {
        public TaskCompletionSource Started
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Disposals
        {
            get;
            private set;
        }

        private void CheckInvocation()
        {
            Assert.Same(expected, TypertInvocation.Current?.Peer);
            Assert.Equal("pair/watch", TypertInvocation.Current?.Endpoint);
        }

        public TypertRemoteBinding TypertRemote => new(
            "test:pair",
            "pair",
            new Dictionary<string, TypertUnaryInvoker>(),
            new Dictionary<string, TypertStreamInvoker>
            {
                ["watch"] = (_, _, _) => this
            });

        public object Current
        {
            get
            {
                CheckInvocation();
                return 17;
            }
        }

        public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            CheckInvocation();
            return this;
        }

        public async ValueTask<bool> MoveNextAsync()
        {
            CheckInvocation();
            if (!Started.TrySetResult())
                return false;
            await Release.Task;
            CheckInvocation();
            return true;
        }

        public ValueTask DisposeAsync()
        {
            CheckInvocation();
            Disposals++;
            return cleanup is null ? ValueTask.CompletedTask : ValueTask.FromException(cleanup);
        }
    }

    private static async Task<Dictionary<string, EffectHandle>> RegisterAsync(
        Context root,
        TypertRegistry registry,
        PairService service,
        LookupGate left,
        LookupGate right)
    {
        var handles = new Dictionary<string, EffectHandle>();
        await root.RunAsync(ctx =>
        {
            handles.Add("definition", registry.Register(ctx, Contribution()));
            handles.Add("lookup", registry.RegisterLookup(ctx, "left", Provider("left", left.ResolveAsync)));
            registry.RegisterLookup(ctx, "right", Provider("right", right.ResolveAsync));
            handles.Add("service", ctx.Provide("test:pair", service));
            return Task.CompletedTask;
        });
        return handles;
    }

    private static TypertContribution Contribution() => new(
        "pair",
        [
            new(
                "pair#add",
                "test:pair",
                "pair",
                "add",
                [
                    new("left", "left", Integer())
                    {
                        Lookup = "left"
                    },
                    new("right", "right", Integer())
                    {
                        Lookup = "right"
                    }
                ],
                Integer())
        ]);

    private static TypertLookupProvider Provider(string wire, Func<object?, ValueTask<object?>> resolve) =>
        new(wire, wire, "System.Int32", "System.Int32", resolve);

    private static TypertCodec Integer() => TypertCodec.Create(TypertRegistryJson.Default.Int32);

    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private sealed class LookupGate
    {
        public TaskCompletionSource Started
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> Result
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Finished
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<object?> ResolveAsync(object? identity)
        {
            Started.SetResult();
            try
            {
                return await Result.Task;
            }
            finally
            {
                Finished.SetResult();
            }
        }
    }

    private sealed class PairService(Func<IReadOnlyList<object?>, Task<object?>>? handle = null) : ITypertRemoteService
    {
        public int Calls
        {
            get;
            private set;
        }

        public TypertRemoteBinding TypertRemote => new(
            "test:pair",
            "pair",
            new Dictionary<string, TypertUnaryInvoker>
            {
                ["add"] = (_, arguments, _) =>
                {
                    Calls++;
                    return handle is null
                        ? Task.FromResult<object?>((int)arguments[0]! * 100 + (int)arguments[1]!)
                        : handle(arguments);
                }
            },
            new Dictionary<string, TypertStreamInvoker>());
    }
}
