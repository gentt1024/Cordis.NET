using Cordis.Application;
using Cordis.ClientModules;
using Cordis.Loading;
using Cordis.Management;
using Cordis.Remote;
using System.Collections.Concurrent;
using System.Text.Json;
using Cordis;
using Cordis.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var workspace = Path.GetFullPath(args[0]);
var runtime = Path.GetFullPath(args[1]);
var page = Path.GetFullPath(args[2]);
Directory.CreateDirectory(workspace);
var profile = Path.Combine(workspace, "profile");
Profiles.Initialize(profile, []);
var configuration = Path.Combine(workspace, "cordis.yml");
const string panelEntry = "- id: panel\n  name: release-panel\n";
const string optionalEntry = "- id: optional\n  name: optional-panel\n";
await File.WriteAllTextAsync(configuration, panelEntry);
var launch = new ProfileLaunch(
    await Profiles.LoadAsync(profile, new Dictionary<string, string>()),
    workspace,
    [],
    new Dictionary<string, string>());

async Task WritePackageAsync(string stage, string name, string bundle)
{
    var directory = Directory.CreateDirectory(Path.Combine(workspace, stage, name)).FullName;
    var images = Directory.CreateDirectory(Path.Combine(directory, "lib", "assets")).FullName;
    await File.WriteAllTextAsync(Path.Combine(images, "icon-1c3ba3b813e1.svg"), "<svg/>");
    Directory.CreateDirectory(Path.Combine(images, "hidden"));
    await File.WriteAllTextAsync(Path.Combine(images, "hidden", "private.svg"), "<svg/>");
    await File.WriteAllTextAsync(
        Path.Combine(directory, "package.json"),
        $$$"""{"name":"{{{name}}}","dsh":{"client":{"platform":"web","external":[]}},"exports":{"./assets/*":"./lib/assets/*","./assets/hidden/*":null,"./client":"./client.js"}}""");
    await File.WriteAllTextAsync(Path.Combine(directory, "client.js"), bundle);
}

foreach (var stage in new[] { "a", "b", "a2" })
    await WritePackageAsync(
        stage,
        "release-panel",
        $$$"""
           __ModuleLoader__.load({id:'release-panel',factory(require) {
             const icon=require.asset('plugins/release-panel/assets/icon-1c3ba3b813e1.svg');
             const style=document.createElement('style');style.id='release-style';
             style.textContent='body { --release: {{{stage}}}; }';document.head.append(style);
             return {apply(ctx) {
               const value={stage:'{{{stage}}}',icon,draft:''};ctx.provide('release-panel',value);
               ctx.effect(() => {
                 globalThis.releaseStarts.push('{{{stage}}}');
                 const panel=document.createElement('div');panel.id='release-panel';panel.textContent='{{{stage}}}';
                 document.body.append(panel);
                 return () => {globalThis.releaseStops.push('{{{stage}}}');panel.remove()};
               });
             }};
           }});
           """);

await WritePackageAsync(
    "a",
    "optional-panel",
    """
    __ModuleLoader__.load({id:'optional-panel',factory(require) {
      return {apply(ctx) {ctx.provide('optional-panel', require.asset('plugins/optional-panel/assets/icon-1c3ba3b813e1.svg'))}}
    }});
    """);
var modules = new StaticModuleResolver();
foreach (var name in new[] { "release-panel", "optional-panel" })
    modules.Register(
        name,
        new Plugin<object?>
        {
            Apply = (_, _) =>
            {
            }
        });
await using var session = await ProfileSession.StartAsync(configuration, launch, modules);

DeploymentPackageResolver Packages(string stage) =>
    DeploymentPackageResolver.Native((name, _) => Path.Combine(workspace, stage, name));

// Only the simulated foreign Host has a fixed deployment roster.
var foreignCatalog = await ClientModuleCatalog.CaptureAsync(
    Packages("b"),
    ["release-panel"],
    new Uri(configuration),
    artifactBasePath: "/cordis/client/artifacts",
    release: new("application-2", "build-b"));
ClientModuleCatalog? foreign = null;
ClientModuleRegistry clients = null!;
var publications = 0;
await session.Context.RunAsync(owner =>
{
    clients = new ClientModuleRegistry(
        owner,
        session.Loader,
        Packages("a"),
        artifactBasePath: "/cordis/client/artifacts",
        release: new("application-1", "build-a"));
    clients.Changed += _ =>
    {
        Interlocked.Increment(ref publications);
        if (Volatile.Read(ref foreign) is null)
            owner.Emit("client-modules/changed");
    };
    return Task.CompletedTask;
});
var management = new CordisManagement(
    session,
    (_, _) => Task.FromResult(true),
    clientModules: _ => Task.FromResult(Volatile.Read(ref foreign) ?? clients.Current));
var registry = new TypertRegistry(session.Context);
var gateway = new TypertGateway(session.Context, registry);
TypertHostConnection connection = null!;
await session.Context.RunAsync(owner =>
{
    gateway.RegisterRemoteEvents(
        owner,
        TypertRemoteEvents.FromCordis(owner, StandardRemoteEvents.Definitions),
        new TypertRemoteEventHost(""));
    connection = new(owner, gateway, new(TypertPrincipal.Owner));
    owner.Provide("connection", connection);
    return Task.CompletedTask;
});
var builder = WebApplication.CreateSlimBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
await using var server = builder.Build();
var sockets = new ConcurrentDictionary<HttpContext, byte>();
var artifactRequests = new ConcurrentQueue<string>();
var socketOpens = 0;
var graphReads = 0;
server.UseWebSockets();
server.Use(async (http, next) =>
{
    var mux = http.Request.Path == "/remote/remote.mux";
    if (mux)
    {
        Interlocked.Increment(ref socketOpens);
        sockets.TryAdd(http, 0);
    }

    if (http.Request.Path == "/cordis/client/graph")
        Interlocked.Increment(ref graphReads);
    if (http.Request.Path.StartsWithSegments("/cordis/client/artifacts"))
        artifactRequests.Enqueue(http.Request.Query["rev"].ToString());
    try
    {
        await next(http);
    }
    finally
    {
        if (mux)
            sockets.TryRemove(http, out _);
    }
});
management.Map(server);
management.MapClientModuleAssets(server);
server.MapCordisRemote(
    "/remote",
    connection,
    (_, endpoint) => Task.FromResult(endpoint is "remote.mux" or "$events" or "$events/result"));
var events = TypertClientGenerator.GenerateEvents(StandardRemoteEvents.Definitions);
server.MapGet("/native/events.mjs", () => Results.Text(events.Module, "text/javascript"));
server.MapGet("/native/cordis-remote.mjs", () => Results.Text(TypertClientRuntime.Module, "text/javascript"));
server.MapGet("/", () => Results.File(page, "text/html"));
server.MapGet(
    "/runtime/{file}",
    (string file) =>
        file.EndsWith(".mjs", StringComparison.Ordinal) && Path.GetFileName(file) == file
            ? Results.File(Path.Combine(runtime, file), "text/javascript")
            : Results.NotFound());
server.MapPost(
    "/test/optional/{enabled:bool}",
    async (bool enabled) =>
    {
        await File.WriteAllTextAsync(configuration, enabled ? panelEntry + optionalEntry : panelEntry);
        var refresh = await session.RefreshAsync();
        if (refresh.RequiresRestart || refresh.Warnings.Count != 0)
            throw new InvalidOperationException("The requested Loader configuration did not apply.");
        await session.Context.RunAsync(_ => clients.WaitAsync());
        return Results.NoContent();
    });
server.MapPost("/test/rebuild", () => clients.RebuiltAsync("release-panel"));
server.MapPost(
    "/test/foreign",
    () => session.Context.RunAsync(owner =>
    {
        Volatile.Write(ref foreign, foreignCatalog);
        owner.Emit("client-modules/changed");
        return Task.CompletedTask;
    }));
server.MapPost(
    "/test/return",
    async () =>
    {
        File.Copy(
            Path.Combine(workspace, "a2", "release-panel", "client.js"),
            Path.Combine(workspace, "a", "release-panel", "client.js"),
            overwrite: true);
        await clients.RebuiltAsync("release-panel");
        await session.Context.RunAsync(owner =>
        {
            Volatile.Write(ref foreign, null);
            owner.Emit("client-modules/changed");
            return Task.CompletedTask;
        });
    });
server.MapPost(
    "/test/loss",
    () =>
    {
        foreach (var http in sockets.Keys)
            http.Abort();
        return Results.Text("aborted");
    });
server.MapGet(
    "/test/observations",
    () => Results.Text(
        JsonSerializer.Serialize(
            new
            {
                socketOpens = Volatile.Read(ref socketOpens),
                graphReads = Volatile.Read(ref graphReads),
                artifactRequests = artifactRequests.ToArray(),
                publications = Volatile.Read(ref publications),
                foreignRevision = foreignCatalog.Graph.Entries.Single().Revision,
                panelRevision = clients.Current.Graph.Entries.Single(entry => entry.Id == "release-panel").Revision
            }),
        "application/json"));
server.MapPost(
    "/test/result",
    async (HttpContext http) =>
    {
        using var reader = new StreamReader(http.Request.Body);
        var result = await reader.ReadToEndAsync(http.RequestAborted);
        using var parsed = JsonDocument.Parse(result);
        if (parsed.RootElement.GetProperty("status").GetString() is not ("passed" or "failed"))
            return Results.BadRequest();
        var temporary = Path.Combine(workspace, "browser-result.pending");
        await File.WriteAllTextAsync(temporary, result, http.RequestAborted);
        File.Move(temporary, Path.Combine(workspace, "browser-result.json"), overwrite: true);
        return Results.Text("recorded");
    });
server.MapPost(
    "/test/stop",
    () =>
    {
        server.Lifetime.StopApplication();
        return Results.Text("stopping");
    });
await server.StartAsync();
Console.WriteLine("READY " + server.Urls.Single());
await server.WaitForShutdownAsync();
