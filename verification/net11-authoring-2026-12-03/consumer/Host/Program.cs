using System.Diagnostics;
using System.Text.Json;
using Cordis;
using Cordis.Clr;
using Cordis.Composition;
using Cordis.Extensions;

var work = Directory.GetCurrentDirectory();
var author = Path.Combine(work, "Author");
var source = Path.Combine(author, "Entry.cs");
var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
var output = Directory.CreateDirectory(Path.Combine(work, $"run-{Guid.NewGuid():N}")).FullName;
var profile = Path.Combine(output, "profile");
Profiles.Initialize(profile, []);
var config = Path.Combine(output, "cordis.yml");
File.WriteAllText(config, "[]\n");

var policy = new LocalSourcePolicy(
    author,
    (access, _) => Task.FromResult(Path.GetFullPath(access.SourceRoot) == author));
await using var resolver = new ClrModuleResolver(Path.Combine(output, "shadow"), [typeof(ConfigObject<>).Assembly]);
using var toolchain = await DotnetPluginToolchain.OpenForRunAsync(
    profile,
    resolver,
    [Path.Combine(work, "feed")],
    policy,
    dotnetCommand: dotnet);
var install = new Dictionary<string, string>();
var launch = new ProfileLaunch(
    await Profiles.LoadAsync(profile, install, toolchain.Bundles),
    output,
    [],
    install,
    toolchain.Bundles)
{
    CompatibilityPackageName = DotnetPluginToolchain.NormalizeCompatibilityPackageName,
    ManifestLocator = toolchain.LocateManifest,
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync
};
await using var session = await ProfileSession.StartAsync(config, launch, resolver, enableHmr: true);
PluginManager manager = null!;
await session.Context.RunAsync(ctx =>
{
    manager = new PluginManager(ctx, session.ConfigurationOperations, (_, _) => Task.FromResult(true), toolchain)
    {
        LocalSourceSubject = _ => "dev"
    };
    return Task.CompletedTask;
});
var request = new LocalSourceRequest(author, "Debug");
var proof = await manager.InspectLocalSourceAsync(request);
var registration = await manager.RegisterLocalSourceAsync(request, new("select", proof.InspectionId));
if (registration.Application != "applied") throw new InvalidOperationException(registration.Application);

async Task<string?> ServiceValueAsync()
{
    string? value = null;
    await session.Context.RunAsync(ctx =>
    {
        value = ctx.Get<Func<string>>("probe")?.Invoke();
        return Task.CompletedTask;
    });
    return value;
}

async Task<int> BuildAsync(string label)
{
    var info = new ProcessStartInfo(dotnet)
    {
        WorkingDirectory = author,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        ArgumentList =
        {
            "build",
            "--no-restore"
        }
    };
    using var child = Process.Start(info)!;
    var stdout = child.StandardOutput.ReadToEndAsync();
    var stderr = child.StandardError.ReadToEndAsync();
    await child.WaitForExitAsync();
    await File.WriteAllTextAsync(Path.Combine(output, label + ".log"), await stdout + await stderr);
    return child.ExitCode;
}

var pointer = Directory
    .EnumerateFiles(Path.Combine(author, "obj", "cordis-local"), "current", SearchOption.AllDirectories)
    .Single();
var firstId = File.ReadAllText(pointer);
var firstSource = File.ReadAllText(source);
if (await ServiceValueAsync() != "v1") throw new InvalidOperationException("Expected the initially built v1");
var clock = Stopwatch.StartNew();
var observed = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
using var observer = new FileSystemWatcher(Path.GetDirectoryName(pointer)!, "current");
observer.Changed += MarkEvent;
observer.Created += MarkEvent;
observer.Deleted += MarkEvent;
observer.Renamed += MarkEvent;
observer.EnableRaisingEvents = true;

try
{
    File.WriteAllText(source, firstSource.Replace("\"v1\"", "\"v2\""));
    var start = clock.Elapsed.TotalMilliseconds;
    if (await BuildAsync("changed") != 0)
        throw new InvalidOperationException("Changed build failed");
    var built = clock.Elapsed.TotalMilliseconds;
    var eventTime = await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    var newId = File.ReadAllText(pointer);
    if (newId == firstId || await ServiceValueAsync() != "v1")
        throw new InvalidOperationException("Publishing must leave v1 active until refresh");

    var refreshStart = clock.Elapsed.TotalMilliseconds;
    await session.RefreshAsync();
    var refreshed = clock.Elapsed.TotalMilliseconds;
    if (await ServiceValueAsync() != "v2")
        throw new InvalidOperationException("Refresh did not activate v2");
    var visible = clock.Elapsed.TotalMilliseconds;
    var fiber = session.Loader.Resolve("root:workflowplugin").Fiber;
    var timestamp = File.GetLastWriteTimeUtc(pointer);
    if (await BuildAsync("no-change") != 0 || File.ReadAllText(pointer) != newId ||
        File.GetLastWriteTimeUtc(pointer) != timestamp)
        throw new InvalidOperationException("Unchanged build republished current");
    await session.RefreshAsync();
    if (!ReferenceEquals(fiber, session.Loader.Resolve("root:workflowplugin").Fiber))
        throw new InvalidOperationException("Duplicate refresh replaced the Fiber");

    File.WriteAllText(source, "#error Expected compile failure");
    if (await BuildAsync("broken") == 0 || File.ReadAllText(pointer) != newId || await ServiceValueAsync() != "v2")
        throw new InvalidOperationException("Failed build changed the active implementation");
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                firstId,
                newId,
                buildMs = built - start,
                pointerEventRelativeToBuildExitMs = eventTime - built,
                refreshMs = refreshed - refreshStart,
                serviceReadMs = visible - refreshed,
                totalMs = visible - start
            }));
}
finally
{
    File.WriteAllText(source, firstSource);
}

void MarkEvent(object sender, FileSystemEventArgs args) => observed.TrySetResult(clock.Elapsed.TotalMilliseconds);
