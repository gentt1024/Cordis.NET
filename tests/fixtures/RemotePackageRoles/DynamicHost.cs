using System.Reflection;
using System.Runtime.Loader;
using Cordis;
using Cordis.Clr;
using Cordis.Remote;
using Cordis.Remote.Loader;

await using var resolver = new ClrModuleResolver(CordisRemote.SharedContracts);
resolver.Register("author", new(args[0], "RemoteAuthor.dll", "RemoteRoles.Entry"));
var anchor = new Uri(Path.GetFullPath(args[0]) + Path.DirectorySeparatorChar);
var imported = await resolver.ResolveAsync("author", anchor);
await using var root = new Context();
await root.RunAsync(async owner =>
{
    var fiber = owner.Plugin(imported.Plugin);
    await fiber.WaitAsync();
    var source = new ModuleExportTypertArtifactResolver(resolver);
    var contribution = await source.ResolveAsync("author", anchor) ?? throw new Exception("Missing Remote export.");
    if (!ReferenceEquals(contribution, await source.ResolveAsync("author", anchor)))
        throw new Exception("Remote export identity changed.");
    var registry = new TypertRegistry(owner);
    registry.Register(owner, contribution);
    var gateway = new TypertGateway(owner, registry);
    await using var peer = new TypertPeer(owner, new(TypertPrincipal.Owner));
    using var doc = System.Text.Json.JsonDocument.Parse("""{"text":"dynamic"}""");
    var result = await gateway.InvokeAsync("echo/Message", doc.RootElement, peer);
    if (!result.Ok || result.Value?.GetString() != "reply:dynamic")
        throw new Exception("Dynamic Remote did not reply: " + result.Error);
    await resolver.GetOrCreateExportFacetAsync<object>(
        "author",
        anchor,
        entry =>
        {
            var alc = AssemblyLoadContext.GetLoadContext(entry.GetType().Assembly)!;
            if (!alc.IsCollectible)
                throw new Exception("Plugin was not loaded in its collectible context.");
            foreach (var assembly in CordisRemote.SharedContracts.Concat(
                         [typeof(IPlugin).Assembly, typeof(IClrPluginModule).Assembly]))
            {
                if (!ReferenceEquals(assembly, alc.LoadFromAssemblyName(assembly.GetName())))
                    throw new Exception("Unexpected private copy of " + assembly.FullName);
                Console.WriteLine("SHARED " + assembly.GetName().Name);
            }

            foreach (var assembly in alc.Assemblies)
                Console.WriteLine("PRIVATE " + assembly.GetName().Name);
            return null;
        });
    await fiber.DisposeAsync();
});
Console.WriteLine("PASS dynamic-remote");
