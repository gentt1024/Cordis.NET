namespace Cordis.Clr;

/// <summary>A shared contract implemented by an explicitly named DLL entry point.</summary>
public interface IClrPluginModule
{
    /// <summary>
    /// Creates plugin.
    /// </summary>
    IPlugin CreatePlugin();
}
