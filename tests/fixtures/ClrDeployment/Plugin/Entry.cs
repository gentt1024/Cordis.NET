using System.Text.Json;
using Cordis;
using Cordis.Clr;

namespace DeploymentPlugin;

public sealed class Entry : IClrPluginModule
{
    public int Value => 17;

    private string ReadValue() => JsonSerializer.Serialize(Value);

    public IPlugin CreatePlugin() =>
        new Plugin<object?>
        {
            Inject = ["trace"],
            Apply = (context, _) =>
            {
                var trace = context.Get<List<string>>("trace")!;
                context.Provide("deployment-result", (Func<string>)ReadValue);
                context.Effect(() => (Action)(() => trace.Add("disposed")));
            },
        };
}
