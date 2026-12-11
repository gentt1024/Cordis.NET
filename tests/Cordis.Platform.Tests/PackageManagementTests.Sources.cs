using Cordis.Application;
using Cordis.Clr.Toolchain;
using Cordis.Clr;
using NuGet.Configuration;
using Xunit;

namespace Cordis.Platform.Tests;

public sealed partial class PackageManagementTests
{
    private async Task<(int Code, string Error)> RunProfileCliAsync(string profile, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "fixtures", "cli", "Cordis.Cli.dll"));
        foreach (var argument in new[] { "plugin", "--profile", profile }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
        return (process.ExitCode, await error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sdk_restore_uses_the_trusted_discovery_root(bool trailingSeparator)
    {
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "trusted, settings")).FullName;
        var root = trailingSeparator ? trusted + Path.DirectorySeparatorChar : trusted;
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            $"""<configuration><packageSources><clear/><add key="Approved" value="{Feed}"/></packageSources></configuration>""");
        var settings = Settings.LoadDefaultSettings(root);
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(directory, resolver, [Feed]);
        tools.UseNuGetSettings(settings, root);

        var package = await tools.PrepareProfilePackageAsync(
            "IndependentPlugin",
            "1.0.0",
            null,
            false,
            _ => true,
            _ =>
            {
            });
        using var assets = System.Text.Json.JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(package.Directory, "..", "..", "restore", "project.assets.json")));
        var paths = assets.RootElement.GetProperty("project").GetProperty("restore").GetProperty("configFilePaths");
        Assert.Equal(settings.GetConfigFilePaths(), paths.EnumerateArray().Select(path => path.GetString()));
    }

    [Fact]
    public async Task Sdk_restore_rejects_a_new_configuration_in_the_original_discovery_directory()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "trusted")).FullName;
        var settings = Settings.LoadDefaultSettings(trusted);
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(directory, resolver, [Feed]);
        tools.UseNuGetSettings(settings, trusted);
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            """<configuration><packageSources><clear/><add key="Replacement" value="https://rejected.invalid/index.json"/></packageSources></configuration>""");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.PrepareProfilePackageAsync(
            "IndependentPlugin",
            "1.0.0",
            null,
            false,
            _ => throw new InvalidOperationException("Unexpected build approval."),
            _ =>
            {
            }));
        Assert.Contains("configuration hierarchy", error.Message);
    }

    [Fact]
    public async Task Cli_distinguishes_explicit_HTTP_default_discovery_and_archive_only_add()
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "profile")).FullName;
        await File.WriteAllTextAsync(Path.Combine(profile, "package.json"), "{}");

        void Configure(string mapping) => File.WriteAllText(
            Path.Combine(directory, "NuGet.Config"),
            $"""
             <configuration><packageSources><clear/><add key="Local" value="{Feed}"/>
               <add key="Legacy" value="http://unused.invalid/index.json"/></packageSources>{mapping}</configuration>
             """);

        Configure("<packageSourceMapping><clear/></packageSourceMapping>");
        var archive = Path.Combine(Feed, "IndependentPlugin.1.0.0.nupkg");
        var explicitHttp = await RunProfileCliAsync(profile, "--source", "Legacy", "add", archive);
        Assert.Equal(1, explicitHttp.Code);
        Assert.Contains("Legacy", explicitHttp.Error);
        var uncertain = await RunProfileCliAsync(profile, "add", "IndependentPlugin@1.0.0");
        Assert.Equal(1, uncertain.Code);
        Assert.Contains("--source", uncertain.Error);
        Assert.Equal("{}", await File.ReadAllTextAsync(Path.Combine(profile, "package.json")));
        var local = await RunProfileCliAsync(profile, "--allow-build", "IndependentPlugin@1.0.0", "add", archive);
        Assert.True(local.Code == 0, local.Error);
        Configure(
            """
            <packageSourceMapping><clear/><packageSource key="Local"><package pattern="*"/></packageSource>
            <packageSource key="Legacy"><package pattern="IndependentPlugin"/></packageSource></packageSourceMapping>
            """);
        var selected = await RunProfileCliAsync(profile, "--source", "Local", "add", "IndependentPlugin@2.0.0");
        Assert.Equal(1, selected.Code);
        Assert.Contains("NU1100", selected.Error);
    }

    [Fact]
    public async Task Local_feed_spelling_follows_the_filesystem_and_URL_paths_remain_case_sensitive()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "policy")).FullName;
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            $"""
             <configuration><packageSources><clear/><add key="Local" value="{Feed}{Path.DirectorySeparatorChar}"/></packageSources>
               <packageSourceMapping><clear/><packageSource key="Local"><package pattern="IndependentPlugin"/></packageSource></packageSourceMapping></configuration>
             """);
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(
            directory,
            resolver,
            [Feed, "https://example.invalid/Feed/index.json"]);
        tools.UseNuGetSettings(Settings.LoadSpecificSettings(trusted, "NuGet.Config"));
        Assert.Contains("1.0.0", await tools.VersionsAsync("IndependentPlugin", Feed + Path.DirectorySeparatorChar));
        var alternate = Path.Combine(directory, "FEED");
        if (OperatingSystem.IsWindows() && Directory.Exists(alternate))
            Assert.Contains("1.0.0", await tools.VersionsAsync("IndependentPlugin", alternate));
        else
        {
            Directory.CreateDirectory(alternate);
            await Assert.ThrowsAsync<ArgumentException>(() => tools.VersionsAsync("IndependentPlugin", alternate));
        }

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.VersionsAsync("IndependentPlugin", "https://example.invalid/feed/index.json"));
        var root = Path.GetPathRoot(directory)!;
        using var roots = DotnetPluginToolchain.OpenOffline(directory, resolver, [root]);
        Assert.Equal(root, Assert.Single(roots.Sources));
        if (OperatingSystem.IsWindows())
        {
            const string share = @"\\server\share";
            using var unc = DotnetPluginToolchain.OpenOffline(directory, resolver, [share, share + @"\"]);
            Assert.Equal(share, Assert.Single(unc.Sources));
        }
    }

    [Theory]
    [InlineData("allowed")]
    [InlineData("different-bytes")]
    [InlineData("blocked-dependency")]
    [InlineData("tied-dependency")]
    [InlineData("blocked-root")]
    public async Task Explicit_archive_with_mapping_checks_root_bytes_and_transitive_admission(string scenario)
    {
        PackDependencyFixture(Feed, "Offline.Private", "1.0.0");
        PackDependencyFixture(Feed, "Offline.Root", "1.0.0", "1.0.0");
        var input = Path.Combine(directory, "selected.nupkg");
        File.Copy(Path.Combine(Feed, "Offline.Root.1.0.0.nupkg"), input);
        if (scenario == "different-bytes")
            using (var zip = System.IO.Compression.ZipFile.Open(input, System.IO.Compression.ZipArchiveMode.Update))
                zip.CreateEntry("selected-content.txt");

        var rule = scenario switch
        {
            "blocked-dependency" or "tied-dependency" => "Offline.Private",
            "blocked-root" => "Offline.Root",
            _ => "Unrelated.*"
        };
        var equalPriority = scenario == "tied-dependency" ? """<package pattern="Offline.Private"/>""" : "";
        var policy = Directory.CreateDirectory(Path.Combine(directory, "policy")).FullName;
        File.WriteAllText(
            Path.Combine(policy, "NuGet.Config"),
            $"""
             <configuration><packageSources><clear/><add key="Approved" value="{Feed}"/>
               <add key="Legacy" value="http://unused.invalid/index.json"/></packageSources>
              <packageSourceMapping><clear/><packageSource key="Approved"><package pattern="*"/>{equalPriority}</packageSource>
               <packageSource key="Legacy"><package pattern="{rule}"/></packageSource></packageSourceMapping></configuration>
             """);
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(
            directory,
            resolver,
            [Feed, "http://unused.invalid/index.json"]);
        tools.UseNuGetSettings(Settings.LoadSpecificSettings(policy, "NuGet.Config"));
        var approved = 0;

        Task<ProfileNuGetPackage> Prepare() => tools.PrepareProfilePackageAsync(
            input,
            null,
            null,
            false,
            package =>
            {
                Assert.Equal(input, package.Request.Source);
                Assert.Equal(
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input))),
                    package.ContentHash);
                approved++;
                return true;
            },
            _ =>
            {
            });

        if (scenario == "allowed")
        {
            Assert.Equal("1.0.0", (await Prepare()).Version);
            Assert.Equal(1, approved);
        }
        else
        {
            var error = await Record.ExceptionAsync(Prepare);
            Assert.NotNull(error);
            Assert.Contains(
                scenario switch
                {
                    "different-bytes" => "different bytes",
                    "blocked-root" or "tied-dependency" => "Legacy",
                    _ => "NU1100"
                },
                error.Message);
            Assert.Equal(0, approved);
        }
    }

    [Fact]
    public async Task Configured_sources_apply_native_mapping_before_host_admission()
    {
        var allowed = Directory.CreateDirectory(Path.Combine(directory, "allowed")).FullName;
        File.Copy(
            Path.Combine(Feed, "IndependentPlugin.1.0.0.nupkg"),
            Path.Combine(allowed, "IndependentPlugin.1.0.0.nupkg"));
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "trusted")).FullName;
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            $"""
             <configuration>
               <packageSources><clear/><add key="General" value="{allowed}"/><add key="Private" value="{Feed}"/></packageSources>
               <packageSourceMapping><clear/>
                 <packageSource key="General"><package pattern="*"/></packageSource>
                 <packageSource key="Private"><package pattern="IndependentPlugin"/></packageSource>
               </packageSourceMapping>
             </configuration>
             """);
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(directory, resolver, [allowed]);
        tools.UseNuGetSettings(Settings.LoadSpecificSettings(trusted, "NuGet.Config"));
        var request = new PackageRequest("IndependentPlugin", "1.0.0", allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.VersionsAsync(request.Name, allowed));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.InspectAsync(request));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.InspectAsync(
            request with
            {
                Source = Feed
            }));
        var called = false;
        var error = await Assert.ThrowsAsync<PackageToolException>(() => tools.PrepareProfilePackageAsync(
            request.Name,
            request.Version,
            null,
            false,
            _ => called = true,
            _ =>
            {
            }));
        Assert.Contains("NU1100", error.Message);
        Assert.False(called);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Configured_endpoint_requires_one_enabled_name(bool ambiguous)
    {
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "settings")).FullName;
        var extra = ambiguous ? $"<add key=\"Alias\" value=\"{Feed}\"/>" : "";
        var disabled = ambiguous
            ? ""
            : "<disabledPackageSources><add key=\"Feed\" value=\"true\"/></disabledPackageSources>";
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            $"""<configuration><packageSources><clear/><add key="Feed" value="{Feed}"/>{extra}</packageSources>{disabled}</configuration>""");
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(directory, resolver, [Feed]);
        tools.UseNuGetSettings(Settings.LoadSpecificSettings(trusted, "NuGet.Config"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.InspectAsync(
            new PackageRequest("IndependentPlugin", "1.0.0", Feed)));
        Assert.Contains(ambiguous ? "Multiple NuGet source names" : "disabled", error.Message);
    }

    [Fact]
    public async Task Unsigned_inspected_root_respects_configured_signature_policy_before_publish()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(directory, "trusted")).FullName;
        File.WriteAllText(
            Path.Combine(trusted, "NuGet.Config"),
            $"""<configuration><packageSources><clear/><add key="Private" value="{Feed}"/></packageSources><config><add key="signatureValidationMode" value="require"/></config></configuration>""");
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(directory, resolver, [Feed]);
        tools.UseNuGetSettings(Settings.LoadSpecificSettings(trusted, "NuGet.Config"));
        var inspected = await tools.InspectAsync(new PackageRequest("IndependentPlugin", "1.0.0", Feed));
        var error = await Assert.ThrowsAsync<PackageToolException>(() => tools.PrepareAsync(
            inspected,
            true,
            _ =>
            {
            }));
        var signatureVerificationEnabled = OperatingSystem.IsWindows() || string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_NUGET_SIGNATURE_VERIFICATION"),
            "true",
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(signatureVerificationEnabled ? "NU3004" : "signature verification is disabled", error.Message);
        Assert.False(error.Published);
    }
}
