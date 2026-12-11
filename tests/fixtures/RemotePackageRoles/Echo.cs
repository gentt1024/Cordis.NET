using System.Text.Json.Serialization;
using Cordis.Remote;

namespace RemoteRoles;

/// <summary>Wire formats for the echo service.</summary>
[JsonSerializable(typeof(string))]
public partial class RoleJson : JsonSerializerContext;

/// <summary>A service invoked from both the dynamic and static hosts.</summary>
[RemoteService("echo:remote", typeof(RoleJson), Namespace = "echo")]
public partial class Echo
{
    /// <summary>Returns the received text with a reply prefix.</summary>
    [RemoteMethod]
    public Task<string> Message(string text) => Task.FromResult("reply:" + text);
}
