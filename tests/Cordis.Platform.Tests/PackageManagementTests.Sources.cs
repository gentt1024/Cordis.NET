using Cordis.Clr;
using Cordis.Composition;
using NuGet.Configuration;
using Xunit;

namespace Cordis.Platform.Tests;

public sealed partial class PackageManagementTests
{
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
