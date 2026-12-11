using Cordis.Typert;

namespace Cordis.Remote;

/// <summary>Generated TypeScript module and declaration, produced from the same Host descriptors.</summary>
public sealed record TypertClientArtifact(string Module, string Declaration);

/// <summary>Emits JavaScript clients from native Typert declarations.</summary>
public static partial class TypertClientGenerator
{
    /// <summary>Emit typed Client methods borrowing the shared Connection runtime. Unsupported schema constructs fail generation.</summary>
    public static TypertClientArtifact GenerateClient(TypertContribution contribution)
    {
        ArgumentNullException.ThrowIfNull(contribution);

        static ClientCodec Codec(TypertCodec codec, bool output = false) => new(
            output ? codec.ResultSchema : codec.Schema,
            ReferenceEquals(codec, TypertCodec.Void),
            codec.AcceptsUndefined,
            codec.ResultMetadata,
            codec.TypeSymbol);

        var artifact = ClientEmitter.Generate(
            contribution
                .Invocations.Select(descriptor => new ClientMethod(
                    descriptor.Endpoint,
                    descriptor.Namespace,
                    descriptor.Method,
                    descriptor
                        .Parameters.Select(parameter => new ClientParameter(
                            parameter.Wire,
                            Codec(parameter.Codec),
                            parameter.AcceptsUndefined,
                            parameter.Lookup,
                            parameter.Name,
                            parameter.Description))
                        .ToArray(),
                    Codec(descriptor.Result, output: true) with
                    {
                        Description = descriptor.ResultDescription
                    },
                    descriptor.IsStream,
                    descriptor.Invocation is { } receiver
                        ? new(receiver.Context, receiver.Wire, Codec(receiver.Codec))
                        : null,
                    descriptor.Scope is { } scope ? new(scope.Context, scope.Wire) : null,
                    descriptor.Uplink is { } uplink ? Codec(uplink) : null,
                    descriptor.Service,
                    descriptor.Id,
                    descriptor.Implementation,
                    descriptor.Description,
                    descriptor.Cancellation))
                .ToArray(),
            contribution.Package);
        return new(artifact.Module, artifact.Declaration);
    }
}
