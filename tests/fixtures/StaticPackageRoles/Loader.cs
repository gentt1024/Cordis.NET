using Cordis;
using Cordis.Loading;

await using var context = new Context();
await context.RunAsync(async ctx =>
{
    var activations = 0;
    var resolver = new StaticModuleResolver().Register(
        "fixture",
        new Plugin<object?>
        {
            Apply = (_, _) => activations++,
        });
    var loader = new Loader(ctx, resolver);
    await loader.CreateAsync(
        new EntryOptions
        {
            Id = "hello",
            Name = "fixture"
        });
    await loader.WaitAsync();
    if (activations != 1 || loader.Resolve("hello").Fiber?.State != FiberState.Active)
        throw new InvalidOperationException("The installed Loader did not activate the static module exactly once.");
});

Console.WriteLine($"PASS dynamic={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
