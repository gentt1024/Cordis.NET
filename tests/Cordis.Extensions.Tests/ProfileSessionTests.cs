using Cordis.Application;
using Cordis.Loading;
using System.Threading.Channels;
using Xunit;

namespace Cordis.Extensions.Tests;

public sealed class ProfileSessionTests
{
    [Fact]
    public async Task Offline_selection_reopens_from_the_saved_graph_and_a_running_route_can_refuse_replacement()
    {
        await using var scenario = await Scenario.CreateAsync();
        var directory = scenario.Launch.Profile.Directory;
        var manifestPath = Path.Combine(directory, "package.json");
        foreach (var graph in new[] { "first", "second" })
        {
            var output = Directory.CreateDirectory(Path.Combine(scenario.Directory, graph)).FullName;
            await File.WriteAllTextAsync(
                Path.Combine(output, "package.json"),
                """{"dsh":{"bundle":{"patch":"patch.yml"}}}""");
            await File.WriteAllTextAsync(Path.Combine(output, "patch.yml"), $"- id: p\n  config: {graph}\n");
        }

        ProfileLaunch Launch()
        {
            var routes = new Dictionary<string, string>();
            return scenario.Launch with
            {
                LocalBundles = routes,
                RefreshPackageRoutesAsync = manifest =>
                {
                    if (manifest.RestoreGraphs.TryGetValue("added", out var graph))
                    {
                        var output = Path.Combine(scenario.Directory, graph);
                        if (routes.TryGetValue("added", out var previous) && previous != output)
                            throw new DeploymentRestartRequiredException("Changed package output.");
                        routes["added"] = output;
                    }

                    return Task.CompletedTask;
                }
            };
        }

        await using (var running = await ProfileSession.StartAsync(scenario.Config, Launch(), scenario.Resolver))
        {
            await PluginConfigurationOperations.CommitDeployedPackagesAsync(
                directory,
                await File.ReadAllTextAsync(manifestPath),
                [new("added", "[1,3)", true, "first")]);
            Assert.Empty(running.LoadedBundles);
            var saved = await File.ReadAllTextAsync(manifestPath);
            var original = running.Loader.Resolve("root:p").Fiber;
            var admissions = 0;
            running.ConfigurationOperations.AdmitProfileAsync = proposed =>
            {
                Assert.Equal(["added"], proposed.Composition.SelectedBundles);
                Assert.Contains("first", proposed.ConfigurationJson, StringComparison.Ordinal);
                return ++admissions == 1
                    ? Task.FromException(new InvalidOperationException("busy"))
                    : Task.CompletedTask;
            };
            Assert.Equal(
                "busy",
                (await Assert.ThrowsAsync<InvalidOperationException>(() => running.RefreshAsync())).Message);
            Assert.Equal(1, admissions);
            Assert.Same(original, running.Loader.Resolve("root:p").Fiber);
            Assert.Empty(running.SelectedBundles);
            Assert.Equal(saved, await File.ReadAllTextAsync(manifestPath));
            Assert.False((await running.RefreshAsync()).RequiresRestart);
            Assert.Equal(2, admissions);
            Assert.Equal(["added"], running.LoadedBundles);
            await scenario.ExpectAsync("first");
            var fiber = running.Loader.Resolve("root:p").Fiber;
            await PluginConfigurationOperations.CommitDeployedPackagesAsync(
                directory,
                await File.ReadAllTextAsync(manifestPath),
                [new("added", "[1,3)", true, "second")]);
            Assert.Equal("package-moved", (await running.RefreshAsync()).RestartReason);
            Assert.Same(fiber, running.Loader.Resolve("root:p").Fiber);
        }

        await using var reopened = await ProfileSession.StartAsync(scenario.Config, Launch(), scenario.Resolver);
        Assert.Equal(["added"], reopened.LoadedBundles);
        await scenario.ExpectAsync("second");
    }

    [Fact]
    public async Task Plugin_enablement_admits_the_complete_candidate_before_saving()
    {
        await using var scenario = await Scenario.CreateAsync();
        scenario.Resolver.Register(
            "other",
            new Plugin<object?>
            {
                Apply = (_, _) =>
                {
                }
            });
        await File.AppendAllTextAsync(scenario.Config, "- id: q\n  name: other\n  disabled: true\n");
        const string patch = "# personal preferences\n[]\n";
        await File.WriteAllTextAsync(scenario.ProfilePatch, patch);
        var original = await File.ReadAllTextAsync(scenario.Config);
        var manifestPath = Path.Combine(scenario.Launch.Profile.Directory, "package.json");
        var manifest = await File.ReadAllTextAsync(manifestPath);
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        var owner = session.ConfigurationOperations;
        var initial = session.Loader.Resolve("root:p").Fiber;
        owner.AdmitProfileAsync = candidate =>
        {
            var rows = ConfigurationFile.ParseEntries(candidate.ConfigurationJson, true);
            if (rows.Count(row => row.Disabled is not true) > 1)
                throw new InvalidOperationException("exclusive providers");
            return Task.CompletedTask;
        };
        var rejected = await owner.SetPluginEnabledAsync("root:q", true);
        Assert.Equal("failed", rejected.Application);
        Assert.Contains("exclusive providers", rejected.Diagnostic, StringComparison.Ordinal);
        Assert.False(rejected.Changed);
        Assert.Equal(patch, await File.ReadAllTextAsync(scenario.ProfilePatch));
        Assert.Same(initial, session.Loader.Resolve("root:p").Fiber);
        Assert.Null(session.Loader.Resolve("root:q").Fiber);

        Assert.Null((await owner.SetPluginEnabledAsync("root:p", false)).Error);
        var accepted = await owner.SetPluginEnabledAsync("root:q", true);
        Assert.Null(accepted.Error);
        Assert.True(accepted.Changed);
        Assert.Equal("applied", accepted.Application);
        Assert.True(session.Loader.Resolve("root:p").Disabled);
        Assert.NotNull(session.Loader.Resolve("root:q").Fiber);
        Assert.Contains(
            "# personal preferences",
            await File.ReadAllTextAsync(scenario.ProfilePatch),
            StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllTextAsync(scenario.Config));
        Assert.Equal(manifest, await File.ReadAllTextAsync(manifestPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Plugin_enablement_refuses_sources_changed_during_admission(bool changeBase)
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        var initial = session.Loader.Resolve("root:p").Fiber;
        var patch = await File.ReadAllTextAsync(scenario.ProfilePatch);
        var source = changeBase ? scenario.Config : scenario.ProfilePatch;
        var edited = await File.ReadAllTextAsync(source) + "# another writer\n";
        session.ConfigurationOperations.AdmitProfileAsync = _ => File.WriteAllTextAsync(source, edited);
        var result = await session.ConfigurationOperations.SetPluginEnabledAsync("root:p", false);
        Assert.Equal("profile-conflict", result.Error);
        Assert.Equal("failed", result.Application);
        Assert.Equal(edited, await File.ReadAllTextAsync(source));
        Assert.Equal(changeBase ? patch : edited, await File.ReadAllTextAsync(scenario.ProfilePatch));
        Assert.Same(initial, session.Loader.Resolve("root:p").Fiber);
    }

    [Fact]
    public async Task Candidate_applies_changed_base_with_equal_patches_and_preserves_unchanged_entries()
    {
        await using var scenario = await Scenario.CreateAsync();
        var bundle = System.IO.Directory.CreateDirectory(Path.Combine(scenario.Directory, "empty")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":\"patch.yml\"}}}");
        await File.WriteAllTextAsync(Path.Combine(bundle, "patch.yml"), "[]\n");
        scenario.Mappings.Add("empty", bundle);
        var stableApplies = 0;
        scenario.Resolver.Register(
            "stable",
            new Plugin<object?>
            {
                Apply = (_, _) => stableApplies++
            });
        const string stable = "- id: stable\n  name: stable\n";
        await File.AppendAllTextAsync(scenario.Config, stable);
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        var stableFiber = session.Loader.Resolve("root:stable").Fiber;
        await scenario.ExpectAsync("initial");
        await File.WriteAllTextAsync(scenario.Config, "- id: p\n  name: counter\n  config: approved\n" + stable);
        string? admitted = null;
        var admissions = 0;
        session.ConfigurationOperations.AdmitProfileAsync = candidate =>
        {
            admissions++;
            admitted = candidate.ConfigurationJson;
            return Task.CompletedTask;
        };
        var result = await session.ConfigurationOperations.SetBundleEnabledAsync("empty", true);
        Assert.Null(result.Error);
        Assert.Contains("approved", admitted, StringComparison.Ordinal);
        string? first = null, refreshed = null;
        await session.Context.RunAsync(ctx =>
        {
            first = ctx.Get<string>("value");
            return Task.CompletedTask;
        });
        await session.RefreshAsync();
        await session.Context.RunAsync(ctx =>
        {
            refreshed = ctx.Get<string>("value");
            return Task.CompletedTask;
        });
        Assert.Equal(new[] { "approved", "approved" }, new[] { first, refreshed });
        Assert.Equal(1, admissions);
        Assert.Same(stableFiber, session.Loader.Resolve("root:stable").Fiber);
        Assert.Equal(1, stableApplies);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Candidate_application_does_not_mark_a_later_source_as_already_applied(bool pluginEnablement)
    {
        await using var scenario = await Scenario.CreateAsync();
        var bundle = System.IO.Directory.CreateDirectory(Path.Combine(scenario.Directory, "empty")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":\"patch.yml\"}}}");
        await File.WriteAllTextAsync(Path.Combine(bundle, "patch.yml"), "[]\n");
        scenario.Mappings.Add("empty", bundle);
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        await scenario.ExpectAsync("initial");
        await File.WriteAllTextAsync(scenario.ProfilePatch, "- id: p\n  config: approved\n");
        var owner = session.ConfigurationOperations;
        var apply = owner.ReconcileCandidateAsync!;
        owner.ReconcileCandidateAsync = async (candidate, required) =>
        {
            await File.WriteAllTextAsync(scenario.ProfilePatch, "- id: p\n  config: later\n");
            return await apply(candidate, required);
        };
        var result = pluginEnablement
            ? await owner.SetPluginEnabledAsync("root:p", true)
            : await owner.SetBundleEnabledAsync("empty", true);
        Assert.True(result.Error is null, System.Text.Json.JsonSerializer.Serialize(result));
        await scenario.ExpectAsync("approved");
        await session.RefreshAsync();
        await scenario.ExpectAsync("later");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Legacy_reconciliation_remains_available_but_product_admission_requires_candidate_support(
        bool pluginEnablement)
    {
        await using var scenario = await Scenario.CreateAsync();
        var bundle = System.IO.Directory.CreateDirectory(Path.Combine(scenario.Directory, "empty")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":\"patch.yml\"}}}");
        await File.WriteAllTextAsync(Path.Combine(bundle, "patch.yml"), "[]\n");
        scenario.Mappings.Add("empty", bundle);
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        var owner = session.ConfigurationOperations;
        var reconcile = owner.ReconcileAsync!;

        Task<ConfigurationChange> Change(bool enabled) => pluginEnablement
            ? owner.SetPluginEnabledAsync("root:p", enabled)
            : owner.SetBundleEnabledAsync("empty", enabled);

        var calls = 0;
        owner.ReconcileAsync = async required =>
        {
            calls++;
            return await reconcile(required);
        };
        Assert.Null((await Change(true)).Error);
        Assert.Equal(1, calls);
        var path = pluginEnablement
            ? scenario.ProfilePatch
            : Path.Combine(scenario.Launch.Profile.Directory, "package.json");
        var before = await File.ReadAllTextAsync(path);
        owner.AdmitProfileAsync = _ => Task.CompletedTask;
        Assert.Equal("candidate-reconciliation-required", (await Change(false)).Error);
        Assert.Equal(before, await File.ReadAllTextAsync(path));
        Assert.Equal(1, calls);
        var candidateReconcile = owner.ReconcileCandidateAsync!;
        var candidateCalls = 0;
        owner.ReconcileCandidateAsync = async (candidate, required) =>
        {
            candidateCalls++;
            return await candidateReconcile(candidate, required);
        };
        Assert.Null((await Change(false)).Error);
        Assert.Equal(1, candidateCalls);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Unreadable_compatibility_data_does_not_abort_startup_or_become_rewritable()
    {
        await using var scenario = await Scenario.CreateAsync();
        var path = Path.Combine(scenario.Launch.Profile.Directory, DshProfilePolicy.CompatibilityFilename);
        System.IO.Directory.CreateDirectory(path);
        var warnings = new List<string>();
        var launch = scenario.Launch with
        {
            RuntimeIdentity = new("0.2.0-rc.2"),
            CompatibilityWarning = warnings.Add
        };
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        Assert.NotEmpty(warnings);
        Assert.False(session.ConfigurationOperations.ReadVersionCompatibility().Rewritable);
        var result =
            await session.ConfigurationOperations.SetVersionExemptionAsync("test@1.0.0", "0.2.0-rc.2", true, true);
        Assert.NotNull(result.Error);
        Assert.Equal("failed", result.Application);
        Assert.False(result.Changed);
        Assert.True(System.IO.Directory.Exists(path));
        await session.RefreshAsync();
    }

    [Fact]
    public async Task ExplicitDshAdmissionSurvivesCorruptGrantsAndRemainsInstalledAcrossRefresh()
    {
        await using var scenario = await Scenario.CreateAsync();
        var package = Path.Combine(scenario.Directory, "external-plugin");
        System.IO.Directory.CreateDirectory(package);
        var module = Path.Combine(package, "plugin.dll");
        await File.WriteAllTextAsync(module, "manifest lookup only; static test resolver owns the implementation");
        await File.WriteAllTextAsync(
            Path.Combine(package, "package.json"),
            "{\"name\":\"external-plugin\",\"version\":\"1.0.0\",\"peerDependencies\":{\"@deepseek-ai/dsh\":\"<0.1.0\"}}");
        var uri = new Uri(module).AbsoluteUri;
        int applies = 0;
        scenario.Resolver.Register(
            uri,
            new Plugin<object?>
            {
                Apply = (_, _) => applies++
            });
        await File.WriteAllTextAsync(scenario.Config, $"- id: external\n  name: {uri}\n");
        var compatibility = Path.Combine(scenario.Launch.Profile.Directory, DshProfilePolicy.CompatibilityFilename);
        const string corrupt = "{\"bad-record\":42}";
        await File.WriteAllTextAsync(compatibility, corrupt);
        var warnings = new List<string>();
        var launch = scenario.Launch with
        {
            RuntimeIdentity = new DshRuntimeIdentity("0.2.0-rc.2"),
            CompatibilityWarning = warnings.Add
        };
        await using (var session = await ProfileSession.StartAsync(scenario.Config, launch, scenario.Resolver))
        {
            Assert.Equal(0, applies);
            Assert.True(session.Loader.Resolve("root:external").Disabled);
            await File.WriteAllTextAsync(scenario.ProfilePatch, "# force profile composition refresh\n[]\n");
            await session.RefreshAsync();
            Assert.Equal(0, applies);
            Assert.True(session.Loader.Resolve("root:external").Disabled);
            Assert.Equal(corrupt, await File.ReadAllTextAsync(compatibility));
            Assert.Contains(warnings, warning => warning.Contains("compatibility", StringComparison.Ordinal));
        }

        await using var generic = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        Assert.Equal(1, applies);
        Assert.False(generic.Loader.Resolve("root:external").Disabled);
        Assert.Equal(corrupt, await File.ReadAllTextAsync(compatibility));
    }

    [Fact]
    public async Task Multiple_bundle_patches_refresh_atomically_and_publish_skip_diagnostics()
    {
        await using var scenario = await Scenario.CreateAsync();
        var bundle = Path.Combine(scenario.Directory, "multiple");
        System.IO.Directory.CreateDirectory(bundle);
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":[\"first.yml\",\"second.yml\"]}}}");
        await File.WriteAllTextAsync(Path.Combine(bundle, "first.yml"), "- id: p\n  config: first\n");
        await File.WriteAllTextAsync(Path.Combine(bundle, "second.yml"), "- id: p\n  config: second\n");
        scenario.Mappings["multiple"] = bundle;
        await File.WriteAllTextAsync(
            Path.Combine(scenario.Launch.Profile.Directory, "package.json"),
            "{\"dsh\":{\"profile\":{\"bundles\":[\"missing\",\"multiple\"]}}}");
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        await scenario.ExpectAsync("second");
        Assert.Equal(["missing", "multiple"], session.SelectedBundles);
        Assert.Equal(["multiple"], session.LoadedBundles);
        Assert.Equal("missing", Assert.Single(session.SkippedBundles).Name);
        var warnings = new List<string>();
        session.Warning += warnings.Add;
        File.Delete(Path.Combine(bundle, "second.yml"));
        await File.WriteAllTextAsync(scenario.ProfilePatch, "# trigger an owned profile refresh\n[]\n");
        await session.RefreshAsync();
        await scenario.ExpectAsync("initial");
        Assert.Empty(session.LoadedBundles);
        Assert.Equal(["missing", "multiple"], session.SkippedBundles.Select(item => item.Name));
        Assert.Equal(
            2,
            warnings.Count(message => message.Contains("skipping profile bundle", StringComparison.Ordinal)));
        await File.WriteAllTextAsync(Path.Combine(bundle, "second.yml"), "- id: p\n  config: recovered\n");
        await File.WriteAllTextAsync(scenario.ProfilePatch, "# retry\n[]\n");
        await session.RefreshAsync();
        await scenario.ExpectAsync("recovered");
        Assert.Equal(["multiple"], session.LoadedBundles);
        Assert.Equal("missing", Assert.Single(session.SkippedBundles).Name);
        Assert.False(session.RequiresRestart);
    }

    [Fact]
    public async Task Profile_refresh_proceeds_while_package_writer_lock_is_held()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        var lockPath = Path.Combine(scenario.Launch.Profile.Directory, "package.json.cordis-lock");
        await using var writerLock = new FileStream(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            1,
            FileOptions.DeleteOnClose);
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: during-install\n");
        await scenario.ExpectAsync("during-install");
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("during-install", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Unreadable_profile_input_reports_failure_and_recovers_without_rewriting_the_file()
    {
        await using var scenario = await Scenario.CreateAsync();
        var original = await File.ReadAllTextAsync(scenario.ProfilePatch);
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Error += failure => error.TrySetResult(failure);
        await session.Hmr!.RunExclusiveAsync(() =>
        {
            File.Delete(scenario.ProfilePatch);
            System.IO.Directory.CreateDirectory(scenario.ProfilePatch);
            return Task.CompletedTask;
        });
        await error.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.Hmr.RunExclusiveAsync(async () =>
        {
            System.IO.Directory.Delete(scenario.ProfilePatch);
            await File.WriteAllTextAsync(scenario.ProfilePatch, original);
        });
        await session.RefreshAsync();
        Assert.Equal(original, await File.ReadAllTextAsync(scenario.ProfilePatch));
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("initial", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Readiness_gates_watchers_and_replays_edits_made_between_boot_parse_and_registration()
    {
        await using var scenario = await Scenario.CreateAsync();
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true,
            applicationReady: ready.Task,
            prepare: _ => File.WriteAllTextAsync(scenario.ProfilePatch, "- id: p\n  config: during-boot\n"));
        await scenario.ExpectAsync("initial");
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("initial", ctx.Get("value"));
            return Task.CompletedTask;
        });
        ready.SetResult(true);
        await scenario.ExpectAsync("during-boot");
    }

    [Fact]
    public async Task Startup_interruption_cancels_queued_profile_refreshes()
    {
        await using var scenario = await Scenario.CreateAsync();
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true,
            applicationReady: ready.Task);
        await scenario.ExpectAsync("initial");
        await File.WriteAllTextAsync(scenario.ProfilePatch, "- id: p\n  config: cancelled\n");
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        ready.SetResult(true);
        Assert.False(scenario.HasApply);
    }

    [Fact]
    public async Task Dependency_only_manifest_changes_do_not_update_the_include()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        int updates = 0;
        await session.Context.RunAsync(ctx =>
        {
            ctx.On(
                "internal/update",
                (e, _) =>
                {
                    updates++;
                    return e.Next();
                },
                new EventOptions(Global: true, Prepend: true));
            return Task.CompletedTask;
        });
        await File.WriteAllTextAsync(
            Path.Combine(scenario.Launch.Profile.Directory, "package.json"),
            "{\"dependencies\":{\"added\":\"1.0.0\"},\"dsh\":{\"profile\":{}}}");
        await session.RefreshAsync();
        Assert.Equal(0, updates);
        var bundle = Path.Combine(scenario.Directory, "added");
        System.IO.Directory.CreateDirectory(bundle);
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":\"cordis.patch.yml\"}}}");
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "cordis.patch.yml"),
            "- insert:\n    - id: bundled\n      name: counter\n      disabled: true\n");
        scenario.Mappings["added"] = bundle;
        await File.WriteAllTextAsync(
            Path.Combine(scenario.Launch.Profile.Directory, "package.json"),
            "{\"dsh\":{\"profile\":{\"bundles\":[\"added\"]}}}");
        await session.RefreshAsync();
        Assert.Equal(1, updates);
        await session.RefreshAsync();
        Assert.Equal(1, updates);
        Assert.Contains(session.Loader.Entries(), entry => entry.Id.EndsWith(":bundled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unchanged_inactive_entries_are_warned_while_an_unrelated_edit_applies()
    {
        await using var scenario = await Scenario.CreateAsync();
        await File.AppendAllTextAsync(scenario.Config, "- id: missing\n  name: missing-module\n");
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        var warnings = new List<string>();
        session.Warning += warnings.Add;
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: edited\n");
        await session.RefreshAsync();
        await scenario.ExpectAsync("edited");
        Assert.Contains(warnings, warning => warning.Contains("missing (missing-module)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Real_profile_and_home_watches_reapply_precedence_and_recover_from_malformed_input()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        Assert.NotNull(session.Hmr);
        await session.Context.RunAsync(ctx =>
        {
            Assert.Same(session.Hmr, ctx.Get("hmr"));
            Assert.IsType<ProfileLaunch>(ctx.Get("profileContext"));
            return Task.CompletedTask;
        });
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: profile\n");
        await scenario.ExpectAsync("profile");
        await scenario.WriteAsync(session, scenario.HomePatch, "- id: p\n  config: home\n");
        await scenario.ExpectAsync("home");
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Error += failure => error.TrySetResult(failure);
        await scenario.WriteAsync(session, scenario.HomePatch, "invalid: [");
        await error.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("home", ctx.Get("value"));
            return Task.CompletedTask;
        });
        await scenario.WriteAsync(session, scenario.HomePatch, "[]\n");
        await scenario.ExpectAsync("profile");
        // Include re-reads must use the successful current profile overlays.
        await scenario.WriteAsync(session, scenario.Config, "- id: p\n  name: counter\n  config: changed-file\n");
        await session.RefreshAsync();
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("profile", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Include_watch_keeps_old_tree_after_invalid_structure_and_recovers()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Error += failure => error.TrySetResult(failure);
        await scenario.WriteAsync(session, scenario.Config, "not: an-entry-array\n");
        await error.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("initial", ctx.Get("value"));
            return Task.CompletedTask;
        });
        await scenario.WriteAsync(session, scenario.Config, "- id: p\n  name: counter\n  config: recovered\n");
        await scenario.ExpectAsync("recovered");
    }

    [Fact]
    public async Task Bundle_list_change_reconciles_available_modules_without_restart()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("initial");
        var bundle = Path.Combine(scenario.Directory, "new-bundle");
        System.IO.Directory.CreateDirectory(bundle);
        await File.WriteAllTextAsync(
            Path.Combine(bundle, "package.json"),
            "{\"dsh\":{\"bundle\":{\"patch\":\"cordis.patch.yml\"}}}");
        await File.WriteAllTextAsync(Path.Combine(bundle, "cordis.patch.yml"), "- id: p\n  config: new-bundle\n");
        scenario.Mappings["new"] = bundle;
        var admissions = 0;
        session.ConfigurationOperations.AdmitProfileAsync = candidate =>
        {
            Assert.Equal(["new"], candidate.Composition.SelectedBundles);
            admissions++;
            return Task.CompletedTask;
        };
        await scenario.WriteAsync(
            session,
            Path.Combine(scenario.Launch.Profile.Directory, "package.json"),
            "{\"dsh\":{\"profile\":{\"bundles\":[\"new\"]}}}");
        await scenario.ExpectAsync("new-bundle");
        Assert.Equal(1, admissions);
        Assert.False(session.RequiresRestart);
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("new-bundle", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Deployment_refresh_accepts_additions_and_requests_restart_before_remapping_live_code()
    {
        await using var scenario = await Scenario.CreateAsync();
        var package = Path.Combine(scenario.Directory, "package");
        var extra = Path.Combine(scenario.Directory, "extra");
        System.IO.Directory.CreateDirectory(package);
        System.IO.Directory.CreateDirectory(extra);
        var entry = new DeploymentEntry(
            "counter",
            package,
            "1",
            Path.Combine(package, "package.json"),
            DeploymentPackageScope.Installation);
        var generation = new DeploymentGeneration(
            Path.Combine(scenario.Launch.Home, "profiles"),
            scenario.Launch.Profile.Directory,
            [entry]);
        var packages = new DeploymentPackageResolver(generation, native: (_, _) => package);
        var modules = new DeploymentModuleResolver(packages, scenario.Resolver).Register(package, ".", "counter");
        var next = generation;
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            modules,
            refreshDeployment: () => Task.FromResult(next));
        await scenario.ExpectAsync("initial");
        next = new(
            generation.ProfilesDirectory,
            generation.ProfileDirectory,
            [entry, new("extra", extra, "1", Path.Combine(extra, "package.json"), DeploymentPackageScope.Profile)]);
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: additive\n");
        await session.RefreshAsync();
        await scenario.ExpectAsync("additive");
        Assert.Same(next, packages.Generation);
        var accepted = next;
        next = new(
            generation.ProfilesDirectory,
            generation.ProfileDirectory,
            [
                entry with
                {
                    Directory = extra
                }
            ]);
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: blocked-remap\n");
        await session.RefreshAsync();
        Assert.True(session.RequiresRestart);
        Assert.Same(accepted, packages.Generation);
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("additive", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Nested_include_files_are_watched_and_unchanged_manual_refresh_does_not_restart()
    {
        await using var scenario = await Scenario.CreateAsync();
        var nested = Path.Combine(scenario.Directory, "nested.yml");
        await File.WriteAllTextAsync(nested, "- id: p\n  name: counter\n  config: nested\n");
        await File.WriteAllTextAsync(
            scenario.Config,
            "- id: nested\n  name: cordis:include\n  config:\n    path: nested.yml\n");
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.ExpectAsync("nested");
        await session.RefreshAsync();
        await session.RefreshAsync();
        Assert.False(scenario.HasApply);
        await scenario.WriteAsync(session, nested, "- id: p\n  name: counter\n  config: nested-updated\n");
        await scenario.ExpectAsync("nested-updated");
    }

    [Fact]
    public async Task Hmr_disabled_has_no_automatic_watch_but_manual_refresh_works()
    {
        await using var scenario = await Scenario.CreateAsync();
        await using var session = await ProfileSession.StartAsync(scenario.Config, scenario.Launch, scenario.Resolver);
        await scenario.ExpectAsync("initial");
        Assert.Null(session.Hmr);
        await session.Context.RunAsync(ctx =>
        {
            Assert.Null(ctx.Get("hmr"));
            return Task.CompletedTask;
        });
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: manual\n");
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("initial", ctx.Get("value"));
            return Task.CompletedTask;
        });
        await session.RefreshAsync();
        await scenario.ExpectAsync("manual");
        await session.Context.RunAsync(ctx =>
        {
            Assert.Equal("manual", ctx.Get("value"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Disposal_from_own_reload_queue_does_not_wait_on_itself()
    {
        await using var scenario = await Scenario.CreateAsync();
        var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            enableHmr: true);
        await session.Hmr!
            .RunExclusiveAsync(async () => await session.DisposeAsync())
            .WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.RefreshAsync());
    }

    [Fact]
    public async Task Apply_lease_prepares_the_effective_root_and_reports_postcommit_publication_separately()
    {
        await using var scenario = await Scenario.CreateAsync();
        var reject = true;
        var publishes = 0;
        var releases = 0;
        var proposals = new List<string>();
        ProfileApplyRequest? last = null;
        var launch = scenario.Launch with
        {
            PrepareApplyAsync = request =>
            {
                last = request;
                var row = Assert.Single(
                    ConfigurationFile.ParseEntries(request.Candidate!.ConfigurationJson, true),
                    entry => entry.Id == "p");
                proposals.Add((string)row.Config!);
                if (reject)
                    throw new InvalidOperationException("busy");
                return Task.FromResult<IProfileApplyLease>(
                    new TestLease(
                        () =>
                        {
                            publishes++;
                            throw new IOException("browser notification");
                        },
                        () => releases++));
            }
        };
        var errors = new List<Exception>();
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            launch,
            scenario.Resolver,
            diagnostic: errors.Add);
        var original = session.Loader.Resolve("root:p").Fiber;
        await File.WriteAllTextAsync(scenario.HomePatch, "- id: p\n  config: changed\n");
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => session.RefreshAsync());
        Assert.Equal("busy", refused.Message);
        Assert.Same(original, session.Loader.Resolve("root:p").Fiber);
        Assert.Equal((0, 0), (publishes, releases));
        reject = false;
        await session.RefreshAsync();
        await scenario.ExpectAsync("changed");
        Assert.Equal(new[] { "changed", "changed" }, proposals);
        Assert.Equal(ProfileApplyKind.Configuration, last!.Kind);
        Assert.Equal((1, 1), (publishes, releases));
        Assert.Contains(errors, e => e.InnerException?.Message == "browser notification");

        var edit = await session.ConfigurationOperations.SetPluginEnabledAsync("root:p", false);
        Assert.Equal("applied", edit.Application);
        Assert.True(session.Loader.Resolve("root:p").Disabled);
        Assert.Equal(
            true,
            Assert.Single(ConfigurationFile.ParseEntries(last.Candidate!.ConfigurationJson, true)).Disabled);
        Assert.Equal((2, 2), (publishes, releases));

        await File.AppendAllTextAsync(scenario.Config, "- id: broken\n  name: missing-plugin\n");
        await Assert.ThrowsAsync<StartupException>(() => session.RefreshAsync());
        Assert.Equal((2, 3), (publishes, releases));
    }

    [Fact]
    public async Task Watch_and_module_changes_hold_the_lease_through_apply_and_release_after_failure()
    {
        await using var scenario = await Scenario.CreateAsync();
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<string>();
        var held = false;
        var reject = false;
        var launch = scenario.Launch with
        {
            PrepareApplyAsync = request =>
            {
                if (reject && request.Kind == ProfileApplyKind.Modules)
                    throw new InvalidOperationException("busy");
                Assert.False(held);
                held = true;
                return Task.FromResult<IProfileApplyLease>(
                    new TestLease(
                        () =>
                        {
                            if (request.Kind == ProfileApplyKind.Modules)
                                events.Add("published");
                            else if (request.Paths.Count > 0 &&
                                     request.Candidate!.ConfigurationJson.Contains("watched", StringComparison.Ordinal))
                                published.TrySetResult();
                        },
                        () =>
                        {
                            held = false;
                            if (request.Kind == ProfileApplyKind.Modules)
                                events.Add("released");
                        }));
            }
        };
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            launch,
            scenario.Resolver,
            enableHmr: true);
        await scenario.WriteAsync(session, scenario.ProfilePatch, "- id: p\n  config: watched\n");
        await published.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await scenario.ExpectAsync("watched");

        var file = Path.Combine(scenario.Directory, "module.dll");
        var hmr = session.Hmr!;
        hmr.Reloaded += _ => events.Add("reloaded");
        var fail = true;
        hmr.RegisterModule(
            file,
            () =>
            {
                Assert.True(held);
                events.Add("replace");
                return fail ? Task.FromException(new IOException("replacement")) : Task.CompletedTask;
            });
        reject = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => hmr.NotifyChangedAsync(file));
        Assert.Empty(events);
        reject = false;
        await Assert.ThrowsAsync<IOException>(() => hmr.NotifyChangedAsync(file));
        Assert.Equal(new[] { "replace", "released" }, events);
        events.Clear();
        fail = false;
        await hmr.NotifyChangedAsync(file);
        Assert.Equal(new[] { "replace", "published", "reloaded", "released" }, events);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_successful_module_reload_is_reported_when_the_next_module_fails(
        bool withLease,
        bool observerFails)
    {
        await using var scenario = await Scenario.CreateAsync();
        await File.AppendAllTextAsync(scenario.Config, "- id: b\n  name: second\n");
        var second = new Plugin<object?>
        {
            Apply = (_, _) =>
            {
            }
        };
        scenario.Resolver.Register("second", second);
        var events = new List<string>();
        var launch = scenario.Launch with
        {
            PrepareApplyAsync = withLease
                ? request => Task.FromResult<IProfileApplyLease>(
                    new TestLease(() => Record(request, "published"), () => Record(request, "released")))
                : null
        };
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            launch,
            scenario.Resolver,
            enableHmr: true);
        var loader = session.Loader;
        var hmr = session.Hmr!;
        var first = loader.Resolve("root:p").Module!.Plugin;
        var replacement = new Plugin<string>
        {
            Apply = (ctx, _) => ctx.Provide("value", "v2")
        };
        var failure = new InvalidOperationException("second module failed to activate");
        var broken = new Plugin<object?>
        {
            Apply = (_, _) => throw failure
        };
        var shared = Path.Combine(scenario.Directory, "shared.dll");
        hmr.RegisterModule(
            Path.Combine(scenario.Directory, "a.dll"),
            () => loader.ReplacePluginAsync(first, replacement),
            [shared]);
        hmr.RegisterModule(
            Path.Combine(scenario.Directory, "b.dll"),
            () => loader.ReplacePluginAsync(second, broken),
            [shared]);
        var notificationFailure = new IOException("reload observer failed");
        var diagnostics = new List<Exception>();
        hmr.Error += diagnostics.Add;
        hmr.Changed += path => events.Add(Path.GetFileName(path));
        hmr.Reloaded += path =>
        {
            events.Add(Path.GetFileName(path));
            if (observerFails)
                throw notificationFailure;
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            hmr.NotifyChangedAsync([shared, Path.Combine(scenario.Directory, "unrelated.dll")]));

        Assert.Same(failure, error);
        Assert.Same(replacement, loader.Resolve("root:p").Module!.Plugin);
        Assert.Equal(FiberState.Active, loader.Resolve("root:p").Fiber!.State);
        Assert.Same(second, loader.Resolve("root:b").Module!.Plugin);
        Assert.Equal(FiberState.Active, loader.Resolve("root:b").Fiber!.State);
        Assert.Equal(withLease ? new[] { "a.dll", "released" } : new[] { "a.dll" }, events);
        if (observerFails)
            Assert.Same(notificationFailure, Assert.Single(diagnostics).InnerException);

        void Record(ProfileApplyRequest request, string outcome)
        {
            if (request.Kind == ProfileApplyKind.Modules)
                events.Add(outcome);
        }
    }

    private sealed class TestLease(Action commit, Action release) : IProfileApplyLease
    {
        public Task CommittedAsync()
        {
            commit();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            release();
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Withdrawing_a_provider_reports_a_waiting_consumer_and_replacement_reactivates_it(bool required)
    {
        await using var scenario = await Scenario.CreateAsync();
        await File.AppendAllTextAsync(
            scenario.Config,
            "- id: consumer\n  name: consumer\n- id: replacement\n  name: counter\n  config: next\n  disabled: true\n");
        var values = new List<string?>();
        scenario.Resolver.Register(
            "consumer",
            new Plugin<object?>
            {
                Inject = ["value"],
                Apply = (ctx, _) => values.Add(ctx.Get<string>("value"))
            });
        await using var session = await ProfileSession.StartAsync(
            scenario.Config,
            scenario.Launch,
            scenario.Resolver,
            required: required
                ? new HashSet<string>
                {
                    "consumer"
                }
                : null);
        Assert.Equal(new[] { "initial" }, values);

        var disabled = await session.ConfigurationOperations.SetPluginEnabledAsync("root:p", false);
        Assert.True(disabled.Changed);
        Assert.Equal(FiberState.Pending, session.Loader.Resolve("root:consumer").Fiber!.State);
        if (required)
        {
            Assert.Equal("failed", disabled.Application);
            Assert.Contains("waiting for service: value", disabled.Diagnostic, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("applied", disabled.Application);
            var warning = Assert.Single(disabled.Warnings!);
            Assert.Equal("root:consumer", warning.Id);
            Assert.False(warning.Required);
            Assert.Null(warning.Error);
            Assert.Equal(FiberState.Pending, warning.State);
            Assert.Equal(["value"], warning.Missing);
        }

        var enabled = await session.ConfigurationOperations.SetPluginEnabledAsync("root:replacement", true);
        Assert.Equal("applied", enabled.Application);
        Assert.Equal(FiberState.Active, session.Loader.Resolve("root:consumer").Fiber!.State);
        Assert.Equal(new[] { "initial", "next" }, values);
    }

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly Channel<string> values = Channel.CreateUnbounded<string>();

        public required string Directory
        {
            get;
            init;
        }

        public required string Config
        {
            get;
            init;
        }

        public required ProfileLaunch Launch
        {
            get;
            init;
        }

        public required Dictionary<string, string> Mappings
        {
            get;
            init;
        }

        public StaticModuleResolver Resolver
        {
            get;
        } = new();

        public string ProfilePatch => Path.Combine(Launch.Profile.Directory, "cordis.patch.yml");
        public string HomePatch => Path.Combine(Launch.Home, "cordis.patch.yml");
        public bool HasApply => values.Reader.TryPeek(out _);

        public static async Task<Scenario> CreateAsync()
        {
            var directory = System.IO.Directory.CreateTempSubdirectory("cordis-profile-session-").FullName;
            var home = Path.Combine(directory, "home");
            var profile = Path.Combine(home, "profiles", "test");
            Profiles.Initialize(profile, []);
            var mappings = new Dictionary<string, string>(StringComparer.Ordinal);
            var loaded = await Profiles.LoadAsync(profile, mappings);
            var config = Path.Combine(directory, "cordis.yml");
            await File.WriteAllTextAsync(config, "- id: p\n  name: counter\n  config: initial\n");
            var scenario = new Scenario
            {
                Directory = directory,
                Config = config,
                Mappings = mappings,
                Launch = new(loaded, home, [], mappings)
            };
            scenario.Resolver.Register(
                "counter",
                new Plugin<string>
                {
                    Apply = (ctx, config) =>
                    {
                        ctx.Provide("value", config);
                        scenario.values.Writer.TryWrite(config);
                    }
                });
            return scenario;
        }

        public async Task ExpectAsync(string expected)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await values.Reader.ReadAsync(timeout.Token) != expected)
            {
            }
        }

        public Task WriteAsync(ProfileSession session, string path, string contents) =>
            session.Hmr is { } hmr
                ? hmr.RunExclusiveAsync(() => File.WriteAllTextAsync(path, contents))
                : File.WriteAllTextAsync(path, contents);

        public ValueTask DisposeAsync()
        {
            System.IO.Directory.Delete(Directory, true);
            return ValueTask.CompletedTask;
        }
    }
}
