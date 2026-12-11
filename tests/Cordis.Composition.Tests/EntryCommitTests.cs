using Cordis.Application;
using Cordis.Loading;
using Cordis;
using Xunit;

namespace Cordis.Composition.Tests;

public sealed class EntryCommitTests
{
    [Fact]
    public async Task ExplicitEditsReportTheAppliedRowAndItsFormerGroup()
    {
        await using var root = new Context();
        await root.RunAsync(async ctx =>
        {
            var loader = new Loader(ctx, new StaticModuleResolver());
            loader.Builtins["example"] = new Plugin<object?>
            {
                Apply = (_, _) =>
                {
                }
            };
            var tree = new RecordingTree(ctx, loader);
            var options = new EntryOptions
            {
                Name = "cordis:example",
                Config = 1,
                ["obsolete"] = true
            };
            var id = await tree.CreateAsync(options);
            Assert.NotEmpty(id);
            Assert.Equal(new EntryChange(id, tree.Root, options), Assert.Single(tree.Changes));
            await tree.CreateAsync(
                new()
                {
                    Id = "g",
                    Name = "cordis:group",
                    Group = true,
                    Config = new List<EntryOptions>()
                });
            await tree.WaitAsync();
            tree.Changes.Clear();
            var group = tree.ResolveGroup("g");
            await tree.UpdateAsync(
                id,
                new()
                {
                    Config = 2,
                    ["obsolete"] = Undefined.Value
                },
                "g",
                move: true);
            var change = Assert.Single(tree.Changes);
            Assert.Same(tree.Root, change.From);
            Assert.Same(group, change.Group);
            Assert.Same(options, change.Options);
            Assert.Equal(1, change.Legacy!.Config);
            Assert.Equal(2, change.Options!.Config);
            Assert.False(change.Options.ContainsKey("obsolete"));
            Assert.True(change.Legacy.ContainsKey("obsolete"));
            Assert.Same(options, Assert.Single(group.Data));
            tree.Changes.Clear();
            await tree.UpdateAsync(
                id,
                new()
                {
                    ["config"] = null
                });
            Assert.Null(Assert.Single(tree.Changes).From);
            Assert.False(options.ContainsKey("config"));
            tree.Changes.Clear();
            await tree.RemoveAsync(id);
            Assert.Equal(new EntryChange(id, group, Legacy: options), Assert.Single(tree.Changes));
            Assert.False(options.ContainsKey("disabled"));
            tree.Changes.Clear();
            await tree.Root.UpdateAsync([]);
            Assert.Empty(tree.Changes);
            await tree.CreateAsync(
                new()
                {
                    Id = "a:b",
                    Name = "cordis:example"
                });
            await tree.WaitAsync();
            Assert.Equal("a:b", Assert.Single(tree.Changes).Id);
            Assert.Equal(FiberState.Active, tree.Store["a:b"].Fiber!.State);
            Assert.Throws<KeyNotFoundException>(() => tree.Resolve("a:b"));
        });
    }

    [Fact]
    public async Task FileDrivenAdoptionLeavesTheEntryOwnedByItsCurrentGroup()
    {
        await using var root = new Context();
        await root.RunAsync(async ctx =>
        {
            var loader = new Loader(ctx, new StaticModuleResolver());
            loader.Builtins["example"] = new Plugin<object?>
            {
                Apply = (_, _) =>
                {
                }
            };
            var tree = new RecordingTree(ctx, loader);
            var row = new EntryOptions
            {
                Id = "x",
                Name = "cordis:example"
            };
            await tree.Root.UpdateAsync(
            [
                new()
                {
                    Id = "g",
                    Name = "cordis:group",
                    Group = true,
                    Config = new List<EntryOptions>()
                },
                row
            ]);
            await tree.WaitAsync();
            var fiber = tree.Resolve("x").Fiber!;
            var group = tree.ResolveGroup("g");
            group.Data.Add(row);
            await group.CreateAsync(row);
            await tree.Root.RemoveAsync("x");
            Assert.Same(group, tree.Resolve("x").Parent);
            Assert.Same(fiber, tree.Resolve("x").Fiber);
            Assert.Equal(FiberState.Active, fiber.State);
            await group.UpdateAsync([]);
            Assert.False(tree.Store.ContainsKey("x"));
            Assert.Empty(tree.Changes);
        });
    }

    [Fact]
    public async Task OnlyTheEntryRootReportsFiberSavesAndSelfDisposal()
    {
        await using var root = new Context();
        await root.RunAsync(async ctx =>
        {
            var loader = new Loader(ctx, new StaticModuleResolver());
            loader.Builtins["example"] = new Plugin<object?>
            {
                Apply = (_, _) =>
                {
                }
            };
            var tree = new RecordingTree(ctx, loader);
            await tree.Root.UpdateAsync(
            [
                new()
                {
                    Id = "x",
                    Name = "cordis:example",
                    Config = 1
                }
            ]);
            await tree.WaitAsync();
            var entry = tree.Resolve("x");
            var fiber = entry.Fiber!;
            await fiber.UpdateAsync(2);
            var change = Assert.Single(tree.Changes);
            Assert.Equal(1, change.Legacy!.Config);
            Assert.Equal(2, change.Options!.Config);
            tree.Changes.Clear();
            var child = fiber.Context.Plugin(
                new Plugin<object?>
                {
                    Apply = (_, _) =>
                    {
                    }
                });
            await child.WaitAsync();
            await child.UpdateAsync(3);
            await child.DisposeAsync();
            Assert.Empty(tree.Changes);
            await fiber.DisposeAsync();
            change = Assert.Single(tree.Changes);
            Assert.Same(entry.Options, change.Options);
            Assert.Equal(true, change.Options!.Disabled);
            Assert.False(change.Legacy!.ContainsKey("disabled"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrossTreeGroupMoveTransfersOwnedMembersOrLeavesBothTreesUntouched(bool collision)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var filename = Path.Combine(directory.FullName, "entries.json");
            var json = collision
                ? """[{"id":"target","name":"cordis:group","group":true,"config":[{"id":"child","name":"cordis:example","config":"existing"}]}]"""
                : """[{"id":"target","name":"cordis:group","group":true,"config":[]}]""";
            await File.WriteAllTextAsync(filename, json);
            await using var root = new Context();
            await root.RunAsync(async ctx =>
            {
                var loader = new Loader(ctx, new StaticModuleResolver(), new Uri(filename));
                Include.Register(loader);
                var activations = 0;
                loader.Builtins["example"] = new Plugin<object?>
                {
                    Apply = (_, _) => activations++
                };
                await loader.CreateAsync(
                    new()
                    {
                        Id = "file",
                        Name = "cordis:include",
                        Config = new EntryOptions
                        {
                            ["path"] = "./entries.json"
                        }
                    });
                await loader.CreateAsync(
                    new()
                    {
                        Id = "group",
                        Name = "cordis:group",
                        Group = true,
                        Config = new List<EntryOptions>()
                    });
                await loader.CreateAsync(
                    new()
                    {
                        Id = "child",
                        Name = "cordis:example",
                        Config = "moved"
                    },
                    "group");
                await loader.WaitAsync();
                var group = loader.Resolve("group");
                var child = loader.Resolve("child");
                var fiber = child.Fiber;
                var include = Assert.IsType<Include>(loader.Resolve("file").Subtree);
                var applies = activations;
                if (collision)
                {
                    var targetChild = include.Resolve("child");
                    await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        loader.UpdateAsync("group", new(), "file:target", move: true));
                    Assert.Same(group, loader.Resolve("group"));
                    Assert.Same(child, loader.Resolve("child"));
                    Assert.Same(loader.Root, group.Parent);
                    Assert.Same(targetChild, include.Resolve("child"));
                    await include.FlushWriteAsync();
                    Assert.Equal(json, await File.ReadAllTextAsync(filename));
                }
                else
                {
                    await loader.UpdateAsync("group", new(), "file:target", move: true);
                    await include.FlushWriteAsync();
                    Assert.Same(group, loader.Resolve("file:group"));
                    Assert.Same(child, loader.Resolve("file:child"));
                    Assert.Same(fiber, child.Fiber);
                    Assert.Same(include, group.Subgroup!.Tree);
                    Assert.False(loader.Store.ContainsKey("child"));
                    Assert.False(loader.Store.ContainsKey("group"));
                    var rows = ConfigurationFile.ParseEntries(await File.ReadAllTextAsync(filename), true);
                    var savedGroup = Assert.Single(Data.Entries(Assert.Single(rows).Config));
                    Assert.Equal("group", savedGroup.Id);
                    Assert.Equal("moved", Assert.Single(Data.Entries(savedGroup.Config)).Config);
                    await loader.RemoveAsync("file:group");
                    Assert.False(include.Store.ContainsKey("child"));
                    Assert.Equal(FiberState.Disposed, fiber!.State);
                    await include.FlushWriteAsync();
                    rows = ConfigurationFile.ParseEntries(await File.ReadAllTextAsync(filename), true);
                    Assert.Empty(Data.Entries(Assert.Single(rows).Config));
                }

                Assert.Equal(applies, activations);
            });
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderMigrationWaitsForTheUpdateAndCleanupUsesItsRegisteredSlot(bool occupied)
    {
        await using var root = new Context();
        await root.RunAsync(async ctx =>
        {
            var loader = new Loader(ctx, new StaticModuleResolver());
            var entered = new TaskCompletionSource();
            var resume = new TaskCompletionSource();
            var isolation = new EntryOptions
            {
                ["service"] = "target"
            };
            loader.Builtins["provider"] = new Plugin<object?>
            {
                Apply = (owner, config) =>
                {
                    owner.Provide("service", config);
                    owner.On(
                        "internal/update",
                        (_, _) =>
                        {
                            entered.SetResult();
                            return resume.Task;
                        });
                }
            };
            loader.Builtins["observer"] = new Plugin<object?>
            {
                Apply = (_, _) =>
                {
                }
            };
            await loader.CreateAsync(
                new()
                {
                    Id = "p",
                    Name = "cordis:provider",
                    Config = "original"
                });
            if (occupied)
                await loader.CreateAsync(
                    new()
                    {
                        Id = "other",
                        Name = "cordis:provider",
                        Config = "occupied",
                        ["isolate"] = isolation
                    });
            await loader.CreateAsync(
                new()
                {
                    Id = "observer",
                    Name = "cordis:observer",
                    ["isolate"] = isolation
                });
            await loader.WaitAsync();
            var target = loader.Resolve("observer").Fiber!.Context;
            var update = loader.UpdateAsync(
                "p",
                new()
                {
                    Config = "update",
                    ["isolate"] = isolation
                });
            await entered.Task;
            Assert.False(update.IsCompleted);
            Assert.Equal("original", ctx.Get("service"));
            Assert.Equal(occupied ? "occupied" : null, target.Get("service"));
            resume.SetResult();
            await update;
            Assert.Equal(occupied ? "original" : null, ctx.Get("service"));
            Assert.Equal(occupied ? "occupied" : "original", target.Get("service"));
            await loader.RemoveAsync("p");
            Assert.Null(ctx.Get("service"));
            Assert.Equal(occupied ? "occupied" : null, target.Get("service"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConfigEditDuringIsolationChangeKeepsTheOldReferenceWithItsBinding(bool available)
    {
        await using var root = new Context();
        await root.RunAsync(async ctx =>
        {
            var loader = new Loader(ctx, new StaticModuleResolver());
            var references = new List<ConfigReference<string>>();
            var providers = new List<string>();
            var notifications = 0;
            var schema = new ConfigSchema<EntryOptions>(
                    raw => ConfigResult<EntryOptions>.Success((EntryOptions)raw!),
                    ConfigDescriptor.Object(("title", ConfigDescriptor.String().Volatile())))
                .WithVolatile("title", value => (string)value["title"]!);
            loader.Builtins["provider"] = new Plugin<string>
            {
                Apply = (owner, value) => owner.Provide("service", value)
            };
            loader.Builtins["consumer"] = new Plugin<EntryOptions>
            {
                Inject = ["service"],
                Configuration = schema,
                Apply = (owner, _) =>
                {
                    references.Add(owner.Fiber.GetConfigReference<string>("title"));
                    providers.Add((string)owner.Reflect.Read("service")!);
                    owner.On("loader/volatile-update", (_, _) => ++notifications);
                }
            };

            Task<string> Provide(string realm) => loader.CreateAsync(
                new()
                {
                    Name = "cordis:provider",
                    Config = realm,
                    ["isolate"] = new EntryOptions
                    {
                        ["service"] = realm
                    }
                });

            await Provide("a");
            if (available)
                await Provide("b");
            var id = await loader.CreateAsync(
                new()
                {
                    Name = "cordis:consumer",
                    Config = new EntryOptions
                    {
                        ["title"] = "old"
                    },
                    ["isolate"] = new EntryOptions
                    {
                        ["service"] = "a"
                    }
                });
            await loader.WaitAsync();
            var entry = loader.Resolve(id);
            await entry.UpdateAsync(
                new()
                {
                    Config = new EntryOptions
                    {
                        ["title"] = "new"
                    },
                    ["isolate"] = new EntryOptions
                    {
                        ["service"] = "b"
                    }
                });
            await loader.WaitAsync();
            Assert.Equal("old", references[0].Value);
            Assert.Equal(0, notifications);
            if (!available)
            {
                Assert.Single(references);
                Assert.Equal(FiberState.Pending, entry.Fiber!.State);
                await Provide("b");
                await loader.WaitAsync();
            }

            Assert.Equal(["a", "b"], providers);
            Assert.Equal(["old", "new"], references.Select(reference => reference.Value));
        });
    }

    private sealed class RecordingTree(Context context, Loader loader) : EntryTree(context, loader, loader.BaseUri)
    {
        internal List<EntryChange> Changes
        {
            get;
        } = [];

        public override void Commit(EntryChange change) => Changes.Add(change);
    }
}
