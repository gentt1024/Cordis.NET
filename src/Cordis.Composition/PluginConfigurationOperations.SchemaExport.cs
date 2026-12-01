namespace Cordis.Composition;

/// <summary>Both independent declaration exports read at one content/activation checkpoint.</summary>
/// <param name="EntryId">The live entry.</param>
/// <param name="Revision">The same fence used by configuration edits.</param>
/// <param name="Schemastery">The uid/refs declaration envelope.</param>
/// <param name="JsonSchema">The JSON Schema 2020-12 declaration projection.</param>
public sealed record ConfigurationSchemaView(
    string EntryId,
    string Revision,
    ConfigurationSchemaExport Schemastery,
    ConfigurationSchemaExport JsonSchema);

public sealed partial class PluginConfigurationOperations
{
    /// <summary>Export the mounted entry's captured declaration at its current source revision.</summary>
    /// <remarks>Reading the declaration does not reconcile the profile or execute validators or lazy builders.
    /// Defaults can contain sensitive data. Hosts must authorize this full configuration endpoint separately from redacted settings.</remarks>
    public Task<ConfigurationSchemaView> ReadConfigurationSchemasAsync(
        string entryId,
        CancellationToken cancellationToken = default) =>
        ReadSchemasCoreAsync(entryId, cancellationToken);

    private async Task<ConfigurationSchemaView> ReadSchemasCoreAsync(
        string entryId,
        CancellationToken cancellationToken)
    {
        ConfigurationSchemaView result = null!;
        await ConfigurationTransactionAsync(
            async () =>
            {
                var layers = (await ProfileComposition.RefreshAsync(launch)).Layers;
                await include.Context.RunAsync(context =>
                {
                    var entry = EditableEntry(entryId);
                    var descriptor = entry.Fiber!.ConfigDescription ??
                        throw new Refusal("no-configuration-description");
                    result = new(
                        entryId,
                        Revision(entry, layers),
                        ConfigurationSchemaExporter.ToSchemastery(descriptor),
                        ConfigurationSchemaExporter.ToJsonSchema(descriptor));
                    return Task.CompletedTask;
                });
            },
            cancellationToken);
        return result;
    }
}
