using Cordis.Application;
using Cordis.Loading;
using Cordis;
using Xunit;

namespace Cordis.Composition.Tests;

public sealed class ReconciliationOriginalTests
{
    [Fact]
    public async Task SupersededActivationIsReportedWithoutFailingRemoval()
    {
        var errors = new List<Exception>();
        await using var fixture = await Fixture.Create(errors.Add);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Modules.Register(
            "candidate",
            new Plugin<object?>
            {
                ApplyAsync = async (_, value) =>
                {
                    if (value is not true)
                        return;
                    entered.SetResult();
                    await release.Task;
                    throw new InvalidOperationException("in-flight failure");
                }
            });
        await fixture.Mount(
        [
            new()
            {
                ["insert"] = new[]
                {
                    new EntryOptions
                    {
                        Id = "candidate",
                        Name = "candidate",
                        Config = false
                    }
                }
            }
        ]);
        var entry = fixture.Include.Resolve("candidate");
        var fiber = entry.Fiber!;
        var withdrawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await fixture.Context.RunAsync(ctx =>
        {
            ctx.On(
                "internal/plugin",
                (_, args) =>
                {
                    if (ReferenceEquals(args[0], fiber) && fiber.Uid is null)
                        withdrawn.TrySetResult();
                    return null;
                },
                new(Global: true));
            return Task.CompletedTask;
        });
        var updating = entry.UpdateAsync(
            new()
            {
                Config = true
            });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var removing = ApplicationBoot.ReconcileAsync(fixture.Include, []);
            await withdrawn.Task.WaitAsync(TimeSpan.FromSeconds(10));
            release.SetResult();
            await Task.WhenAll(updating, removing);
            Assert.Empty(fixture.Include.Entries());
            Assert.Contains(errors, e => e.Message == "in-flight failure");
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task RemovedPluginResourcesAreJoinedAfterStoreRemoval()
    {
        await using var fixture = await Fixture.Create();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Modules.Register(
            "held",
            new Plugin<object?>
            {
                Apply = (ctx, _) => ctx.Effect(() => new Cleanup(async () =>
                {
                    entered.SetResult();
                    await release.Task;
                }))
            });
        await fixture.Mount(
        [
            new()
            {
                ["insert"] = new[]
                {
                    new EntryOptions
                    {
                        Id = "held",
                        Name = "held"
                    }
                }
            }
        ]);
        var operation = ApplicationBoot.ReconcileAsync(fixture.Include, []);
        await entered.Task;
        Assert.Empty(fixture.Include.Entries());
        Assert.False(operation.IsCompleted);
        release.SetResult();
        await operation;
    }

    [Fact]
    public async Task UnchangedImportDiagnosticsAreRetained()
    {
        await using var fixture = await Fixture.Create();
        var patches = new List<EntryOptions>
        {
            new()
            {
                ["insert"] = new[]
                {
                    new EntryOptions
                    {
                        Id = "missing",
                        Name = "absent"
                    }
                }
            }
        };
        await fixture.Mount(patches);
        var diagnostics = await ApplicationBoot.ReconcileAsync(fixture.Include, patches);
        Assert.Equal("root:missing", Assert.Single(diagnostics).Id);
        Assert.IsType<FileNotFoundException>(diagnostics[0].Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchFilesystemPathsPreserveReservedCharacters(bool optional)
    {
        await using var fixture = await Fixture.Create();
        var path = Path.Combine(fixture.Directory, "patch.yml");
        var absolute = Path.Combine(fixture.Directory, "absolute #100%.dll");
        var patches = new[]
        {
            new EntryOptions
            {
                Id = "assertion",
                Name = absolute
            },
            new EntryOptions
            {
                ["insert"] = new[]
                {
                    new EntryOptions
                    {
                        Id = "absolute",
                        Name = absolute
                    },
                    new EntryOptions
                    {
                        Id = "relative",
                        Name = "./absolute #100%.dll"
                    },
                    new EntryOptions
                    {
                        Id = "url",
                        Name = new Uri(absolute).AbsoluteUri
                    }
                }
            }
        };
        await File.WriteAllTextAsync(path, ConfigurationFile.Write(patches));
        var result = await Profiles.ReadPatchesAsync(path, optional);
        Assert.Equal(absolute, result[0].Name);
        foreach (var row in Data.Entries(result[1]["insert"]))
            Assert.Equal(new Uri(absolute).AbsoluteUri, row.Name);
    }

    private sealed class Cleanup(Func<Task> callback) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(callback());
    }

    private sealed class Fixture(Action<Exception>? reportError) : IAsyncDisposable
    {
        public string Directory
        {
            get;
        } = Path.Combine(Path.GetTempPath(), "cordis-reconcile-" + Guid.NewGuid().ToString("N"));

        public Context Context
        {
            get;
        } = new(reportError);

        public StaticModuleResolver Modules
        {
            get;
        } = new();

        public Loader Loader
        {
            get;
            private set;
        } = null!;

        public Include Include
        {
            get;
            private set;
        } = null!;

        public static async Task<Fixture> Create(Action<Exception>? reportError = null)
        {
            var f = new Fixture(reportError);
            System.IO.Directory.CreateDirectory(f.Directory);
            await File.WriteAllTextAsync(Path.Combine(f.Directory, "cordis.yml"), "[]\n");
            await f.Context.RunAsync(_ =>
            {
                f.Loader = new Loader(f.Context, f.Modules);
                return Task.CompletedTask;
            });
            return f;
        }

        public async Task Mount(List<EntryOptions> patches) =>
            Include = await ApplicationBoot.MountAsync(Loader, Path.Combine(Directory, "cordis.yml"), patches);

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            System.IO.Directory.Delete(Directory, true);
        }
    }
}
