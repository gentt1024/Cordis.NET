"""Install the Remote author, dynamic host and static ASP.NET roles from one NuGet batch."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
from xml.etree import ElementTree as ET

from package_inspection import inspect_package_consumer, prepare_package_consumer, read_build_invocations


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--packages", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--rid", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--framework-source", default="https://api.nuget.org/v3/index.json")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if any(output.iterdir()):
        raise ValueError("Use an empty output directory for an independent install.")
    root = Path(__file__).resolve().parents[1]
    fixtures = root / "tests/fixtures/RemotePackageRoles"
    dotnet = Path(shutil.which(args.dotnet) or args.dotnet).resolve()
    env = prepare_package_consumer(output, root, args.packages, str(dotnet), args.framework_source)
    env["MSBUILDDISABLENODEREUSE"] = "1"
    report = {"version": args.version, "rid": args.rid, "commands": [], "roles": {}, "packages": {}}

    def run(name, command):
        log = output / (name + ".log")
        with log.open("w", encoding="utf-8") as stream:
            process = subprocess.run(list(map(str, command)), cwd=output, env=env,
                                     stdout=stream, stderr=subprocess.STDOUT)
        report["commands"].append({"name": name, "exitCode": process.returncode})
        print(name, "exit", process.returncode, flush=True)
        if process.returncode:
            raise RuntimeError(f"{name} failed; see {log}")
        return log

    def project(name, sdk, packages, files, **properties):
        folder = output / name
        folder.mkdir()
        project = ET.Element("Project", Sdk=sdk)
        props = ET.SubElement(project, "PropertyGroup")
        for key, value in dict(TargetFramework="net11.0", LangVersion="14", Nullable="enable",
                               ImplicitUsings="enable", **properties).items():
            ET.SubElement(props, key).text = value
        items = ET.SubElement(project, "ItemGroup")
        for package in packages:
            ref = ET.SubElement(items, "PackageReference", Include="Cordis.NET." + package,
                                Version=f"[{args.version}]")
            if package.endswith(".Build"):
                ref.set("PrivateAssets", "all")
        ET.ElementTree(project).write(folder / (name + ".csproj"), encoding="utf-8")
        for file in files:
            shutil.copyfile(fixtures / file, folder / file)
        return folder

    def build(folder, expected):
        name = folder.name
        log = run(name + "-build", [dotnet, "build", folder, "-c", "Release", "-m:1",
                  "-v:diag", "-p:UseSharedCompilation=false", "-bl:" + str(output / (name + ".binlog"))])
        assets = json.loads((folder / "obj/project.assets.json").read_bytes())
        libraries = sorted(assets["libraries"])
        expected_libraries = sorted(f"Cordis.NET.{package}/{args.version}" for package in expected)
        if libraries != expected_libraries:
            raise ValueError(f"{name}: expected {expected_libraries}, got {libraries}")
        bound = inspect_package_consumer(folder / (name + ".csproj"), output / "cache", args.packages, args.version)
        report["packages"].update(bound["restoredArchiveSha256"])
        invocations = read_build_invocations(log)
        return {"assets": libraries, **invocations,
                "executedCordisTargets": [target for target in invocations["executedTargets"] if "Cordis" in target],
                "typertAnalyzer": "Cordis.Typert.Generator.dll" in invocations["cscAnalyzers"]}

    def files(folder):
        return sorted(p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file())

    contracts = ["Core", "Scope", "Remote.Abstractions"]
    try:
        author = project("RemoteAuthor", "Microsoft.NET.Sdk", ["Clr.Abstractions", "Remote.Abstractions",
                         "Clr.Build", "Typert.Build"], ["Echo.cs", "Entry.cs"], EnableDynamicLoading="true",
                         CordisTypertService="*", GenerateDocumentationFile="true")
        (author / "cordis.plugin.json").write_text('{"assembly":"RemoteAuthor.dll","entryType":"RemoteRoles.Entry"}')
        role = report["roles"]["RemoteAuthor"] = build(author, contracts + ["Clr.Abstractions", "Clr.Build", "Typert.Build"])
        if not role["typertAnalyzer"] or not {"CordisCompleteLocalOutput", "CordisTypertExtractModel"} <= set(role["executedTargets"]):
            raise ValueError("Author did not execute explicit Complete and Typert tooling: " + str(role))
        if "EmbedCordisHostFrameworks" in role["executedTargets"]:
            raise ValueError("Host framework tooling executed in author.")
        pointer, = author.rglob("current")
        bundle = pointer.parent / pointer.read_text().strip() / "bundle"
        role["completeFiles"] = files(bundle)
        if "cordis/typert/RemoteAuthor.cordis.model.json" not in role["completeFiles"]:
            raise ValueError("Complete lacks the generated author model")
        engine = {"Cordis.Remote.dll", "Cordis.Remote.Loader.dll", "Cordis.Clr.dll", "Cordis.Loader.dll"}
        if engine.intersection(map(lambda f: Path(f).name, role["completeFiles"])):
            raise ValueError("Author Complete contains Host assemblies")

        dynamic = project("DynamicHost", "Microsoft.NET.Sdk", ["Clr", "Remote.Loader"],
                          ["DynamicHost.cs"], OutputType="Exe")
        host = report["roles"]["DynamicHost"] = build(dynamic, contracts + ["Loader", "Clr", "Clr.Abstractions", "Remote", "Remote.Loader"])
        host["outputFiles"] = files(dynamic / "bin/Release/net11.0")
        if host["typertAnalyzer"] or set(host["executedCordisTargets"]) != {"EmbedCordisHostFrameworks"}:
            raise ValueError("Dynamic Host should only run the CLR host framework target: " + str(host))
        log = run("dynamic-rpc", [dotnet, dynamic / "bin/Release/net11.0/DynamicHost.dll", bundle])
        lines = log.read_text(encoding="utf-8").splitlines()
        host["shared"] = sorted(line.removeprefix("SHARED ") for line in lines if line.startswith("SHARED "))
        host["private"] = sorted(line.removeprefix("PRIVATE ") for line in lines if line.startswith("PRIVATE "))
        if (host["shared"] != sorted(["Cordis.Scope", "Cordis.Core", "Cordis.Clr.Abstractions", "Cordis.Remote.Abstractions"])
                or host["private"] != ["RemoteAuthor"] or "PASS dynamic-remote" not in lines):
            raise ValueError("Unexpected dynamic contract identities: " + str(lines))

        static = project("StaticApi", "Microsoft.NET.Sdk.Web", ["AspNetCore", "Typert.Build"], ["Echo.cs", "StaticWeb.cs"],
                         CordisTypertService="*", GenerateDocumentationFile="true")
        static_role = report["roles"]["StaticApi"] = build(static, contracts + ["Remote", "AspNetCore", "Typert.Build"])
        if not static_role["typertAnalyzer"] or "CordisTypertExtractModel" not in static_role["executedTargets"]:
            raise ValueError("Static author model or dispatcher was not generated")
        static_role["frameworkDependentFiles"] = files(static / "bin/Release/net11.0")
        publish = output / "native"
        run("static-aot-publish", [dotnet, "publish", static, "-c", "Release", "-r", args.rid,
                                  "-m:1", "--self-contained", "true", "-p:PublishAot=true", "-o", publish])
        static_role["nativeFiles"] = files(publish)
        exe = publish / ("StaticApi.exe" if os.name == "nt" else "StaticApi")
        log = run("static-aot-http", [exe])
        if "PASS static-remote DynamicCodeSupported=false" not in log.read_text(encoding="utf-8"):
            raise ValueError("Missing native HTTP RPC reply")
        report["passed"] = True
    finally:
        (output / "results.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
