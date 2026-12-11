using System.Runtime.Loader;
using System.Text.Json;
using Cordis;
using Cordis.Application;
using Cordis.Clr;

var name = args[1];
await using var resolver = new ClrModuleResolver();
resolver.Register("scenario", new(args[0], name + ".dll", "Entry"));
if (args.Length == 3)
{
    await using var app = await ApplicationBoot.BootGenericAsync(args[2], resolver);
    await app.RunAsync(ctx =>
    {
        if (ctx.Get<int>("value") != 17)
            throw new InvalidOperationException("The profile did not activate the prepared module.");
        ReportAssemblies();
        return Task.CompletedTask;
    });
    return;
}

var module = await resolver.ResolveAsync("scenario", new Uri("file:///"));
await using var root = new Context();
await root.RunAsync(async ctx =>
{
    var fiber = ctx.Plugin(
        module.Plugin,
        new Dictionary<string, object?>
        {
            ["value"] = 17
        });
    await fiber.WaitAsync();
    if (name == "Configurable")
    {
        var declaration = ((IConfigurationPlugin)module.Plugin).CaptureConfiguration()!.Descriptor!;
        if (declaration.Properties["value"].Annotations.Count == 0)
            throw new InvalidOperationException("The plugin did not expose field annotations.");
        if (ctx.Get<ConfigReference<int>>("value").Value != 17)
            throw new InvalidOperationException("Expected the initial configured value.");
        try
        {
            await fiber.UpdateAsync(
                new Dictionary<string, object?>
                {
                    ["value"] = 0
                },
                noSave: true);
            throw new InvalidOperationException("The plugin accepted an invalid value.");
        }
        catch (ConfigurationValidationException)
        {
        }

        await fiber.UpdateAsync(
            new Dictionary<string, object?>
            {
                ["value"] = 23
            },
            noSave: true);
        if (ctx.Get<ConfigReference<int>>("value").Value != 23)
            throw new InvalidOperationException("The new configuration did not update the reference.");
    }
    else if (ctx.Get<int>("value") != 17)
        throw new InvalidOperationException("The plain module did not provide its service.");

    ReportAssemblies();
    await fiber.DisposeAsync();
});

void ReportAssemblies()
{
    var plugin =
        AssemblyLoadContext.All.Single(c => c.IsCollectible && c.Assemblies.Any(a => a.GetName().Name == name));
    var contracts = new[] { typeof(IPlugin).Assembly, typeof(IClrPluginModule).Assembly };
    if (contracts.Any(a => AssemblyLoadContext.GetLoadContext(a) != AssemblyLoadContext.Default))
        throw new InvalidOperationException("The module entry and Core contracts must be shared.");
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                host = AssemblyLoadContext.Default.Assemblies.Select(a => a.GetName().Name).Order(),
                plugin = plugin.Assemblies.Select(a => a.GetName().Name).Order()
            }));
}
