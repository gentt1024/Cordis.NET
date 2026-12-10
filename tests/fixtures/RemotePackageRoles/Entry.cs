using Cordis;
using Cordis.Clr;
using Cordis.Remote;

namespace RemoteRoles;

/// <summary>Exports the generated declarations and provides the service at activation.</summary>
public sealed class Entry : IClrPluginModule, ITypertArtifactProvider
{
    /// <inheritdoc />
    public IPlugin CreatePlugin() => new Plugin<object?>
    {
        Apply = (context, _) => context.Provide("echo:remote", new Echo())
    };

    /// <inheritdoc />
    public TypertContribution CreateTypertContribution() => EchoTypert.Contribution("RemoteAuthor");
}
