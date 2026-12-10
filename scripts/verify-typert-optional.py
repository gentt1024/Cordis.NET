"""Exercise generated optional Remote parameters with the repository's compiled tools and runtime."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET


def verify_reference_edits(project, model, dotnet, run):
    domain = project.parent.parent / "Domain"
    domain.mkdir()
    (domain / "Domain.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework>'
        '<GenerateDocumentationFile>true</GenerateDocumentationFile></PropertyGroup></Project>', encoding="utf-8")
    tree = ET.parse(project)
    items = ET.SubElement(tree.getroot(), "ItemGroup")
    ET.SubElement(items, "ProjectReference", Include="../Domain/Domain.csproj")
    ET.SubElement(items, "CordisTypertModelRoot", Include="Envelope")
    tree.write(project, encoding="utf-8")
    (project.parent / "Envelope.cs").write_text("public record Envelope(Domain Data, int Limit = Domain.Limit);",
                                                encoding="utf-8")
    declaration = """/// <summary>Domain documentation</summary>
public class Domain
{
    /// <summary>Contract documentation</summary>
    public const int Limit = 3;
    private int Compute() => 1;
}
"""
    def build(label, code, extract, *properties):
        (domain / "Domain.cs").write_text(code, encoding="utf-8")
        log = run("reference-" + label, [dotnet, "build", project, "-c", "Release", *properties])
        assert (b"CORDISTYPERT extract-model completed." in log) == extract, label
        return model.read_bytes()

    original = build("initial", declaration, True)
    assert b"Domain documentation" in original
    assert build("private", declaration.replace("=> 1", "=> 2"), False) == original
    documented = declaration.replace("Domain documentation", "Revised documentation")
    xml_model = build("xml", documented, True)
    assert b"Revised documentation" in xml_model
    changed = documented.replace("Limit = 3", "Limit = 7")
    contract = build("contract", changed, True)
    assert xml_model != contract
    model.write_bytes(b"corrupt")
    assert build("recovery", changed, True) == contract
    assert build("implementation", changed, True, "-p:ProduceReferenceAssembly=false") == contract
    assert build("implementation-private", changed.replace("=> 1", "=> 2"), True,
                 "-p:ProduceReferenceAssembly=false") == contract


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--output", type=Path)
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = (options.output or root / "artifacts/typert-optional").resolve()
    output.mkdir(parents=True, exist_ok=True)
    source = Path(tempfile.mkdtemp(prefix="cordis-typert-optional-"))
    shutil.copyfile(root / "global.json", source / "global.json")
    dotnet = Path(shutil.which(options.dotnet) or options.dotnet).resolve()
    env = dict(os.environ, DOTNET_ROOT=str(dotnet.parent), DOTNET_CLI_UI_LANGUAGE="en")
    env["PATH"] = str(dotnet.parent) + os.pathsep + env.get("PATH", "")
    generator = root / "tools/Cordis.Typert.Generator/bin/Release/net11.0/Cordis.Typert.Generator.dll"
    compiler = root / "tools/Cordis.Typert.Compiler/bin/Release/net11.0/Cordis.Typert.Compiler.dll"
    core = root / "src/Cordis.Core/bin/Release/net11.0/Cordis.Core.dll"
    remote = [root / "src" / ("Cordis." + name) / "bin/Release/net11.0" / ("Cordis." + name + ".dll")
              for name in ("Scope", "Remote.Abstractions", "Remote")]
    for prerequisite in (generator, compiler, core, *remote):
        if not prerequisite.is_file():
            raise RuntimeError("Build the Release tools and Remote first: " + str(prerequisite))
    steps = []
    status = "failed"

    def run(name, command, expected_failure=False):
        process = subprocess.run([str(value) for value in command], cwd=source, env=env, capture_output=True)
        data = process.stdout + process.stderr
        (output / (name + ".log")).write_bytes(data)
        steps.append({"name": name, "exitCode": process.returncode, "expectedFailure": expected_failure})
        print(name, "exit", process.returncode, flush=True)
        if (process.returncode != 0) != expected_failure:
            print(data.decode("utf-8", "replace")[-10000:])
            raise RuntimeError(name + " failed")
        return data

    def project(name, client_model=None):
        folder = source / name
        folder.mkdir()
        element = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
        properties = ET.SubElement(element, "PropertyGroup")
        values = {
            "TargetFramework": "net11.0", "LangVersion": "14.0", "Nullable": "enable",
            "ImplicitUsings": "enable", "TreatWarningsAsErrors": "true",
            "JsonSerializerIsReflectionEnabledByDefault": "false",
            "CordisTypertService": "optional", "CordisTypertCompiler": str(compiler),
        }
        if client_model is not None:
            values.update(OutputType="Exe", CordisTypertClientModel=str(client_model),
                          CordisTypertClientNamespace="OptionalCaller", CordisTypertClientName="OptionalClient")
        for key, value in values.items():
            ET.SubElement(properties, key).text = value
        items = ET.SubElement(element, "ItemGroup")
        for path in (core, *remote):
            reference = ET.SubElement(items, "Reference", Include=path.stem)
            ET.SubElement(reference, "HintPath").text = str(path)
        if client_model is None:
            ET.SubElement(items, "Analyzer", Include=str(generator))
        else:
            reference = ET.SubElement(items, "Reference", Include="OptionalAuthor")
            ET.SubElement(reference, "HintPath").text = str(source / "OptionalAuthor/bin/Release/net11.0/OptionalAuthor.dll")
        ET.SubElement(element, "Import", Project=str(root / "tools/Cordis.Typert.Build/build/Cordis.NET.Typert.Build.targets"))
        path = folder / (name + ".csproj")
        ET.ElementTree(element).write(path, encoding="utf-8")
        return folder, path

    try:
        author, author_project = project("OptionalAuthor")
        shutil.copyfile(root / "tests/fixtures/TypertOptional/OptionalAuthor.cs", author / "Author.cs")
        run("author-build", [dotnet, "build", author_project, "-c", "Release"])
        model = author / "obj/Release/net11.0/cordis-typert/OptionalAuthor.cordis.model.json"
        shutil.copyfile(model, output / "authored-model.json")
        compilation = json.loads(model.read_text(encoding="utf-8"))["compilation"]
        sdk = run("selected-sdk", [dotnet, "--version"]).decode("utf-8").strip()
        roslyn = dotnet.parent / "sdk" / sdk / "Roslyn/bincore"
        nonfinite_model = author / "nonfinite.cordis.model.json"
        output_kind = {"DynamicallyLinkedLibrary": "Library", "ConsoleApplication": "Exe", "WindowsApplication": "WinExe"}
        run("nonfinite-source-extract", [dotnet, compiler, "--roslyn-directory", roslyn, "extract-model",
            "--project-directory", author, "--sources", model.parent / "model-sources.rsp",
            "--references", model.parent / "model-references.rsp", "--reference-documents", model.parent / "model-reference-documents.rsp",
            "--assembly-name", "OptionalAuthor",
            "--language-version", "14.0", "--nullable", compilation["nullable"],
            "--defines", ";".join(compilation["defines"]), "--allow-unsafe", str(compilation["allowUnsafe"]).lower(),
            "--check-overflow", str(compilation["checkOverflow"]).lower(), "--output-kind", output_kind[compilation["outputKind"]],
            "--platform", compilation["platform"], "--optimize", str(compilation["optimization"] == "Release").lower(),
            "--service", "nonfinite", "--output", nonfinite_model])
        shutil.copyfile(nonfinite_model, output / "nonfinite-authored-model.json")
        refused = author / "NonfiniteClient.Generated.g.cs"
        refused.write_text("stale generated source", encoding="utf-8")
        diagnostic = run("nonfinite-client-refused", [dotnet, compiler, "--roslyn-directory", roslyn, "emit-dotnet",
            "--model", nonfinite_model, "--namespace", "OptionalCaller", "--service", "nonfinite",
            "--client", "NonfiniteClient", "--output", refused], True)
        assert b"TYPM116" in diagnostic, diagnostic
        assert not refused.exists(), "A refused nonfinite client projection retained stale output"
        consumer, consumer_project = project("OptionalConsumer", model)
        shutil.copyfile(root / "tests/fixtures/TypertOptional/OptionalConsumer.cs", consumer / "Program.cs")
        run("consumer-build", [dotnet, "build", consumer_project, "-c", "Release"])
        shutil.copyfile(consumer / "obj/Release/net11.0/cordis-typert/OptionalClient.Generated.g.cs",
                        output / "generated-client.g.cs")
        run("consumer-run", [dotnet, consumer / "bin/Release/net11.0/OptionalConsumer.dll"])
        verify_reference_edits(author_project, model, dotnet, run)
        status = "requested-checks-passed"
    finally:
        (output / "report.json").write_text(json.dumps({"status": status, "source": str(source), "steps": steps}, indent=2),
                                           encoding="utf-8")


if __name__ == "__main__":
    main()
