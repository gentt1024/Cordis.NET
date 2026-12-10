using System.Text.Json;

namespace Cordis.Remote;

/// <summary>The resolved Client Context, projected request fields and Host cancellation for a waterfall.</summary>
public sealed record TypertRemoteEventRequest(Context Agent, JsonElement Data, CancellationToken CancellationToken);
