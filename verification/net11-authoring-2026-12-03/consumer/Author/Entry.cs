using Cordis;
using Cordis.Clr;

public sealed class Entry : IClrPluginModule
{
    public IPlugin CreatePlugin() => new Plugin<object?>
    {
        Apply = (ctx, _) => ctx.Provide("probe", (Func<string>)(() => "v1"))
    };
}
