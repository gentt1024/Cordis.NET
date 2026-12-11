using System.Reflection;

namespace Cordis.Remote;

/// <summary>Exports generated Typert declarations from a module entry without activating the plugin.</summary>
public interface ITypertArtifactProvider
{
    /// <summary>Creates a contribution for this module generation.</summary>
    TypertContribution CreateTypertContribution();
}

/// <summary>Assembly identities shared by dynamically loaded modules that export Remote contracts.</summary>
public static class CordisRemote
{
    /// <summary>Additional host contracts required by Remote plugins.</summary>
    public static IReadOnlyList<Assembly> SharedContracts
    {
        get;
    } =
        Array.AsReadOnly(new[] { typeof(Scoping.Scope).Assembly, typeof(ITypertArtifactProvider).Assembly });
}
