"""Restore and exercise four independent package consumers from one candidate feed."""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
from xml.etree import ElementTree as ET

from package_inspection import inspect_package_consumer, prepare_package_consumer, read_build_invocations


# The entire runtime graph is intentional. YAML, SDK tools and Remote are not needed here.
PACKAGE_GRAPHS = {
    "Core": {"Cordis.NET.Core"},
    "Services": {"Cordis.NET.Core", "Cordis.NET.Services"},
    "Loader": {"Cordis.NET.Core", "Cordis.NET.Loader"},
    "JavaScript": {"Cordis.NET.Core", "Cordis.NET.Loader", "Cordis.NET.JavaScript", "Jint", "Acornima"},
}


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
    dotnet = Path(shutil.which(args.dotnet) or args.dotnet).resolve()
    batch = args.packages.resolve()
    env = prepare_package_consumer(output, root, batch, str(dotnet), args.framework_source)
    env["MSBUILDDISABLENODEREUSE"] = "1"
    report = {"version": args.version, "rid": args.rid, "commands": [], "roles": {}}

    def run(folder, name, command):
        log = folder / (name + ".log")
        with log.open("wb") as stream:
            result = subprocess.run(command, cwd=folder, env=env, stdout=stream, stderr=subprocess.STDOUT)
        report["commands"].append({"role": folder.name, "name": name, "exitCode": result.returncode})
        if result.returncode:
            raise RuntimeError(f"{folder.name} {name} failed. See {log}")
        return log

    try:
        for role, graph in PACKAGE_GRAPHS.items():
            folder = output / role
            folder.mkdir()
            project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
            props = ET.SubElement(project, "PropertyGroup")
            for key, value in dict(TargetFramework="net11.0", OutputType="Exe", ImplicitUsings="enable",
                                   Nullable="enable", TreatWarningsAsErrors="true").items():
                ET.SubElement(props, key).text = value
            ET.SubElement(ET.SubElement(project, "ItemGroup"), "PackageReference", Include="Cordis.NET." + role,
                          Version=f"[{args.version}]")
            csproj = folder / "Consumer.csproj"
            ET.ElementTree(project).write(csproj, encoding="utf-8")
            shutil.copyfile(root / "tests/fixtures/StaticPackageRoles" / (role + ".cs"), folder / "Program.cs")

            run(folder, "restore", [dotnet, "restore", csproj, "--configfile", output / "NuGet.Config"])
            info = inspect_package_consumer(csproj, output / "cache", batch, args.version)
            assets = json.loads((folder / "obj/project.assets.json").read_bytes())
            libraries = sorted(assets["libraries"])
            if {key.split("/", 1)[0] for key in libraries} != graph:
                raise ValueError(f"{role} expected {sorted(graph)}, resolved {libraries}")
            row = report["roles"][role] = {"assets": libraries, "restoredArchiveSha256": info["restoredArchiveSha256"]}

            log = run(folder, "build", [dotnet, "build", csproj, "-c", "Release", "--no-restore", "-m:1",
                                        "-v:diag", "-p:UseSharedCompilation=false", "-bl:build.binlog"])
            row.update(read_build_invocations(log))
            if any("Cordis" in value for value in row["executedTargets"] + row["cscAnalyzers"]):
                raise ValueError(f"{role} unexpectedly executed Cordis build tooling.")
            run(folder, "publish", [dotnet, "publish", csproj, "-c", "Release", "--no-restore", "-o", "out"])
            dlls = sorted(path.name for path in (folder / "out").rglob("*.dll"))
            expected_dlls = {key.replace("Cordis.NET.", "Cordis.") + ".dll" for key in graph}
            if set(dlls) != expected_dlls | {"Consumer.dll"}:
                raise ValueError(f"{role} unexpected deployed DLLs: {dlls}")
            row["publishedDlls"] = dlls
            row["jit"] = run(folder, "jit", [dotnet, folder / "out/Consumer.dll"]).read_text().strip()
            if row["jit"] != "PASS dynamic=True":
                raise ValueError(f"{role} JIT: {row['jit']}")
            if role != "JavaScript":
                run(folder, "aot-publish", [dotnet, "publish", csproj, "-c", "Release", "-r", args.rid,
                                            "-p:PublishAot=true", "-p:IlcTreatWarningsAsErrors=true", "-o", "native"])
                executable = folder / "native" / ("Consumer.exe" if os.name == "nt" else "Consumer")
                row["aot"] = run(folder, "aot", [executable]).read_text().strip()
                if row["aot"] != "PASS dynamic=False":
                    raise ValueError(f"{role} Native AOT: {row['aot']}")
            print(f"{role} passed", flush=True)
        report["passed"] = True
    finally:
        (output / "results.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
