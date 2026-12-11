"""Consume one NuGet batch as a DTO author, CLR author and fixed headless Host."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from package_inspection import inspect_package_consumer, prepare_package_consumer


def runtime_only(dotnet, destination):
    """Copy the installed host and Core runtime into an isolated deployment without SDKs."""
    runtimes = subprocess.check_output([dotnet, "--list-runtimes"], text=True)
    versions = re.findall(r"^Microsoft\.NETCore\.App (11\.\d+\.\d+) \[(.+?)\]$", runtimes, flags=re.M)
    version, shared = max(versions, key=lambda pair: tuple(map(int, pair[0].split("."))))
    install = Path(shared).parents[1]
    destination.mkdir()
    shutil.copy2(dotnet, destination / dotnet.name)
    shutil.copytree(Path(shared) / version, destination / "shared/Microsoft.NETCore.App" / version)
    # hostfxr may have a different patch version from the selected runtime.
    shutil.copytree(install / "host/fxr", destination / "host/fxr")
    return destination / dotnet.name


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--packages", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--runtime-dotnet", type=Path, help="Use an existing SDK-less Core Runtime installation.")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if any(output.iterdir()):
        raise ValueError("Use an empty output directory for the consumer evidence.")
    repo = Path(__file__).resolve().parents[1]
    batch = args.packages.resolve()
    sdk = Path(shutil.which(args.dotnet) or args.dotnet).resolve()
    roles = {}

    with tempfile.TemporaryDirectory(prefix="cordis-package-roles-") as temporary:
        work = Path(temporary)
        env = prepare_package_consumer(work, repo, batch, str(sdk))
        env["MSBUILDDISABLENODEREUSE"] = "1"
        source = work / "roles"
        shutil.copytree(repo / "tests/fixtures/ClrPackageRoles", source,
                        ignore=shutil.ignore_patterns("bin", "obj", "publish"))
        runtime = args.runtime_dotnet.resolve() if args.runtime_dotnet else runtime_only(sdk, work / "runtime")
        runtime_env = dict(env, DOTNET_ROOT=str(runtime.parent), PATH=str(runtime.parent), DOTNET_MULTILEVEL_LOOKUP="0")

        def run(label, command, environment):
            log = output / (label + ".log")
            with log.open("wb") as stream:
                result = subprocess.run([str(part) for part in command], cwd=work, env=environment,
                                        stdout=stream, stderr=subprocess.STDOUT)
            print(label, "exit", result.returncode, flush=True)
            if result.returncode:
                raise RuntimeError(f"{label} exited {result.returncode}; see {log}")
            return log

        def publish(name, dependencies, targets):
            folder = source / name
            project = folder / (name + ".csproj")
            dest = folder / "publish"
            log = run(name, [sdk, "publish", project, "-c", "Release", "-o", dest, "-m:1",
                             "-p:CordisPackageVersion=" + args.version, "-p:UseSharedCompilation=false",
                             "-bl:" + str(output / (name + ".binlog")), "-v:diag"], env)
            receipt = inspect_package_consumer(project, work / "cache", batch, args.version)
            assets_path = folder / "obj/project.assets.json"
            shutil.copyfile(assets_path, output / (name + ".assets.json"))
            libs = sorted(json.loads(assets_path.read_bytes())["libraries"])
            resolved_ids = {library.rsplit("/", 1)[0].removeprefix("Cordis.NET.") for library in libs}
            if resolved_ids != set(dependencies):
                raise ValueError(f"{name} restored {libs}, expected {sorted(dependencies)}")
            executed, analyzers = set(), set()
            with log.open(encoding="utf-8", errors="replace") as lines:
                for line in lines:
                    match = re.search(r'Target "(?:\d+:)?(\w+)(?::[^"]*)?" in file', line)
                    if match and "Cordis" in match[1]:
                        executed.add(match[1])
                    if "/analyzer:" in line:
                        for quoted, simple in re.findall(r'/analyzer:(?:"([^"]+)"|([^\s"]+))', line):
                            analyzers.add(Path(quoted or simple).name)
            if not set(targets).issubset(executed):
                raise ValueError(f"{name} missed {set(targets) - executed}")
            assert ("CordisCompleteLocalOutput" in executed) == ("Clr.Build" in dependencies), name
            assert ("EmbedCordisHostFrameworks" in executed) == (name == "Host"), name
            assert ("Cordis.Typert.Generator.dll" in analyzers) == ("Typert.Build" in dependencies), name
            if "Typert.Build" not in dependencies:
                assert not any("Typert" in target for target in executed), (name, executed)
            assemblies = sorted(p.name for p in dest.glob("*.dll"))
            assert not any(p.startswith(("Cordis.Clr.Build", "Cordis.Typert.", "NuGet.", "Microsoft.CodeAnalysis"))
                           for p in assemblies), (name, assemblies)
            roles[name] = {"packages": libs, "archiveSha256": receipt["restoredArchiveSha256"],
                           "publishedAssemblies": assemblies, "executedTargets": sorted(executed),
                           "analyzers": sorted(analyzers)}
            return folder

        def complete(folder):
            pointer, = (folder / "obj").rglob("current")
            return pointer.parent / pointer.read_text(encoding="utf-8").strip() / "bundle"

        extract = publish("Extract", ["Typert.Build"], ["CordisTypertExtractModel"])
        model, = (extract / "obj").rglob("Extract.cordis.model.json")
        shutil.copyfile(model, source / "Data/model.json")
        data = publish("Data", ["Typert.Build"], ["CordisTypertEmitDotnetData"])
        assert list((data / "obj").rglob("*.Data.g.cs"))
        for name in ("Extract", "Data"):
            assert roles[name]["publishedAssemblies"] == [name + ".dll"], name

        plain = ["Core", "Clr.Abstractions", "Clr.Build"]
        publish("Plain", plain, ["CordisCompleteLocalOutput"])
        publish("Configurable", [*plain, "Configuration"], ["CordisCompleteLocalOutput"])
        combined = publish("Combined", [*plain, "Typert.Build"],
                           ["CordisTypertExtractModel", "CordisTypertRegisterLocalFiles", "CordisCompleteLocalOutput"])
        model, = (combined / "obj/Release").rglob("Combined.cordis.model.json")
        assert model.read_bytes() == (complete(combined) / "cordis/typert" / model.name).read_bytes()

        host = publish("Host", ["Core", "Loader", "Clr.Abstractions", "Clr", "Profiles", "YamlDotNet"],
                       ["EmbedCordisHostFrameworks"])
        assert roles["Host"]["publishedAssemblies"] == sorted(["Host.dll", "Cordis.Core.dll", "Cordis.Loader.dll",
               "Cordis.Clr.Abstractions.dll", "Cordis.Clr.dll", "Cordis.Profiles.dll", "YamlDotNet.dll"])
        assert not run("list-sdks", [runtime, "--list-sdks"], runtime_env).read_text().strip()
        installed = run("list-runtimes", [runtime, "--list-runtimes"], runtime_env).read_text().splitlines()
        assert any(line.startswith("Microsoft.NETCore.App 11.") for line in installed)
        assert not any(line.startswith("Microsoft.AspNetCore.App") for line in installed)
        for role, plugin, extra in (("Plain", "Plain", []), ("Configurable", "Configurable", []),
                                    ("Host", "Plain", [host / "app.yml"])):
            log = run(role + "-playback", [runtime, host / "publish/Host.dll", complete(source / plugin),
                                           plugin, *extra], runtime_env)
            observed = json.loads(log.read_bytes().splitlines()[-1])
            roles[role]["loadedAssemblies"] = observed
            assert observed["plugin"] == sorted([plugin, *(["Cordis.Configuration"] if role == "Configurable" else [])])
            assert "Cordis.Configuration" not in observed["host"]
            if role == "Host":
                assert {"Cordis.Core", "Cordis.Loader", "Cordis.Profiles", "Cordis.Clr", "Cordis.Clr.Abstractions",
                        "YamlDotNet"}.issubset(observed["host"])
                assert not any(a.startswith(("Cordis.Remote", "Cordis.ClientModules", "Cordis.Clr.Toolchain",
                               "Microsoft.AspNetCore", "Microsoft.CodeAnalysis", "NuGet.")) for a in observed["host"])
        (output / "results.json").write_text(json.dumps({"version": args.version, "roles": roles}, indent=2) + "\n",
                                             encoding="utf-8")


if __name__ == "__main__":
    main()
