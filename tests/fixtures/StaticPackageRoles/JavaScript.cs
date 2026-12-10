using Cordis;
using Cordis.JavaScript;

await using var context = new Context();
await context.RunAsync(ctx =>
{
    ctx.Provide("seed", 7);
    var value = new JintExpressionEvaluator().Evaluate("seed * 6", ctx);
    if (Convert.ToDouble(value) != 42)
        throw new InvalidOperationException("The expression could not read the context service.");
    return Task.CompletedTask;
});

Console.WriteLine($"PASS dynamic={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
