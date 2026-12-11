using Cordis.Application;
using Cordis.Clr.Toolchain;
using Cordis.Loading;
using Cordis.Management;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Cordis;
using Cordis.Clr;

var automatic = args[0] == "automatic";
var feed = args[1];
var dotnet = args[2];
var output = args[3];
var root = Directory.GetCurrentDirectory();
var author = Path.Combine(root, "Author");
var other = Path.Combine(root, "Other");
var pointer = Path.Combine(
    author,
    "obj",
    "cordis-local",
    "WorkflowPlugin.csproj",
    "Debug",
    "net11.0",
    "portable",
    "current");
var intermediate = Path.Combine(author, "obj", "Debug", "net11.0");
var profile = Path.Combine(root, "profile");
var config = Path.Combine(root, "cordis.yml");
var source = Path.Combine(author, "Entry.cs");
var template = File.ReadAllText(source);
var samples = new List<object>();
var traces = new ConcurrentQueue<Reconciliation>();
using var listener = new ActivityListener
{
    ShouldListenTo = x => x.Name == "Cordis.Extensions.Hmr",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
    ActivityStopped = activity =>
    {
        if (activity.OperationName != "complete.reconcile" || activity.GetTagItem("file.path") is not string path)
            return;
        var dequeued = activity.Events.SingleOrDefault(x => x.Name == "dequeued");
        if (dequeued.Name is not null)
            traces.Enqueue(
                new(
                    activity.Id!,
                    path,
                    activity.StartTimeUtc,
                    dequeued.Timestamp.UtcDateTime,
                    activity.StartTimeUtc + activity.Duration));
    }
};
ActivitySource.AddActivityListener(listener);
Profiles.Initialize(profile, []);
File.WriteAllText(config, "[]\n");
bool failPrimaryPolicy = false;
var policy = new LocalSourcePolicy(
    root,
    (access, _) =>
    {
        if (failPrimaryPolicy && access.SourceRoot == author)
            throw new TimeoutException("The fixture's author policy is temporarily unavailable");
        return Task.FromResult(access.SourceRoot == author || access.SourceRoot == other);
    });
await using var resolver = new ClrModuleResolver(Path.Combine(root, "shadow"));
using var toolchain =
    await DotnetPluginToolchain.OpenForRunAsync(profile, resolver, [feed], policy, dotnetCommand: dotnet);
var install = new Dictionary<string, string>();
var holdNextApply = 0;
string? identityBeforeHeldApply = null;
var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var launch = new ProfileLaunch(
    await Profiles.LoadAsync(profile, install, toolchain.Bundles),
    root,
    [],
    install,
    toolchain.Bundles)
{
    CompatibilityPackageName = DotnetPluginToolchain.NormalizeCompatibilityPackageName,
    ManifestLocator = toolchain.LocateManifest,
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync,
    GetLocalBuildPointersAsync = automatic ? toolchain.GetLocalBuildPointersAsync : null,
    PrepareApplyAsync = automatic ? PrepareApplyAsync : null
};

// Each mode starts with a new author project directory and a restored, otherwise empty obj.
// Both use the same SDK, package cache and machine; these are project-cold builds.
var cold = await BuildAsync("initial", expectSuccess: true);
samples.Add(
    new
    {
        label = "project-cold",
        buildMs = cold
    });
await using var session = await ProfileSession.StartAsync(
    config,
    launch,
    resolver,
    enableHmr: true,
    required: new HashSet<string>
    {
        "workflowplugin"
    });
session.Error += error => Console.Error.WriteLine(error);
PluginManager manager = null!;
await session.Context.RunAsync(ctx =>
{
    manager = new PluginManager(ctx, session.ConfigurationOperations, (_, _) => Task.FromResult(true), toolchain)
    {
        LocalSourceSubject = _ => "development"
    };
    return Task.CompletedTask;
});
await SelectAsync(author);
Check(await ValueAsync() == "v1", "Initial link was not active");
if (automatic)
{
    await CheckCopiedProfileAsync();
    var otherCold = await BuildAsync("initial-other", expectSuccess: true, other);
    samples.Add(
        new
        {
            label = "project-cold-other",
            buildMs = otherCold
        });
    await SelectAsync(other);
    Check(await ValueAsync("other-probe") == "v1", "Second link was not active");
    await session.Hmr!.RunExclusiveAsync(async () =>
    {
        var selected = PackageManifest.Read(Path.Combine(profile, "package.json"));
        var pointers = await toolchain.GetLocalBuildPointersAsync(selected);
        Check(
            pointers.Count == 2 && pointers.Values.Contains(author) && pointers.Values.Contains(other),
            "Expected exactly the two selected, eligible projects");
        try
        {
            failPrimaryPolicy = true;
            var remaining = await toolchain.GetLocalBuildPointersAsync(selected);
            Check(
                remaining.Count == 1 && remaining.Values.Single() == other,
                "One failing policy removed an unrelated project's eligibility");
        }
        finally
        {
            failPrimaryPolicy = false;
        }
    });
}

var savedProfile = File.ReadAllBytes(Path.Combine(profile, "package.json"));

foreach (var next in automatic ? new[] { "v2", "v3", "v4" } : new[] { "v2" })
{
    var previous = await ValueAsync();
    var previousFiber = session.Loader.Resolve("root:workflowplugin").Fiber!;
    var oldIdentity = File.ReadAllText(pointer);
    File.WriteAllText(source, template.Replace("\"v1\"", $"\"{next}\"", StringComparison.Ordinal));
    var started = DateTime.UtcNow;
    // Poll alongside the build: the new service may already be visible before dotnet exits.
    var build = BuildAsync("changed-" + next, expectSuccess: true);
    DateTime visible;
    if (automatic)
    {
        var observation = WaitForValueAsync(next);
        await Task.WhenAll(build, observation);
        visible = await observation;
    }
    else
    {
        await build;
        Check(
            await ValueAsync() == previous && ReferenceEquals(
                previousFiber,
                session.Loader.Resolve("root:workflowplugin").Fiber),
            "The default Host replaced the active implementation without an explicit refresh");
        await session.RefreshAsync();
        visible = await WaitForValueAsync(next);
    }

    var identity = File.ReadAllText(pointer);
    Check(
        identity != oldIdentity && !ReferenceEquals(previousFiber, session.Loader.Resolve("root:workflowplugin").Fiber),
        "Changed output retained the old implementation");
    var before = ProbeTime("before");
    var after = ProbeTime("after");
    var activation = File
        .ReadLines(Path.Combine(root, "activations.tsv"))
        .Select(line => line.Split('\t'))
        .Single(parts => parts[0] == next);
    // Another link's reconciliation (or an untraced explicit/configuration operation) can
    // consume this Complete first. Only the Activity on the real Apply stack gets credit.
    var trace = activation[1].Length == 0 ? null : await WaitForTraceAsync(row => row.Id == activation[1]);
    var observed = trace?.Path == pointer && trace.Queued >= before ? trace.Queued : (DateTime?)null;
    samples.Add(
        new
        {
            label = "warm-" + next,
            buildMs = await build,
            oldIdentity,
            identity,
            completeBeforeUtc = before,
            completeAfterUtc = after,
            serviceObservedUtc = visible,
            appliedUtc = activation[2],
            applyActivityId = trace?.Id,
            triggerPointer = trace?.Path,
            hostObservedUtc = observed,
            dequeuedUtc = trace?.Dequeued,
            finishedUtc = trace?.Finished,
            // The pointer changes inside the target. Its exact rename time is not observable by this consumer.
            completeToHostLowerMs =
                observed is null ? (double?)null : Math.Max(0, (observed.Value - after).TotalMilliseconds),
            completeToHostUpperMs = (observed - before)?.TotalMilliseconds,
            queueWaitMs = (trace?.Dequeued - trace?.Queued)?.TotalMilliseconds,
            reconcileMs = (trace?.Finished - trace?.Dequeued)?.TotalMilliseconds,
            editBuildToServiceMs = (visible - started).TotalMilliseconds
        });
}

var healthyFiber = session.Loader.Resolve("root:workflowplugin").Fiber;
var healthyValue = await ValueAsync();
var healthyPointer = File.ReadAllText(pointer);
var stamp = File.GetLastWriteTimeUtc(pointer);
var unchanged = await BuildAsync("unchanged", expectSuccess: true);
Check(
    File.GetLastWriteTimeUtc(pointer) == stamp && File.ReadAllText(pointer) == healthyPointer,
    "No-op build republished Complete");

if (automatic)
{
    var rewrite = DateTime.UtcNow;
    WritePointer(healthyPointer);
    await WaitForPointerAsync(rewrite);
    Check(
        ReferenceEquals(healthyFiber, session.Loader.Resolve("root:workflowplugin").Fiber),
        "Duplicate current notification reactivated the plugin");

    // Announce an identity with no completed output. Wait for the real attempt before
    // asserting that the still-valid running implementation survived it.
    var missingIdentity = new string('0', 64);
    await ExpectFailureAsync(
        () =>
        {
            WritePointer(missingIdentity);
            return Task.CompletedTask;
        },
        error => error is IOException && error.Message.Contains(missingIdentity, StringComparison.Ordinal));
    Check(
        await ValueAsync() == healthyValue && ReferenceEquals(
            healthyFiber,
            session.Loader.Resolve("root:workflowplugin").Fiber),
        "Incomplete identity retired the healthy plugin");
    var restored = DateTime.UtcNow;
    WritePointer(healthyPointer);
    await WaitForPointerAsync(restored);

    var directory = Path.GetDirectoryName(pointer)!;
    var absent = DateTime.UtcNow;
    Directory.Move(directory, directory + "-detached");
    try
    {
        await WaitForPointerAsync(absent);
        Check(await ValueAsync() == healthyValue, "Missing output directory retired the active link");
    }
    finally
    {
        Directory.Move(directory + "-detached", directory);
    }

    // The repaired project selects the original immutable Complete again.
    var healthySource = File.ReadAllText(source);
    File.WriteAllText(source, template.Replace("\"v1\"", "\"fail-activation\"", StringComparison.Ordinal));
    await ExpectFailureAsync(
        async () =>
        {
            await BuildAsync("failed-activation", expectSuccess: true);
        },
        error => error is StartupException);
    Check(
        await ValueAsync() is null && !session.RequiresRestart,
        "Expected required activation failure without a service or restart");
    var failedFiber = session.Loader.Resolve("root:workflowplugin").Fiber!;
    var applyFailure = failedFiber.Error;

    bool SameRequiredFailure(Exception error) =>
        error is StartupException startup &&
        startup.Diagnostics.Any(row => row.Id == "root:workflowplugin" && row.Required &&
            row.State == FiberState.Failed && row.Phase == "apply" && ReferenceEquals(row.Error, applyFailure));

    Check(
        applyFailure is not null && SameRequiredFailure(session.LastError!),
        "Missing original required Apply diagnostic");
    try
    {
        await session.RefreshAsync();
        throw new InvalidOperationException("An unchanged failed required entry passed explicit refresh");
    }
    catch (StartupException error) when (SameRequiredFailure(error))
    {
    }

    var failedPointer = File.ReadAllText(pointer);
    await ExpectFailureAsync(
        () =>
        {
            WritePointer(failedPointer);
            return Task.CompletedTask;
        },
        SameRequiredFailure);
    Check(
        ReferenceEquals(failedFiber, session.Loader.Resolve("root:workflowplugin").Fiber) &&
        await ValueAsync() is null && !session.RequiresRestart &&
        File
            .ReadLines(Path.Combine(root, "activations.tsv"))
            .Count(line => line.StartsWith("fail-activation\t", StringComparison.Ordinal)) == 1,
        "Rechecking an unchanged failed output ran Apply again or changed the running facts");
    File.WriteAllText(source, healthySource);
    await BuildAsync("repaired", expectSuccess: true);
    await WaitForValueAsync(healthyValue!);
    Check(
        File.ReadAllText(pointer) == healthyPointer && !ReferenceEquals(
            healthyFiber,
            session.Loader.Resolve("root:workflowplugin").Fiber),
        "Restoring identical successful content did not create a new active Fiber");
    healthyFiber = session.Loader.Resolve("root:workflowplugin").Fiber;
}

File.WriteAllText(source, "#error Intentional fixture compile failure\n");
await BuildAsync("failed-compile", expectSuccess: false);
Check(
    File.ReadAllText(pointer) == healthyPointer && await ValueAsync() == healthyValue &&
    ReferenceEquals(healthyFiber, session.Loader.Resolve("root:workflowplugin").Fiber),
    "Failed compilation changed the running plugin");
Check(
    File.ReadAllBytes(Path.Combine(profile, "package.json")).SequenceEqual(savedProfile),
    "Builds mutated saved profile");
samples.Add(
    new
    {
        label = "unchanged",
        buildMs = unchanged,
        identity = healthyPointer
    });
if (automatic)
{
    // Both ordinary builds can finish while an existing management operation holds the queue.
    // Releasing it must re-read both links and expose their latest successful outputs.
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var held = session.Hmr!.RunExclusiveAsync(async () =>
    {
        entered.SetResult();
        await release.Task;
    });
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(45));
    try
    {
        File.WriteAllText(source, template.Replace("\"v1\"", "\"v5\"", StringComparison.Ordinal));
        var second = Path.Combine(other, "Entry.cs");
        File.WriteAllText(second, File.ReadAllText(second).Replace("\"v1\"", "\"other-v2\"", StringComparison.Ordinal));
        await Task.WhenAll(
            BuildAsync("interleaved-primary", expectSuccess: true),
            BuildAsync("interleaved-other", expectSuccess: true, other));
        Check(
            await ValueAsync() == healthyValue && await ValueAsync("other-probe") == "v1",
            "A watcher bypassed the lifecycle queue");
    }
    finally
    {
        release.SetResult();
        await held;
    }

    await WaitForValueAsync("v5");
    await WaitForValueAsync("other-v2", "other-probe");

    // Prepare has seen v6; the next Complete arrives before the Host admits it.
    // The plugin records every Apply, including versions too brief for polling to see.
    identityBeforeHeldApply = File.ReadAllText(pointer);
    Interlocked.Exchange(ref holdNextApply, 1);
    try
    {
        File.WriteAllText(source, template.Replace("\"v1\"", "\"v6\"", StringComparison.Ordinal));
        await BuildAsync("superseded-during-prepare", expectSuccess: true);
        await applying.Task.WaitAsync(TimeSpan.FromSeconds(45));
        File.WriteAllText(source, template.Replace("\"v1\"", "\"v7\"", StringComparison.Ordinal));
        await BuildAsync("latest-during-prepare", expectSuccess: true);
        Check(await ValueAsync() == "v5", "The candidate became active before application preparation completed");
    }
    finally
    {
        proceed.TrySetResult();
    }

    await WaitForValueAsync("v7");
    var activations = await File.ReadAllLinesAsync(Path.Combine(root, "activations.tsv"));
    var appliedVersions = activations.Select(line => line.Split('\t')[0]).ToArray();
    Check(!appliedVersions.Contains("v6") && appliedVersions.Contains("v7"), "Host applied a superseded candidate");
    await File.WriteAllLinesAsync(Path.Combine(output, "activations.tsv"), activations);
}

File.WriteAllText(
    Path.Combine(output, "observations.json"),
    JsonSerializer.Serialize(
        new
        {
            mode = args[0],
            hostPid = Environment.ProcessId,
            runtime = Environment.Version.ToString(),
            framework = typeof(object).Assembly.FullName,
            samples,
            servicePollingIntervalMs = 20,
            reconciliations = traces
        },
        new JsonSerializerOptions
        {
            WriteIndented = true
        }));

async Task SelectAsync(string directory)
{
    var request = new LocalSourceRequest(Path.GetRelativePath(root, directory), "Debug");
    var inspection = await manager.InspectLocalSourceAsync(request);
    var selection = await manager.RegisterLocalSourceAsync(
        request,
        new("select-" + Path.GetFileName(directory), inspection.InspectionId));
    Check(selection.Application == "applied", $"Could not select {directory}: {selection.Application}");
    var manifest = PackageManifest.Read(Path.Combine(profile, "package.json"));
    var dependencies = (EntryOptions)manifest.Raw["dependencies"]!;
    var id = inspection.Facts.PackageId;
    Check(
        Equals(dependencies[id], "link:../" + Path.GetFileName(directory)),
        "Registration did not retain a profile-relative link");
    Check(
        manifest.ManagedLocalSources[id].ProjectFile == inspection.Facts.ProjectFile,
        "Registered entry project changed");
}

async Task CheckCopiedProfileAsync()
{
    var copy = Directory.CreateDirectory(Path.Combine(root, "relocated")).FullName;
    var copyProfile = Directory.CreateDirectory(Path.Combine(copy, "profile")).FullName;
    var copyAuthor = Directory.CreateDirectory(Path.Combine(copy, "Author")).FullName;
    File.Copy(Path.Combine(profile, "package.json"), Path.Combine(copyProfile, "package.json"));
    foreach (var name in new[] { "cordis.plugin.json", "WorkflowPlugin.csproj", "Entry.cs" })
        File.Copy(Path.Combine(author, name), Path.Combine(copyAuthor, name));
    await using var consumer = new ClrModuleResolver();
    try
    {
        using var unauthorized = await DotnetPluginToolchain.OpenForRunAsync(
            copyProfile,
            consumer,
            [feed],
            policy,
            dotnetCommand: dotnet);
        throw new InvalidOperationException("The copied profile reused the original source grant.");
    }
    catch (UnauthorizedAccessException)
    {
        // The existing policy admits only the two original directories.
    }

    var evaluated = false;
    var freshPolicy = new LocalSourcePolicy(
        copy,
        (access, _) =>
        {
            Check(
                access.ProfileDirectory == copyProfile && access.SourceRoot == copyAuthor,
                "Copy used the original profile or source");
            if (access.Stage == LocalSourceStage.Evaluate)
            {
                Check(
                    access.ProjectFile == Path.Combine(copyAuthor, "WorkflowPlugin.csproj") &&
                    access.Configuration == "Debug",
                    "Copy evaluated the wrong entry project or configuration");
                evaluated = true;
            }

            return Task.FromResult(true);
        });
    try
    {
        using var unbuilt = await DotnetPluginToolchain.OpenForRunAsync(
            copyProfile,
            consumer,
            [feed],
            freshPolicy,
            dotnetCommand: dotnet);
        throw new InvalidOperationException("Unbuilt copy used an earlier workspace's Complete.");
    }
    catch (FileNotFoundException error) when (evaluated && error.Message.Contains(
                                                  "Build the selected",
                                                  StringComparison.Ordinal))
    {
        // The original Host is still active, with a valid Complete at the old location.
    }

    File.WriteAllText(
        Path.Combine(copyAuthor, "Entry.cs"),
        template.Replace("\"v1\"", "\"relocated\"", StringComparison.Ordinal));
    await BuildAsync("relocated", expectSuccess: true, copyAuthor, restore: true);
    using var reopened = await DotnetPluginToolchain.OpenForRunAsync(
        copyProfile,
        consumer,
        [feed],
        freshPolicy,
        dotnetCommand: dotnet);
    var copiedConfig = Path.Combine(copy, "cordis.yml");
    File.Copy(config, copiedConfig);
    File.Copy(Path.Combine(profile, "cordis.patch.yml"), Path.Combine(copyProfile, "cordis.patch.yml"));
    var copiedLaunch = new ProfileLaunch(
        await Profiles.LoadAsync(copyProfile, install, reopened.Bundles),
        copy,
        [],
        install,
        reopened.Bundles)
    {
        CompatibilityPackageName = DotnetPluginToolchain.NormalizeCompatibilityPackageName,
        ManifestLocator = reopened.LocateManifest,
        PreparePackageRoutesAsync = reopened.PrepareProfileRoutesAsync
    };
    await using var copiedSession = await ProfileSession.StartAsync(
        copiedConfig,
        copiedLaunch,
        consumer,
        required: new HashSet<string>
        {
            "workflowplugin"
        });
    await copiedSession.Context.RunAsync(ctx =>
    {
        Check(
            ctx.Get<Func<string>>("probe")?.Invoke() == "relocated",
            "Reopened profile used the wrong implementation");
        return Task.CompletedTask;
    });
    Check(await ValueAsync() == "v1", "The original Host changed during relocation");
}

async Task<IProfileApplyLease> PrepareApplyAsync(ProfileApplyRequest request)
{
    if (Volatile.Read(ref holdNextApply) == 1 && request.Candidate is { } candidate)
    {
        var id = File.ReadAllText(pointer);
        var expectedBundle = Path.Combine(Path.GetDirectoryName(pointer)!, id.Trim(), "bundle");
        var sources = candidate.Composition.Layers.Select(layer => layer.Source).ToArray();
        Console.WriteLine($"Preparing {id.Trim()}, sources: {string.Join(", ", sources)}");
        if (id != identityBeforeHeldApply &&
            sources.Any(source => Path.GetDirectoryName(source) == expectedBundle) &&
            Interlocked.Exchange(ref holdNextApply, 0) == 1)
        {
            applying.SetResult();
            await proceed.Task;
        }
    }

    return new ProbeLease();
}

async Task ExpectFailureAsync(Func<Task> operation, Predicate<Exception> expected)
{
    var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    void OnError(Exception error)
    {
        if (expected(error))
        {
            observed.TrySetResult();
        }
    }

    session.Error += OnError;
    try
    {
        await operation();
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }
    finally
    {
        session.Error -= OnError;
    }
}

async Task<double> BuildAsync(string name, bool expectSuccess, string? directory = null, bool restore = false)
{
    var start = Stopwatch.GetTimestamp();
    var info = new ProcessStartInfo(dotnet)
    {
        WorkingDirectory = directory ?? author,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    info.ArgumentList.Add("build");
    if (!restore)
        info.ArgumentList.Add("--no-restore");
    using var child = Process.Start(info)!;
    var stdout = child.StandardOutput.ReadToEndAsync();
    var stderr = child.StandardError.ReadToEndAsync();
    await child.WaitForExitAsync();
    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    await File.WriteAllTextAsync(Path.Combine(output, name + ".log"), await stdout + await stderr);
    Check((child.ExitCode == 0) == expectSuccess, $"Build {name} returned {child.ExitCode}");
    return elapsed;
}

async Task<string?> ValueAsync(string service = "probe")
{
    string? value = null;
    await session.Context.RunAsync(ctx =>
    {
        value = ctx.Get<Func<string>>(service)?.Invoke();
        return Task.CompletedTask;
    });
    return value;
}

async Task<DateTime> WaitForValueAsync(string expected, string service = "probe")
{
    var start = Stopwatch.GetTimestamp();
    while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(45))
    {
        if (await ValueAsync(service) == expected)
            return DateTime.UtcNow;
        await Task.Delay(20);
    }

    throw new TimeoutException($"Service did not expose {expected}, latest error: {session.LastError}");
}

Task<Reconciliation> WaitForPointerAsync(DateTime since) =>
    WaitForTraceAsync(row => row.Path == pointer && row.Queued >= since);

async Task<Reconciliation> WaitForTraceAsync(Func<Reconciliation, bool> matches)
{
    var start = Stopwatch.GetTimestamp();
    while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(45))
    {
        if (traces.FirstOrDefault(matches) is { } result)
            return result;
        await Task.Delay(20);
    }

    throw new TimeoutException($"Expected reconciliation was not observed. Completed: {string.Join(", ", traces)}");
}

DateTime ProbeTime(string phase) => new(
    long.Parse(File.ReadAllText(Path.Combine(intermediate, phase + "-complete.txt"))),
    DateTimeKind.Utc);

void WritePointer(string contents)
{
    var temp = pointer + ".probe";
    File.WriteAllText(temp, contents);
    File.Move(temp, pointer, overwrite: true);
}

static void Check(bool passed, string failure)
{
    if (!passed)
        throw new InvalidOperationException(failure);
}

sealed record Reconciliation(string Id, string Path, DateTime Queued, DateTime Dequeued, DateTime Finished);

sealed class ProbeLease : IProfileApplyLease
{
    public Task CommittedAsync() => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
