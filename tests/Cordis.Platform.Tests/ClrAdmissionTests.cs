using Cordis.Clr;
using Cordis.Remote;
using Cordis.Remote.Loader;
using System.Runtime.CompilerServices;
using Xunit;

namespace Cordis.Platform.Tests;

[Collection("Collectible CLR")]
public sealed class ClrAdmissionTests
{
    [Theory]
    [InlineData("AdmissionEntry", false, false, false)]
    [InlineData("AdmissionFailureEntry", false, false, false)]
    [InlineData("AdmissionSchemaFailureEntry", false, false, false)]
    [InlineData("AdmissionEntry", true, false, false)]
    [InlineData("AdmissionEntry", false, true, false)]
    [InlineData("AdmissionEntry", true, false, true)]
    public async Task Admission_precedes_switching_and_caches_the_actual_candidate(
        string entry,
        bool accept,
        bool cancel,
        bool failSwitch)
    {
        await using var resolver = new ClrModuleResolver(CordisRemote.SharedContracts);
        try
        {
            await ReplaceAndRelease(resolver, entry, accept, cancel, failSwitch);
            await AssertRetired(Assert.Single(resolver.Unloads));
        }
        finally
        {
            await resolver.DisposeAsync();
            foreach (var observation in resolver.Unloads)
                await AssertRetired(observation);
        }
    }

    private static async Task AssertRetired(ClrUnloadObservation observation)
    {
        for (var attempt = 0;attempt < 12 && !observation.IsCollected;attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Yield();
        }

        Assert.True(observation.IsCollected);
        Assert.True(observation.TryDeleteShadow());
        Assert.True(observation.ShadowDeleted);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ReplaceAndRelease(
        ClrModuleResolver resolver,
        string entry,
        bool accept,
        bool cancel,
        bool failSwitch)
    {
        await using var root = new Context();
        using var cancellation = new CancellationTokenSource();
        var uri = new Uri("file:///");
        var artifacts = new ModuleExportTypertArtifactResolver(resolver);
        var oldDefinition = Definition("v1", "AdmissionEntry");
        resolver.Register("one", oldDefinition);
        resolver.Register("alias", oldDefinition);
        resolver.Register("inactive", Definition("v1", "ImmutableEntry"));
        resolver.Register("other", Definition("other-v1", "AdmissionEntry"));
        var old = await resolver.ResolveAsync("one", uri);
        var other = await resolver.ResolveAsync("other", uri);
        var previous = await artifacts.ResolveAsync("one", uri);
        await root.RunAsync(async owner =>
        {
            var registry = new TypertRegistry(root);
            var oldRegistration = registry.Register(owner, previous!);
            Fiber? active = null;
            await root.RunAsync(async context =>
            {
                active = context.Plugin(old.Plugin);
                await active.WaitAsync();
            });
            var oldIdentity = root.Get<string>("candidate-identity");
            ClrReplacementCandidate? escaped = null;
            TypertContribution? read = null;
            var switched = false;
            var rejection = new InvalidOperationException("Application refused candidate.");
            var failure = await Record.ExceptionAsync(async () => await resolver.ReplaceAsync(
                new Dictionary<string, ClrModuleDefinition>
                {
                    ["one"] = Definition("v2", entry),
                    ["alias"] = Definition("v2", entry),
                    ["inactive"] = Definition("v2", "ImmutableEntry")
                },
                async pairs =>
                {
                    switched = true;
                    Assert.Throws<ObjectDisposedException>(() => escaped!.GetOrCreateExportFacet(
                        "one",
                        ModuleExportTypertArtifactResolver.ExtractContribution));
                    if (failSwitch)
                        throw rejection;
                    await oldRegistration.DisposeAsync();
                    await active!.DisposeAsync();
                    await root.RunAsync(async context =>
                    {
                        active = context.Plugin(
                            pairs.Single(pair => ReferenceEquals(pair.Previous, old)).Replacement.Plugin);
                        await active.WaitAsync();
                    });
                },
                async candidate =>
                {
                    escaped = candidate;
                    Assert.Equal(new[] { "one", "alias", "inactive" }, candidate.Specifiers);
                    Assert.Same(old, await resolver.ResolveAsync("one", uri));
                    Assert.Same(previous, await artifacts.ResolveAsync("one", uri));
                    Assert.Same(other, await resolver.ResolveAsync("other", uri));
                    Assert.Equal(oldIdentity, root.Get<string>("candidate-identity"));
                    Assert.NotNull(registry.GetPackage(previous!.Package));
                    Assert.Null(
                        candidate.GetOrCreateExportFacet(
                            "inactive",
                            ModuleExportTypertArtifactResolver.ExtractContribution));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.DisposeAsync().AsTask());
                    await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        resolver
                            .ReplaceAsync("one", Definition("v2", entry), _ => ValueTask.CompletedTask)
                            .AsTask());
                    var absentCalls = 0;
                    Assert.Null(
                        candidate.GetOrCreateExportFacet<string>(
                            "one",
                            _ =>
                            {
                                absentCalls++;
                                return null;
                            }));
                    Assert.Null(
                        candidate.GetOrCreateExportFacet<string>("alias", _ => throw new InvalidOperationException()));
                    Assert.Equal(1, absentCalls);
                    read = candidate.GetOrCreateExportFacet(
                        "one",
                        ModuleExportTypertArtifactResolver.ExtractContribution);
                    Assert.Same(
                        read,
                        candidate.GetOrCreateExportFacet(
                            "alias",
                            ModuleExportTypertArtifactResolver.ExtractContribution));
                    foreach (var schema in read!.Schemas)
                        _ = schema.Create();
                    if (cancel)
                        cancellation.Cancel();
                    else if (!accept)
                        throw rejection;
                },
                cancellation.Token));
            Assert.NotNull(escaped);
            Assert.Throws<ObjectDisposedException>(() => escaped.GetOrCreateExportFacet(
                "one",
                ModuleExportTypertArtifactResolver.ExtractContribution));
            Assert.Same(other, await resolver.ResolveAsync("other", uri));
            if (accept && !failSwitch)
            {
                Assert.Null(failure);
                Assert.True(switched);
                Assert.Same(read, await artifacts.ResolveAsync("one", uri));
                Assert.Same(read, await artifacts.ResolveAsync("alias", uri));
                Assert.Equal(read!.Package, root.Get<string>("candidate-identity"));
            }
            else
            {
                Assert.Equal(failSwitch, switched);
                if (cancel)
                    Assert.IsAssignableFrom<OperationCanceledException>(failure);
                else if (entry == "AdmissionEntry")
                    Assert.Same(rejection, failure);
                else
                    Assert.Equal(
                        entry == "AdmissionFailureEntry"
                            ? "Candidate contribution refused."
                            : "Candidate schema refused.",
                        failure!.Message);
                Assert.Same(previous, await artifacts.ResolveAsync("one", uri));
                Assert.Same(old, await resolver.ResolveAsync("one", uri));
                Assert.Equal(oldIdentity, root.Get<string>("candidate-identity"));
                Assert.NotNull(registry.GetPackage(previous!.Package));
            }

            Assert.True(Assert.Single(resolver.Unloads).UnloadRequested);
            await oldRegistration.DisposeAsync();
        });
        await root.DisposeAsync();
    }

    private static ClrModuleDefinition Definition(string version, string entry) =>
        new(
            Path.Combine(AppContext.BaseDirectory, "fixtures", version),
            "VersionedPlugin.dll",
            "VersionedPlugin." + entry)
        {
            LoadMode = ClrModuleLoadMode.ShadowCopy
        };
}
