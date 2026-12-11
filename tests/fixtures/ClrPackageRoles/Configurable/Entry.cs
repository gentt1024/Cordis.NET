using Cordis;
using Cordis.Clr;
using Cordis.Configuration;

public sealed class Entry : IClrPluginModule
{
    public IPlugin CreatePlugin() => new Plugin<int>
    {
        Configuration = ConfigObject<int>
            .Create(raw =>
                raw is IReadOnlyDictionary<string, object?> values && values["value"] is int n && n > 0
                    ? ConfigResult<int>.Success(n)
                    : ConfigResult<int>.Failure("positive value required"))
            .Field(
                "value",
                ConfigDescriptor
                    .Number()
                    .WithMetadata(
                        new()
                        {
                            Min = 1,
                            Description = "Positive value"
                        })
                    .Volatile(),
                n => n)
            .Build(),
        Apply = (ctx, _) => ctx.Provide("value", ctx.Fiber.GetConfigReference<int>("value"))
    };
}
