using Cordis;
using Cordis.Services;

await using var context = new Context();
await context.RunAsync(async ctx =>
{
    var sink = new ConsoleExporter(
        ctx,
        new()
        {
            Colors = 0,
            ShowTime = ""
        },
        TextWriter.Null);
    var text = sink.Render(new(1, DateTimeOffset.UnixEpoch, "probe", LogLevel.Info, ["hello"], new(ctx.Fiber)));
    if (text != "[I] probe hello")
        throw new InvalidOperationException(text);
    await new TimerService(ctx).TimeoutAsync(TimeSpan.FromMilliseconds(2));
});

Console.WriteLine($"PASS dynamic={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
