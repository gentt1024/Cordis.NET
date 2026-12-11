using Cordis.Remote;

namespace Cordis.Composition.Tests;

internal static class RemoteTestPeer
{
    internal static async Task<TypertPeer> CreateAsync(Context owner, TypertPrincipal principal)
    {
        TypertPeer peer = null!;
        await owner.RunAsync(ctx =>
        {
            peer = new(ctx, new(principal));
            return Task.CompletedTask;
        });
        return peer;
    }
}
