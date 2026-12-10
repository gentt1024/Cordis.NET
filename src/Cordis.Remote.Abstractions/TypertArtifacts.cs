namespace Cordis.Remote;

/// <summary>Builds package declarations from author-generated descriptors.</summary>
public static class TypertArtifacts
{
    /// <summary>Build package schemas and reflected method signatures from compiler-generated descriptors.</summary>
    public static TypertContribution Contribution(
        string package,
        string exportName,
        IReadOnlyList<TypertInvocationDescriptor> descriptors)
    {
        var schemas = descriptors
            .SelectMany(descriptor => descriptor
                .Parameters.Select(parameter => parameter.Codec)
                .Append(descriptor.Result)
                .Concat(descriptor.Invocation is { } receiver ? [receiver.Codec] : []))
            .DistinctBy(codec => codec.TypeSymbol)
            .Select(codec => new TypertSchemaFactory(codec.TypeSymbol, () => codec.Schema))
            .ToArray();
        var services = descriptors
            .GroupBy(descriptor => descriptor.Service)
            .Select(group => new TypertServiceModel(
                group.Key,
                exportName,
                group
                    .Select(descriptor => new TypertMemberModel(
                        "method",
                        descriptor.Method,
                        "(" + string.Join(
                            ", ",
                            descriptor.Parameters.Select(parameter =>
                                parameter.Name + (parameter.AcceptsUndefined ? "?" : "") + ": " +
                                parameter.Codec.TypeSymbol)) +
                        "): " + (descriptor.IsStream ? "RemoteStream<" : "Promise<") + descriptor.Result.TypeSymbol +
                        ">"))
                    .ToArray(),
                []))
            .ToArray();
        return new(package, "host", schemas, new(services, [], []), descriptors);
    }
}
