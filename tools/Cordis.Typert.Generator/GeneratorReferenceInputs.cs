using System.Collections.Immutable;
using Cordis.Typert.Generator.Model;
using Microsoft.CodeAnalysis;

namespace Cordis.Typert.Generator;

internal static class GeneratorReferenceInputs
{
    internal static IncrementalValueProvider<string> ProjectDirectory(
        IncrementalGeneratorInitializationContext context) =>
        context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.MSBuildProjectDirectory", out var directory)
                ? directory
                : Directory.GetCurrentDirectory());

    internal static IncrementalValueProvider<ImmutableArray<(string Identity, AdditionalText File)>> Documentation(
        IncrementalGeneratorInitializationContext context) =>
        context
            .AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (input, _) =>
            {
                var (file, options) = input;
                return options
                    .GetOptions(file)
                    .TryGetValue("build_metadata.AdditionalFiles.CordisTypertAssemblyIdentity", out var identity)
                    ? (Identity: identity, File: file)
                    : (Identity: "", File: file);
            })
            .Where(static input => input.Identity.Length != 0)
            .Collect();

    internal static Dictionary<string, NativeXmlDocumentation> Read(
        ImmutableArray<(string Identity, AdditionalText File)> documentation,
        CancellationToken token) =>
        documentation
            .GroupBy(value => value.Identity, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => NativeXmlDocumentation.FromFiles(group.Key, group.Select(value => value.File), token),
                StringComparer.Ordinal);
}
