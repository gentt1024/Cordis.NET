using Microsoft.Build.Framework;

namespace Cordis.Clr.Build;

/// <summary>Complete the SDK's publish item graph in the current dotnet MSBuild process.</summary>
public sealed class CompleteLocalOutput : Microsoft.Build.Utilities.Task
{
    [Required]
    public string Project
    {
        get;
        set;
    } = "";

    [Required]
    public string Declaration
    {
        get;
        set;
    } = "";

    [Required]
    public string Configuration
    {
        get;
        set;
    } = "";

    [Required]
    public string Framework
    {
        get;
        set;
    } = "";

    public string Runtime
    {
        get;
        set;
    } = "";

    [Required]
    public string PackageId
    {
        get;
        set;
    } = "";

    [Required]
    public string Version
    {
        get;
        set;
    } = "";

    [Required]
    public string AssemblyFile
    {
        get;
        set;
    } = "";

    [Required]
    public string InputsFile
    {
        get;
        set;
    } = "";

    public override bool Execute()
    {
        try
        {
            var result = LocalOutput.Run(
                Project,
                Declaration,
                Configuration,
                Framework,
                Runtime,
                PackageId,
                Version,
                AssemblyFile,
                InputsFile,
                "complete");
            if (result is not null)
                Log.LogMessage(MessageImportance.Normal, result);
            return true;
        }
        catch (Exception error)
        {
            Log.LogErrorFromException(error);
            return false;
        }
    }
}
