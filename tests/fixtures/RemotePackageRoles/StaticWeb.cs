using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Cordis;
using Cordis.AspNetCore;
using Cordis.Remote;
using RemoteRoles;

if (RuntimeFeature.IsDynamicCodeSupported)
    throw new Exception("Expected the native executable.");
await using var root = new Context();
await using var app = WebApplication.CreateSlimBuilder().Build();
app.Urls.Add("http://127.0.0.1:0");
await root.RunAsync(owner =>
{
    var registry = new TypertRegistry(owner);
    owner.Provide("echo:remote", new Echo());
    registry.Register(owner, EchoTypert.Contribution("StaticApi"));
    var connection = new TypertHostConnection(owner, new TypertGateway(owner, registry), new(TypertPrincipal.Owner));
    owner.Effect(() => (IAsyncDisposable)connection);
    app.MapCordisRemote("/remote", connection, (_, method) => Task.FromResult(method == "echo/Message"));
    return Task.CompletedTask;
});
await app.StartAsync();
try
{
    using var client = new HttpClient
    {
        BaseAddress = new Uri(app.Urls.Single())
    };
    using var request = new StringContent(
        """{"type":"client-request","rpcId":"one","method":"echo/Message","payload":{"args":{"text":"aot"}}}""",
        Encoding.UTF8,
        "application/json");
    using var response = await client.PostAsync("/remote/echo/Message", request);
    response.EnsureSuccessStatusCode();
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var result = doc.RootElement.GetProperty("result");
    if (!result.GetProperty("ok").GetBoolean() || result.GetProperty("value").GetString() != "reply:aot")
        throw new Exception("Native RPC failed: " + result);
}
finally
{
    await app.StopAsync();
}

Console.WriteLine("PASS static-remote DynamicCodeSupported=false");
