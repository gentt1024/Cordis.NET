using Cordis.Application;
using Cordis.Loading;
using Cordis;
using Xunit;

namespace Cordis.Composition.Tests;

public sealed class IncludeJournalTests
{
    private const string One = """[{"id":"a","name":"example","config":"one"}]""";

    [Fact]
    public async Task File_refresh_starts_unrelated_rows_while_removed_row_finishes_cleanup()
    {
        var cleaning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolver = new StaticModuleResolver()
            .Register(
                "old",
                new Plugin<object?>
                {
                    Apply = (ctx, _) => ctx.Effect(() => new Cleanup(async () =>
                    {
                        cleaning.SetResult();
                        await release.Task;
                    }))
                })
            .Register(
                "other",
                new Plugin<object?>
                {
                    Apply = (_, _) => started.SetResult()
                });
        await using var app = await Fixture.Open("""[{"id":"old","name":"old"}]""", resolver: resolver);
        await File.WriteAllTextAsync(app.FilePath, """[{"id":"new","name":"other"}]""");
        var refresh = app.Include.RefreshAsync();
        try
        {
            await cleaning.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(refresh.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await refresh;
        }

        Assert.Empty(app.Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Independent_file_and_runtime_edits_merge_in_either_order(bool refreshFirst)
    {
        await using var app = await Fixture.Open(One);
        await File.WriteAllTextAsync(app.FilePath, """[{"id":"a","name":"example","config":"one","fromFile":true}]""");

        Task Update() => app.Include.UpdateAsync(
            "a",
            new()
            {
                Config = "runtime"
            });

        if (refreshFirst)
            await Task.WhenAll(app.Include.RefreshAsync(), Update());
        else
            await Task.WhenAll(Update(), app.Include.RefreshAsync());
        await app.Include.FlushWriteAsync();
        var row = Assert.Single(await ConfigurationFile.ReadEntriesAsync(app.FilePath));
        Assert.Equal("runtime", row.Config);
        Assert.Equal(true, row["fromFile"]);
        Assert.Equal("runtime", app.Include.Resolve("a").Fiber!.EffectiveConfig);
    }

    [Fact]
    public async Task File_wins_only_conflicting_fields_and_reports_the_entry_and_key()
    {
        await using var app = await Fixture.Open(One);
        await File.WriteAllTextAsync(app.FilePath, """[{"id":"a","name":"example","config":"external"}]""");
        await app.Include.UpdateAsync(
            "a",
            new()
            {
                Config = "runtime",
                ["newField"] = true
            });
        await app.Include.FlushWriteAsync();
        var row = Assert.Single(await ConfigurationFile.ReadEntriesAsync(app.FilePath));
        Assert.Equal("external", row.Config);
        Assert.Equal(true, row["newField"]);
        Assert.Equal("external", app.Include.Resolve("a").Fiber!.EffectiveConfig);
        Assert.Contains(
            app.Diagnostics,
            error => error.Message.Contains("entry a key \"config\"") && error.Message.Contains("file wins"));
    }

    [Fact]
    public async Task Matching_file_and_runtime_numbers_preserve_file_format_and_emit_no_conflict()
    {
        await using var app = await Fixture.Open(One);
        const string external = """[  {"id":"a","name":"example","config":{"value":2}}  ]""";
        await File.WriteAllTextAsync(app.FilePath, external);
        // A CLR int and JSON's parsed long represent the same configuration number.
        await app.Include.UpdateAsync(
            "a",
            new()
            {
                Config = new EntryOptions
                {
                    ["value"] = 2
                }
            });
        await app.Include.FlushWriteAsync();
        Assert.Equal(external, await File.ReadAllTextAsync(app.FilePath));
        Assert.DoesNotContain(
            app.Diagnostics,
            error => error.Message.Contains("conflict", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Missing_then_invalid_file_keeps_unsaved_edits_until_recovery()
    {
        await using var app = await Fixture.Open(One);
        File.Delete(app.FilePath);
        await app.Include.UpdateAsync(
            "a",
            new()
            {
                Config = "runtime"
            });
        var missing = await Assert.ThrowsAsync<IOException>(() => app.Include.FlushWriteAsync());
        Assert.Contains("unsaved changes", missing.Message);
        Assert.False(File.Exists(app.FilePath));
        Assert.Equal("runtime", app.Include.Resolve("a").Fiber!.EffectiveConfig);

        await File.WriteAllTextAsync(app.FilePath, "{");
        var invalid = await Assert.ThrowsAsync<FormatException>(() => app.Include.RefreshAsync());
        Assert.Contains("parse", invalid.Message);
        Assert.Equal("{", await File.ReadAllTextAsync(app.FilePath));
        await File.WriteAllTextAsync(
            app.FilePath,
            """[{"id":"a","name":"example","config":"one"},{"id":"b","name":"example"}]""");
        await app.Include.RefreshAsync();
        var rows = await ConfigurationFile.ReadEntriesAsync(app.FilePath);
        Assert.Equal("runtime", rows[0].Config);
        Assert.Equal("b", rows[1].Id);
        Assert.Equal(FiberState.Active, app.Include.Resolve("b").Fiber!.State);
        await app.Include.FlushWriteAsync();
    }

    [Fact]
    public async Task Rename_retry_checks_the_file_again_before_replacing_it()
    {
        const string external = """[{"id":"a","name":"example","config":"external"}]""";
        await using var app = await Fixture.Open(One);
        var replace = app.Include.ReplaceFileAsync;
        var attempts = 0;
        app.Include.ReplaceFileAsync = async (temp, target) =>
        {
            if (++attempts == 1)
            {
                await File.WriteAllTextAsync(target, external);
                throw new UnauthorizedAccessException("busy");
            }

            await replace(temp, target);
        };
        await app.Include.UpdateAsync(
            "a",
            new()
            {
                Config = "runtime"
            });
        await app.Include.FlushWriteAsync();
        Assert.Equal(external, await File.ReadAllTextAsync(app.FilePath));
        Assert.Equal("external", app.Include.Resolve("a").Fiber!.EffectiveConfig);
        Assert.Contains(app.Diagnostics, error => error.Message.Contains("file wins"));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(app.FilePath)!, "*.tmp"));
    }

    [Fact]
    public async Task An_edit_during_a_failed_replace_is_merged_after_the_failed_batch()
    {
        await using var app = await Fixture.Open(One);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("destination unavailable");
        var replace = app.Include.ReplaceFileAsync;
        app.Include.ReplaceFileAsync = async (_, _) =>
        {
            entered.TrySetResult();
            await release.Task;
            throw failure;
        };
        try
        {
            await app.Include.UpdateAsync(
                "a",
                new()
                {
                    Config = "first",
                    ["keep"] = true
                });
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await app.Include.UpdateAsync(
                "a",
                new()
                {
                    Config = "latest"
                });
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => app.Include.FlushWriteAsync()));
        Assert.Equal(One, await File.ReadAllTextAsync(app.FilePath));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(app.FilePath)!, "*.tmp"));
        app.Include.ReplaceFileAsync = replace;
        await app.Include.FlushWriteAsync();
        var row = Assert.Single(await ConfigurationFile.ReadEntriesAsync(app.FilePath));
        Assert.Equal("latest", row.Config);
        Assert.Equal(true, row["keep"]);
    }

    [Fact]
    public async Task Patch_keys_and_inserted_rows_are_written_to_the_containing_include_only()
    {
        const string root = """
                            [{"id":"child","name":"cordis:include","config":{"path":"./inner.json","patches":[
                              {"id":"a","disabled":true},{"id":"g","insert":[{"id":"b","name":"example","config":"inserted"}]}
                            ]}}]
                            """;
        const string inner =
            """[{"id":"g","name":"cordis:group","group":true,"config":[{"id":"a","name":"example","config":"one"}]}]""";
        await using var app = await Fixture.Open(root, inner);
        var child = Assert.IsType<Include>(app.Include.Resolve("child").Subtree);
        await child.UpdateAsync(
            "a",
            new()
            {
                Disabled = false
            });
        await child.UpdateAsync(
            "b",
            new()
            {
                Config = "edited"
            });
        await child.FlushWriteAsync();
        // The legacy write hook persists nested row metadata through the same insert owner.
        await child.Context.RunAsync(_ =>
        {
            child.Resolve("b").Options["label"] = "nested";
            child.Write();
            return Task.CompletedTask;
        });
        await child.FlushWriteAsync();
        await app.Include.FlushWriteAsync();
        Assert.Equal(
            inner,
            await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(app.FilePath)!, "inner.json")));
        var saved = Assert.Single(await ConfigurationFile.ReadEntriesAsync(app.FilePath));
        var patches = Data.Entries(Assert.IsType<EntryOptions>(saved.Config)["patches"]);
        Assert.Equal(false, patches[0].Disabled);
        var inserted = Assert.Single(Data.Entries(patches[1]["insert"]));
        Assert.Equal("edited", inserted.Config);
        Assert.Equal("nested", inserted["label"]);
        Assert.Equal("one", child.Resolve("a").Fiber!.EffectiveConfig);
        Assert.Equal("edited", child.Resolve("b").Fiber!.EffectiveConfig);
    }

    [Fact]
    public async Task Reload_preserves_anonymous_fiber_and_external_formatting_until_a_real_edit()
    {
        const string anonymous = """{"name":"example","config":"unchanged"}""";
        await using var app = await Fixture.Open($"[{anonymous},{{\"id\":\"b\",\"name\":\"example\"}}]");
        var row = app.Include.Root.Data[0];
        var fiber = app.Include.Resolve(row.Id).Fiber;
        var edited = $"[\n    {anonymous}\n]\n";
        await File.WriteAllTextAsync(app.FilePath, edited);
        await app.Include.RefreshAsync();
        Assert.Same(fiber, app.Include.Resolve(row.Id).Fiber);
        Assert.False(app.Include.Store.ContainsKey("b"));
        Assert.Equal(edited, await File.ReadAllTextAsync(app.FilePath));
        await app.Include.UpdateAsync(
            row.Id,
            new()
            {
                Config = "saved"
            });
        await app.Include.StopAsync();
        var saved = Assert.Single(await ConfigurationFile.ReadEntriesAsync(app.FilePath));
        Assert.Equal(row.Id, saved.Id);
        Assert.Equal("saved", saved.Config);
    }

    private sealed class Cleanup(Func<Task> finish) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(finish());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("cordis-journal-");
        private readonly Context context = new();
        internal string FilePath => Path.Combine(directory.FullName, "root.json");

        internal Include Include
        {
            get;
            private set;
        } = null!;

        internal List<Exception> Diagnostics
        {
            get;
        } = [];

        internal static async Task<Fixture> Open(
            string source,
            string? inner = null,
            StaticModuleResolver? resolver = null)
        {
            var app = new Fixture();
            try
            {
                await File.WriteAllTextAsync(app.FilePath, source);
                if (inner is not null)
                    await File.WriteAllTextAsync(Path.Combine(app.directory.FullName, "inner.json"), inner);
                await app.context.RunAsync(async ctx =>
                {
                    resolver ??= new StaticModuleResolver().Register(
                        "example",
                        new Plugin<object?>
                        {
                            Apply = (_, _) =>
                            {
                            }
                        });
                    var loader = new Loader(ctx, resolver, diagnostic: app.Diagnostics.Add);
                    app.Include = await ApplicationBoot.MountAsync(loader, app.FilePath);
                });
                return app;
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.DisposeAsync();
            }
            finally
            {
                directory.Delete(true);
            }
        }
    }
}
