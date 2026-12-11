using Cordis;

await using var context = new Context();
await context.RunAsync(ctx =>
{
    ctx.Provide("value", 17);
    if (!Equals(ctx.Reflect.Read("value"), 17))
        throw new InvalidOperationException("The provided service was not visible.");
    return Task.CompletedTask;
});

Console.WriteLine($"PASS dynamic={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
