using Cordis;
using Cordis.Clr;
using System.Diagnostics;

public sealed class Entry : IClrPluginModule
{
    private static string Revision => "v1";

    public IPlugin CreatePlugin() => new Plugin<object?>
    {
        Apply = (context, _) =>
        {
            var activity = Activity.Current;
            while (activity is not null && (activity.Source.Name != "Cordis.Extensions.Hmr" ||
                       activity.OperationName != "complete.reconcile"))
                activity = activity.Parent;
            File.AppendAllText(
                "activations.tsv",
                $"{Revision}\t{activity?.Id}\t{DateTime.UtcNow:O}{Environment.NewLine}");
            if (Revision == "fail-activation")
                throw new InvalidOperationException("Intentional plugin Apply failure");
            context.Provide("probe", (Func<string>)(() => Revision));
        }
    };
}
