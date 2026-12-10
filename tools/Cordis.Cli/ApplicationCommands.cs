using Cordis.Application;
using Cordis.Clr.Toolchain;
using Cordis.Management;
using Cordis.Remote;
using Cordis;
using Cordis.AspNetCore;
using Cordis.Clr;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

internal static class ApplicationCommands
{
    internal static async Task<int> RunAsync(string[] arguments)
    {
        using var shutdownRequest = new ApplicationShutdown();
        try
        {
            if (arguments.Length == 0)
                throw new ArgumentException(
                    "Usage: cordis run <profile> [--configuration Debug|Release] [--source <feed>] [--url http://127.0.0.1:port --authorization-env NAME] [--allow-build Name@Version] [-- application arguments]");
            var profile = Path.GetFullPath(arguments[0]);
            var sources = new List<string>();
            var applicationArguments = new List<string>();
            var builds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var configurationName = "Debug";
            var settings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            string? address = null;
            string? authorization = null;
            for (var index = 1;index < arguments.Length;index++)
            {
                var option = arguments[index];
                if (option == "--")
                {
                    applicationArguments.AddRange(arguments[(index + 1)..]);
                    break;
                }

                if (option is not ("--source" or "--url" or "--authorization-env" or "--allow-build" or "--settings"
                    or "--configuration"))
                {
                    // The first application token starts an opaque remainder, just as
                    // the fixed launcher does; later flags belong to the application.
                    applicationArguments.AddRange(arguments[index..]);
                    break;
                }

                if (++index >= arguments.Length)
                    throw new ArgumentException("An option value is missing: " + option);
                switch (option)
                {
                    case "--configuration":
                        configurationName = arguments[index];
                        break;
                    case "--source":
                        sources.Add(arguments[index]);
                        break;
                    case "--url":
                        address = arguments[index];
                        break;
                    case "--authorization-env":
                        authorization = Environment.GetEnvironmentVariable(arguments[index]);
                        break;
                    case "--allow-build":
                        builds.Add(arguments[index]);
                        break;
                    case "--settings":
                        var selection = arguments[index].Split('=', 2);
                        if (selection.Length != 2)
                            throw new ArgumentException("--settings expects namespace=field,field.");
                        settings[selection[0]] =
                            selection[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                        break;
                }
            }

            if (address is not null && string.IsNullOrWhiteSpace(authorization))
                throw new ArgumentException(
                    "Management requires a nonempty authorization value from the named environment variable.");
            Directory.CreateDirectory(profile);
            Directory.CreateDirectory(Path.Combine(profile, ".cordis"));
            // A second CLI host must fail before it activates plugins. Online commands use this host's API.
            await using var ownership = new FileStream(
                Path.Combine(profile, ".cordis", "host.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
            if (!File.Exists(Path.Combine(profile, "package.json")))
                Profiles.Initialize(profile, []);
            var configuration = Path.Combine(profile, "cordis.yml");
            if (!File.Exists(configuration))
                await File.WriteAllTextAsync(configuration, "[]\n");
            await using var resolver =
                new ClrModuleResolver([.. CordisRemote.SharedContracts, typeof(IApplicationReady).Assembly]);
            using var toolchain = await DotnetPluginToolchain.OpenForRunAsync(
                profile,
                resolver,
                sources,
                configurationName);
            var launch = new ProfileLaunch(
                await Profiles.LoadAsync(profile, new Dictionary<string, string>(), toolchain.Bundles),
                Path.Combine(profile, ".cordis", "home"),
                [],
                new Dictionary<string, string>(),
                toolchain.Bundles)
            {
                CompatibilityPackageName = DotnetPluginToolchain.NormalizeCompatibilityPackageName,
                ManifestLocator = toolchain.LocateManifest,
                PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync
            };
            // The CLI owns process signals for both hosts; only an explicitly requested
            // management endpoint creates a web server. Neither host parses application arguments.
            using var host = CreateHost(address, shutdownRequest);
            var exit = shutdownRequest.Requested;
            var ready = new ApplicationReadiness();
            var readiness = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var bootRoot = new TaskCompletionSource<Context>(TaskCreationOptions.RunContinuationsAsynchronously);
            var startup = ProfileSession.StartAsync(
                configuration,
                launch,
                resolver,
                enableHmr: true,
                prepare: context =>
                {
                    bootRoot.SetResult(context);
                    CommandLineArguments.Provide(context, applicationArguments);
                    context.Provide("appExit", (ApplicationExit)shutdownRequest.Request);
                    context.Provide("appReady", (IApplicationReady)ready);
                    return Task.CompletedTask;
                },
                diagnostic: error => Console.Error.WriteLine(error),
                applicationReady: readiness.Task);
            if (await Task.WhenAny(startup, exit) == exit && shutdownRequest.Interrupted)
            {
                // A signal can arrive after the root exists but before the last plugin finishes startup.
                if (await Task.WhenAny(startup, bootRoot.Task) == bootRoot.Task)
                {
                    var root = await bootRoot.Task;
                    await root.DisposeAsync();
                }
            }

            await using var session = await startup;
            try
            {
                if (exit.IsCompleted)
                    return await exit;
                if (address is not null)
                {
                    var registry = new TypertRegistry(session.Context);
                    var gateway = new TypertGateway(session.Context, registry);
                    await session.Context.RunAsync(context =>
                    {
                        new SettingsForms(
                            context,
                            session.ConfigurationOperations,
                            ns => new SettingsPolicy(settings.GetValueOrDefault(ns) ?? []));
                        new SettingsController(context);
                        registry.Register(context, SettingsControllerTypert.Contribution("Cordis.Cli.Settings"));
                        gateway.RegisterRemoteEvents(
                            context,
                            TypertRemoteEvents.FromCordis(
                                context,
                                [
                                    PluginManagerChangedEventTypert.Definition,
                                    PluginInstallStateEventTypert.Definition,
                                    PluginInstallLogEventTypert.Definition,
                                    SettingsDocumentUpdatedEventTypert.Definition,
                                    ConfigurationReloadEventTypert.Definition,
                                ]),
                            new TypertRemoteEventHost(launch.Home));
                        return Task.CompletedTask;
                    });
                    TypertHostConnection remoteConnection = null!;
                    await session.Context.RunAsync(owner =>
                    {
                        remoteConnection = new(owner, gateway, new(TypertPrincipal.Owner));
                        return Task.CompletedTask;
                    });
                    ((WebApplication)host).UseWebSockets();
                    ((WebApplication)host).MapCordisRemote(
                        "/remote",
                        remoteConnection,
                        (http, _) => Task.FromResult(http.Request.Headers.Authorization == authorization));
                    var management = new CordisManagement(
                        session,
                        (http, permission) =>
                            Task.FromResult(
                                http.Request.Headers.Authorization == authorization &&
                                (permission.Operation != "build" || permission.Package is { } package &&
                                    builds.Contains(package.Request.Name + "@" + package.Request.Version))),
                        toolchain);
                    management.Map((WebApplication)host);
                    await management.MountPluginManagerAsync(
                        session.Context,
                        registry,
                        host.Services.GetRequiredService<IHttpContextAccessor>(),
                        "Cordis.Cli.Management");
                }

                // Help and one-shot commands may request exit during activation. Still await
                // startup above so a real boot failure wins, then dispose the tree normally.
                if (exit.IsCompleted)
                    return await exit;
                await host.StartAsync();
                Console.WriteLine("Profile running: " + profile);
                foreach (var (name, directory) in toolchain.Bundles)
                    Console.WriteLine($"CLR package route: {name} -> {directory}");
                if (host is WebApplication web)
                    Console.WriteLine("Management: " + web.Urls.Single() + "/cordis");
                var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
                if (!exit.IsCompleted && !lifetime.ApplicationStopping.IsCancellationRequested)
                {
                    ready.Commit();
                    readiness.TrySetResult(true);
                }

                var shutdown = host.WaitForShutdownAsync();
                if (await Task.WhenAny(shutdown, exit) == exit)
                    host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                await shutdown;
                return exit.IsCompletedSuccessfully ? await exit : 0;
            }
            catch
            {
                shutdownRequest.Fail();
                throw;
            }
            finally
            {
                // HMR's existing readiness gate also settles when startup exits or fails.
                readiness.TrySetResult(false);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return shutdownRequest.Fail();
        }
    }

    private static IHost CreateHost(string? address, IHostLifetime lifetime)
    {
        if (address is null)
        {
            var application = Host.CreateApplicationBuilder();
            application.Services.AddSingleton(lifetime);
            return application.Build();
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(lifetime);
        builder.Services.AddHttpContextAccessor();
        builder.WebHost.UseUrls(address);
        return builder.Build();
    }
}
