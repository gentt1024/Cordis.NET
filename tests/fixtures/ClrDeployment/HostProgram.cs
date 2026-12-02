using Cordis;
using Cordis.Clr;
using Cordis.Composition;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

try
{
    return await RunAsync(args);
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}

static async Task<int> RunAsync(string[] args)
{
    if (args is [var bundle, "retire", var expectedRuntime])
        return await VerifyRetirementAsync(Path.GetFullPath(bundle), Version.Parse(expectedRuntime));
    if (args.Length != 3)
        throw new ArgumentException("Expected bundle, json/http and folder/single.");
#pragma warning disable IL3000 // This fixture deliberately verifies the bundled CoreLib location contract.
    var coreLocation = typeof(object).Assembly.Location;
#pragma warning restore IL3000
    Console.WriteLine($"CoreLib.Location={coreLocation}");
    Console.WriteLine($"APP_CONTEXT_DEPS_FILES={AppContext.GetData("APP_CONTEXT_DEPS_FILES")}");
    using (var stream =
           System.Reflection.Assembly.GetEntryAssembly()!.GetManifestResourceStream("Cordis.Clr.HostFrameworks.txt"))
    {
        if (stream is null)
            throw new InvalidOperationException("The host framework manifest was not generated.");
        using var reader = new StreamReader(stream);
        var frameworks = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Console.WriteLine(
            "Framework classification source=SDK host manifest; declared frameworks=" + string.Join(
                ",",
                frameworks.Select(line => line.Split('|')[0]).Distinct()));
        if (args[1] == "http" &&
            !frameworks.Any(line => line.Trim() == "Microsoft.AspNetCore.App|Microsoft.AspNetCore.Http"))
            throw new InvalidOperationException("The declared ASP.NET framework was not captured.");
    }

    if (args[2] == "single" && coreLocation.Length != 0)
        throw new InvalidOperationException("CoreLib was not actually bundled.");
    var trace = new List<string>();
    await using var resolver = new ClrModuleResolver(
        Path.Combine(Path.GetTempPath(), "cordis-deployment-" + Guid.NewGuid().ToString("N")));
    resolver.Register("external", new(Path.GetFullPath(args[0]), "DeploymentPlugin.dll", "DeploymentPlugin.Entry"));
    await using (var root = new Context())
    {
        await root.RunAsync(async ctx =>
        {
            ctx.Provide("trace", trace);
            var plugin = await resolver.ResolveAsync("external", new Uri("file:///"));
            var fiber = ctx.Plugin(plugin.Plugin);
            await fiber.WaitAsync();
            if (fiber.State != FiberState.Active)
                throw new InvalidOperationException("External plugin did not activate.");
            var result = ctx.Get<Func<string>>("deployment-result")!();
            var expected = args[1] == "json" ? "17" : "202:/from-plugin";
            if (result != expected)
                throw new InvalidOperationException($"Expected {expected}, received {result}.");
            Console.WriteLine("External plugin result=" + result);
        });
    }

    if (!trace.SequenceEqual(["disposed"]))
        throw new InvalidOperationException("Plugin lifecycle cleanup did not complete.");
    await resolver.DisposeAsync();
    if (resolver.Unloads.Count != 1 || !resolver.Unloads[0].UnloadRequested)
        throw new InvalidOperationException("External module unload was not requested.");
    Console.WriteLine("CLR deployment scenario passed (activation, service call, cleanup, unload request).");
    return 0;
}

static async Task<int> VerifyRetirementAsync(string bundle, Version expectedRuntime)
{
    Console.WriteLine(
        $"Runtime={Environment.Version} CoreLib={typeof(object).Assembly.FullName} TypeConverter={typeof(TypeDescriptor).Assembly.FullName}");
    if (Environment.Version != expectedRuntime)
        throw new InvalidOperationException($"Expected runtime {expectedRuntime}.");

    var shadow = Directory.CreateTempSubdirectory("cordis-retire-").FullName;
    Console.WriteLine($"Shadow={shadow}");
    var final = await ReplaceGenerationsAsync(bundle, shadow, expectedRuntime.Major);
    await Task.Yield(); // Leave the disposal continuation before observing weak references.
    await VerifyDeletedAsync(final, holdFile: false);
    Directory.Delete(shadow);
    return 0;
}

static async Task<ClrUnloadObservation> ReplaceGenerationsAsync(string bundle, string shadow, int runtimeMajor)
{
    var definition = new ClrModuleDefinition(bundle, "DeploymentPlugin.dll", "DeploymentPlugin.Entry")
    {
        LoadMode = ClrModuleLoadMode.ShadowCopy
    };
    await using var resolver = new ClrModuleResolver(shadow);
    resolver.Register("external", definition);
    await using var root = new Context();
    var trace = new List<string>();
    Loader loader = null!;
    await root.RunAsync(async ctx =>
    {
        ctx.Provide("trace", trace);
        loader = new Loader(ctx, resolver);
        await loader.CreateAsync(
            new()
            {
                Id = "probe",
                Name = "external"
            });
        await loader.WaitAsync();
    });

    for (var generation = 1;generation <= 3;generation++)
    {
        await InvokeGenerationAsync(root, runtimeMajor);
        var retired = await resolver.ReplaceAsync(
            "external",
            definition,
            async pairs => await loader.ReplacePluginsAsync(pairs));
        if (trace.Count != generation || trace[^1] != "disposed")
            throw new InvalidOperationException("The old implementation did not release its effect.");
        await Task.Yield(); // Leave the replacement continuation and its plugin references.
        await VerifyDeletedAsync(retired, holdFile: generation == 1 && OperatingSystem.IsWindows());
        if (Directory.GetDirectories(shadow).Length != 1)
            throw new InvalidOperationException($"Expected one active shadow after generation {generation}.");
    }

    await InvokeGenerationAsync(root, runtimeMajor);
    await root.DisposeAsync();
    await resolver.DisposeAsync();
    return resolver.Unloads[^1];
}

[MethodImpl(MethodImplOptions.NoInlining)]
static Task InvokeGenerationAsync(Context root, int runtimeMajor) => root.RunAsync(ctx =>
{
    var call = ctx.Get<Func<string>>("deployment-result")!;
    var type = call.Method.DeclaringType!;
    if (AssemblyLoadContext.GetLoadContext(type.Assembly)?.IsCollectible != true || call() != "17")
        throw new InvalidOperationException("The external plugin must supply the live service.");
    // .NET 10 can strongly cache collectible types. Exercise this runtime fix on 11.
    if (runtimeMajor >= 11 && TypeDescriptor.GetProperties(type)["Value"] is null)
        throw new InvalidOperationException("TypeDescriptor did not discover the plugin property.");
    return Task.CompletedTask;
});

static async Task VerifyDeletedAsync(ClrUnloadObservation retired, bool holdFile)
{
    if (!retired.UnloadRequested || retired.UnloadError is not null || retired.ShadowDirectory is null)
        throw new InvalidOperationException($"Unload failed: {retired.UnloadError}");
    using (var held = holdFile ? File.OpenRead(Path.Combine(retired.ShadowDirectory, "DeploymentPlugin.dll")) : null)
    {
        // Diagnostic budget only. The product never drives GC to make a replacement succeed.
        for (var i = 0;i < 12;i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Yield();
            if (retired.TryDeleteShadow() || (holdFile && retired.IsCollected))
                break;
        }

        if (!retired.IsCollected || (holdFile && retired.ShadowDeleted))
            throw new InvalidOperationException(
                $"Collected={retired.IsCollected}, deleted={retired.ShadowDeleted}, held={holdFile}: {retired.ShadowDirectory}");
    }

    if (!retired.TryDeleteShadow() || !retired.ShadowDeleted)
        throw new IOException($"Could not delete retired shadow: {retired.ShadowDirectory}");
    Console.WriteLine($"Collected and deleted {retired.ShadowDirectory}, Windows handle control={holdFile}.");
}
