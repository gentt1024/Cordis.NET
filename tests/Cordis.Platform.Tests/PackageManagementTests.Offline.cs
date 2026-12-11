using Cordis.Application;
using Cordis.Clr.Toolchain;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using System.Security.Cryptography;
using Cordis.Clr;
using Xunit;

namespace Cordis.Platform.Tests;

public sealed partial class PackageManagementTests
{
    private static void PackDependencyFixture(string feed, string id, string version, string? dependency = null)
    {
        using var package = ZipFile.Open(Path.Combine(feed, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
        using (var writer = new StreamWriter(package.CreateEntry(id + ".nuspec").Open()))
            writer.Write(
                $"<package><metadata><id>{id}</id><version>{version}</version><authors>fixture</authors><description>fixture</description>" +
                (dependency is null
                    ? ""
                    : $"<dependencies><dependency id=\"Offline.Private\" version=\"[{dependency}]\" /></dependencies>") +
                "</metadata></package>");
        package.CreateEntry("lib/net11.0/_._");
    }

    [Fact]
    public async Task First_lock_materializes_only_the_selected_graph_using_the_consumers_permissions()
    {
        const string name = "Offline.Consumer";
        const string range = "[1.0,3.0)";
        PackDependencyFixture(Feed, "Offline.Private", "1.0.0");
        PackDependencyFixture(Feed, name, "1.5.0", "1.0.0");
        var producer = Directory.CreateDirectory(Path.Combine(directory, "owner")).FullName;
        await using var resolver = new ClrModuleResolver();
        using var owner = DotnetPluginToolchain.OpenOffline(producer, resolver, [Feed]);
        var approved = await owner.PrepareProfilePackageAsync(
            name,
            range,
            null,
            false,
            _ => true,
            _ =>
            {
            });
        var ownerLock = Path.Combine(
            producer,
            ".cordis",
            "nuget",
            name.ToLowerInvariant(),
            approved.Graph,
            "restore",
            "packages.lock.json");
        var lockFile = Path.Combine(directory, "owner.lock.json");
        File.Copy(ownerLock, lockFile);
        var original = await File.ReadAllBytesAsync(lockFile);
        PackDependencyFixture(Feed, name, "1.0.0");
        PackDependencyFixture(Feed, name, "2.0.0");

        var profile = Directory.CreateDirectory(Path.Combine(directory, "fresh")).FullName;
        var manifest = Path.Combine(profile, "package.json");
        var declaration = System.Text.Json.JsonSerializer.Serialize(
            new
            {
                dependencies = new Dictionary<string, string>
                {
                    [name] = range,
                    ["Other"] = "link:./missing"
                },
                dsh = new
                {
                    profile = new
                    {
                        restore = new Dictionary<string, string>
                        {
                            [name] = approved.Graph
                        }
                    }
                }
            });
        await File.WriteAllTextAsync(manifest, declaration);
        using var consumer = DotnetPluginToolchain.OpenOffline(profile, resolver, [Feed]);
        var retained = Path.Combine(profile, ".cordis", "nuget");
        var approvals = 0;

        bool Approve(PackageInspection inspection)
        {
            approvals++;
            Assert.Equal("1.5.0", inspection.Request.Version);
            return true;
        }

        Task<ProfileNuGetPackage> Restore() => consumer.RestoreProfilePackageFromLockAsync(
            name,
            lockFile,
            Approve,
            _ =>
            {
            });

        await File.AppendAllTextAsync(lockFile, " ");
        await Assert.ThrowsAsync<InvalidDataException>(Restore);
        await File.WriteAllBytesAsync(lockFile, original);
        await File.WriteAllTextAsync(manifest, declaration.Replace(range, "1.0.0", StringComparison.Ordinal));
        await Assert.ThrowsAsync<InvalidDataException>(Restore);
        await File.WriteAllTextAsync(manifest, declaration);
        // Even owner-approved bytes must be compatible with the consumer's native restore project.
        var obsolete = Encoding.UTF8.GetString(original).Replace("net11.0", "net10.0", StringComparison.Ordinal);
        Assert.NotEqual(Encoding.UTF8.GetString(original), obsolete);
        var obsoleteBytes = Encoding.UTF8.GetBytes(obsolete);
        var obsoleteGraph = Convert.ToHexString(
            SHA256.HashData((byte[])[.. Encoding.UTF8.GetBytes(range + "\0"), .. obsoleteBytes]));
        await File.WriteAllBytesAsync(lockFile, obsoleteBytes);
        await File.WriteAllTextAsync(
            manifest,
            declaration.Replace(approved.Graph, obsoleteGraph, StringComparison.Ordinal));
        var sdkLog = new StringBuilder();
        await Assert.ThrowsAsync<PackageToolException>(() => consumer.RestoreProfilePackageFromLockAsync(
            name,
            lockFile,
            Approve,
            line => sdkLog.AppendLine(line)));
        Assert.Contains("NU1004", sdkLog.ToString());
        await File.WriteAllBytesAsync(lockFile, original);
        await File.WriteAllTextAsync(manifest, declaration);

        var config = new XDocument(
            new XElement(
                "configuration",
                new XElement(
                    "packageSources",
                    new XElement("clear"),
                    new XElement("add", new XAttribute("key", "Allowed"), new XAttribute("value", Feed)),
                    new XElement("add", new XAttribute("key", "Restricted"), new XAttribute("value", producer))),
                XElement.Parse(
                    """<packageSourceMapping><clear/><packageSource key="Allowed"><package pattern="*"/></packageSource><packageSource key="Restricted"><package pattern="Offline.Private"/></packageSource></packageSourceMapping>""")));
        config.Save(Path.Combine(directory, "NuGet.Config"));
        using var mapped = DotnetPluginToolchain.OpenOffline(profile, resolver, [Feed]);
        mapped.UseNuGetSettings(NuGet.Configuration.Settings.LoadSpecificSettings(directory, "NuGet.Config"));
        var denied = new StringBuilder();
        await Assert.ThrowsAsync<PackageToolException>(() => mapped.RestoreProfilePackageFromLockAsync(
            name,
            lockFile,
            Approve,
            line => denied.AppendLine(line)));
        Assert.Contains("Offline.Private", denied.ToString());
        var packagePath = Path.Combine(Feed, name + ".1.5.0.nupkg");
        var backup = await File.ReadAllBytesAsync(packagePath);
        File.Delete(packagePath);
        await Assert.ThrowsAsync<PackageToolException>(Restore);
        await File.WriteAllBytesAsync(packagePath, backup);
        using (var archive = ZipFile.Open(packagePath, ZipArchiveMode.Update))
            archive.CreateEntry("changed.txt");
        await Assert.ThrowsAsync<PackageToolException>(Restore);
        await File.WriteAllBytesAsync(packagePath, backup);
        Assert.Equal(0, approvals);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            consumer.RestoreProfilePackageFromLockAsync(
                name,
                lockFile,
                _ => false,
                _ =>
                {
                }));
        Assert.False(Directory.Exists(retained));
        Assert.Equal(declaration, await File.ReadAllTextAsync(manifest));

        var restored = await Restore();
        Assert.Equal(approved.Graph, restored.Graph);
        Assert.Equal(approved.Version, restored.Version);
        var metadata = Path.Combine(retained, name.ToLowerInvariant(), restored.Graph, "restore");
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(metadata, "packages.lock.json")));
        Assert.True(File.Exists(Path.Combine(metadata, "project.assets.json")));
        Assert.Equal(restored, await Restore());
        Assert.Equal(1, approvals);
        Assert.Equal(declaration, await File.ReadAllTextAsync(manifest));
    }

    [Fact]
    public async Task NuGet_only_restore_prepares_the_requested_roots_and_commits_their_selection_once()
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "mixed")).FullName;
        var path = Path.Combine(profile, "package.json");
        const string original =
            """{"dependencies":{"Author":"link:../unavailable","Offline.First":"1.0.0","Offline.Last":"1.0.0"},"dsh":{"profile":{"bundles":["Author"]}}}""";
        await File.WriteAllTextAsync(path, original);
        var patch = Path.Combine(profile, "cordis.patch.yml");
        await File.WriteAllTextAsync(patch, "# retained author configuration");
        PackDependencyFixture(Feed, "Offline.First", "1.0.0");
        PackDependencyFixture(Feed, "Offline.Last", "1.0.0");
        await using var resolver = new ClrModuleResolver();
        using var packages = DotnetPluginToolchain.OpenOffline(profile, resolver, [Feed]);
        var attempts = new List<string>();
        bool approveLast = false;

        Task<ProfilePackageSave> Restore(string? name) => packages.RestoreProfileNuGetPackagesAsync(
            name,
            package =>
            {
                attempts.Add(package.Request.Name);
                return package.Request.Name != "Offline.Last" || approveLast;
            },
            _ =>
            {
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => Restore(null));
        Assert.Equal(new[] { "Offline.First", "Offline.Last" }, attempts);
        Assert.Equal(original, await File.ReadAllTextAsync(path));
        approveLast = true;
        var single = await Restore("offline.first");
        Assert.Equal("Offline.First", Assert.Single(single.Manifest.RestoreGraphs).Key);
        var all = await Restore(null);
        Assert.Equal(2, all.Manifest.RestoreGraphs.Count);
        Assert.Equal(new[] { "Author" }, all.Manifest.Bundles);
        Assert.Equal(
            "../unavailable",
            Path
                .GetRelativePath(profile, Assert.Single(all.Manifest.LinkedRoots).Directory)
                .Replace(Path.DirectorySeparatorChar, '/'));
        Assert.False((await Restore(null)).Changed);
        foreach (var selection in new[] { "Offline.First", "--packages-only" })
        {
            var cli = await RunProfileCliAsync(profile, "--source", Feed, "install", selection);
            Assert.True(cli.Code == 0, cli.Error);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Restore("Author"));
        Assert.Equal("# retained author configuration", await File.ReadAllTextAsync(patch));
    }

    [Fact]
    public async Task Offline_restore_pins_latest_stable_and_retains_independent_native_graphs()
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "offline")).FullName;
        await File.WriteAllTextAsync(Path.Combine(profile, "package.json"), "{}");
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(profile, resolver, [Feed]);

        // These ordinary packages require different versions of a private dependency. They have no plugin entries.
        PackDependencyFixture(Feed, "Offline.Private", "1.0.0");
        PackDependencyFixture(Feed, "Offline.Private", "2.0.0");
        PackDependencyFixture(Feed, "Offline.Left", "1.0.0", "1.0.0");
        PackDependencyFixture(Feed, "Offline.Left", "2.0.0-preview.1", "2.0.0");
        PackDependencyFixture(Feed, "Offline.Right", "2.0.0", "2.0.0");
        var left = await tools.PrepareProfilePackageAsync(
            "Offline.Left",
            null,
            null,
            false,
            inspection => inspection.Request.Version == "1.0.0",
            _ =>
            {
            });
        var right = await tools.PrepareProfilePackageAsync(
            "Offline.Right",
            "[2.0,3.0)",
            null,
            false,
            inspection => inspection.Request.Version == "2.0.0",
            _ =>
            {
            });
        Assert.Equal("1.0.0", left.Declaration);
        Assert.Equal("[2.0,3.0)", right.Declaration);
        Assert.False(left.IsBundle);
        Assert.False(right.IsBundle);
        foreach (var (package, expected) in new[] { (left, "1.0.0"), (right, "2.0.0") })
        {
            var explanation = new StringBuilder();
            await tools.WhyAsync(
                package.Name,
                package.Declaration,
                package.Graph,
                "Offline.Private",
                chunk => explanation.Append(chunk));
            Assert.Contains(package.Name, explanation.ToString());
            Assert.Contains($"Offline.Private@{expected} ", explanation.ToString());
        }

        // Repair a missing payload from its retained standard lock, even after another stable feed version appears.
        PackDependencyFixture(Feed, "Offline.Left", "1.1.0", "2.0.0");
        Directory.Delete(left.Directory, recursive: true);
        Assert.Equal(left.Version, tools.ReadLockedVersion(left.Name, left.Declaration, left.Graph));
        var repaired = await tools.PrepareProfilePackageAsync(
            left.Name,
            left.Declaration,
            left.Graph,
            false,
            _ => true,
            _ =>
            {
            });
        Assert.Equal(left, repaired);
        using var disconnected = DotnetPluginToolchain.OpenOffline(profile, resolver, []);
        Assert.Equal(
            left,
            await disconnected.PrepareProfilePackageAsync(
                left.Name,
                left.Declaration,
                left.Graph,
                false,
                _ => throw new InvalidOperationException("No rebuild expected."),
                _ =>
                {
                }));
        Assert.Throws<InvalidDataException>(() => tools.ReadProfilePackage(left.Name, "[1.0,2.0)", left.Graph));
        await File.WriteAllTextAsync(
            Path.Combine(profile, "package.json"),
            $$"""{"dependencies":{"Offline.Left":"1.0.0"},"dsh":{"profile":{"restore":{"Offline.Left":"{{left.Graph}}" } } } }""");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DotnetPluginToolchain.DeleteRetainedArtifactAsync(profile, left.Name, left.Graph));
        await DotnetPluginToolchain.DeleteRetainedArtifactAsync(profile, right.Name, right.Graph);
        Assert.False(Directory.Exists(right.Directory));
        Assert.True(Directory.Exists(left.Directory));
    }

    [Fact]
    public async Task Offline_add_rejects_an_installation_bundle_excluding_this_Host_before_saving()
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "offline")).FullName;
        var manifest = Path.Combine(profile, "package.json");
        await File.WriteAllTextAsync(manifest, "{}");
        var source = Directory.CreateDirectory(Path.Combine(directory, "local")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(source, "Plain.csproj"),
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");
        var shipped = Directory.CreateDirectory(Path.Combine(directory, "shipped")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(shipped, "package.json"),
            """{"dsh":{"bundle":{"platforms":["haiku"]}}}""");
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(profile, resolver, []);
        await Assert.ThrowsAnyAsync<PlatformNotSupportedException>(() => tools.AddProfilePackagesAsync(
            [source],
            _ => false,
            _ =>
            {
            },
            installationBundles: new Dictionary<string, string>
            {
                ["Plain"] = shipped
            }));
        Assert.Equal("{}", await File.ReadAllTextAsync(manifest));
    }

    [Fact]
    public async Task Explicit_archive_pins_approved_bytes_and_produces_an_importable_bundle_offline()
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "offline")).FullName;
        await File.WriteAllTextAsync(Path.Combine(profile, "package.json"), "{}");
        await using var resolver = new ClrModuleResolver();
        using var tools = DotnetPluginToolchain.OpenOffline(profile, resolver, []);
        // The host's own central package management is outside this isolated restore project.
        await File.WriteAllTextAsync(Path.Combine(profile, "Directory.Packages.props"), "<incomplete>");
        var path = Path.Combine(Feed, "IndependentPlugin.1.0.0.nupkg");
        var refusals = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.PrepareProfilePackageAsync(
            path,
            null,
            null,
            false,
            inspection =>
            {
                refusals++;
                Assert.Equal(path, inspection.Request.Source);
                return false;
            },
            _ =>
            {
            }));
        Assert.Equal(1, refusals);
        Assert.False(Directory.Exists(Path.Combine(profile, ".cordis", "nuget")));
        await tools.AddProfilePackagesAsync(
            [path],
            inspection => inspection.Request.Version == "1.0.0",
            _ =>
            {
            });
        var manifest = PackageManifest.Read(Path.Combine(profile, "package.json"));
        Assert.Contains("IndependentPlugin", manifest.Bundles);
        var published = tools.ReadProfilePackage(
            "IndependentPlugin",
            "1.0.0",
            manifest.RestoreGraphs["IndependentPlugin"]);
        Assert.True(published.IsBundle);
        File.Delete(path);
        var retained = await tools.PrepareProfilePackageAsync(
            published.Name,
            published.Declaration,
            published.Graph,
            false,
            _ => false,
            _ =>
            {
            });
        Assert.Equal(published, retained);
        await using var reopenedResolver = new ClrModuleResolver();
        using var reopened = await DotnetPluginToolchain.OpenForRunAsync(profile, reopenedResolver, []);
        Assert.Equal(published.Directory, reopened.Bundles[published.Name]);
        Assert.NotNull((await reopenedResolver.ResolveAsync("nuget:independentplugin", new Uri("file:///"))).Plugin);
    }
}
