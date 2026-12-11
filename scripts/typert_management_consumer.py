"""Real generated management/notification clients over an isolated package-only Host."""
import json
import os
from pathlib import Path
import queue
import shutil
import subprocess
import threading
import zipfile
from xml.etree import ElementTree as ET


def verify_management_consumer(root, source, feed, output, version, dotnet, composition, run, project, aot=False):
    package = feed / f"Cordis.NET.Management.{version}.nupkg"
    profile_model_name = "Cordis.Profiles.cordis.model.json"
    with zipfile.ZipFile(feed / f"Cordis.NET.Profiles.{version}.nupkg") as archive:
        profile_model = archive.read("cordis/typert/" + profile_model_name)
    model_name = "Cordis.Management.cordis.model.json"
    with zipfile.ZipFile(package) as archive:
        model_bytes = archive.read("cordis/typert/" + model_name)
        model = json.loads(model_bytes)
        declarations = {declaration["id"]: declaration for declaration in model["declarations"]}
        service_keys = [json.loads(attribute["arguments"][0]["json"])
            for root_id in model["roots"]
            for declaration in [declarations[root_id]]
            if declaration["accessibility"] == "Public"
            for attribute in declaration["attributes"]
            if attribute["name"] == "Cordis.Remote.RemoteServiceAttribute"]
        if any(service_keys.count(key) != 1 for key in ("pluginManager",)):
            raise RuntimeError("The package must contain the actual standard PluginManager model.")
    contracts = []
    contract_feed = source / "author-feed"
    event_author, event_project = project("EventAuthor",
        '<AssemblyName>IndependentEvents.Author</AssemblyName><PackageId>IndependentEvents.Author</PackageId>'
        '<Version>1.0.0-alpha</Version>', composition,
        '<ItemGroup><CordisTypertModelRoot Include="Cordis.Platform.Tests.EventAlpha.Changed"/>'
        '<CordisTypertModelRoot Include="Cordis.Platform.Tests.EventAlpha.Nested"/>'
        '<CordisTypertModelRoot Include="Cordis.Platform.Tests.DecisionRequest"/>'
        '<CordisTypertModelRoot Include="Cordis.Platform.Tests.DecisionValue"/>'
        '<CordisTypertModelRoot Include="Cordis.Platform.Tests.EventBeta.Changed"/></ItemGroup>')
    shutil.copyfile(root / "tests/fixtures/EventDeclarations/Author.cs", event_author / "Author.cs")
    run("event-author-pack", [dotnet, "pack", event_project, "-c", "Release", "-o", contract_feed])
    run("event-author-incremental", [dotnet, "build", event_project, "-c", "Release"])
    event_model = (event_author / "obj/Release/net11.0/cordis-typert/IndependentEvents.Author.cordis.model.json").read_bytes()
    for service, name, group, source_model in (
        ("pluginManager", "PluginManagerClient", "Manager", model_bytes),
        ("settingsController", "SettingsClient", "Settings", model_bytes),
        ("plugin-manager/changed", "ChangedEvent", "Notifications", model_bytes),
        ("alpha/changed", "CollectionEvent", "Collections", event_model),
        ("alpha/nested", "NestedEvent", "Nested", event_model),
    ):
        namespace = "IndependentManagement." + group
        package_id = namespace + ".Contracts"
        reference = (f'<CordisTypertClientReferenceModel Include="{profile_model_name}"/>'
                     f'<None Include="{profile_model_name}" Pack="true" PackagePath="cordis/typert/"/>'
                     if source_model is model_bytes else "")
        folder, path = project(group + "Contracts",
            f'<PackageId>{package_id}</PackageId><Version>1.0.0-alpha</Version><GenerateDocumentationFile>true</GenerateDocumentationFile>'
            f'<CordisTypertService>{service}</CordisTypertService>'
            f'<CordisTypertClientModel>{model_name}</CordisTypertClientModel>'
            f'<CordisTypertClientNamespace>{namespace}</CordisTypertClientNamespace>'
            f'<CordisTypertClientName>{name}</CordisTypertClientName>', composition,
            f'<ItemGroup>{reference}<None Include="{model_name}" Pack="true" PackagePath="cordis/typert/"/></ItemGroup>')
        (folder / model_name).write_bytes(source_model)
        if reference:
            (folder / profile_model_name).write_bytes(profile_model)
        run("standard-" + service.replace("/", "-") + "-client-pack", [dotnet, "pack", path, "-c", "Release", "-o", contract_feed])
        contracts.append(f'<PackageReference Include="{package_id}" Version="1.0.0-alpha"/>')
    host, host_project = project("ManagementHost", '<OutputType>Exe</OutputType>', composition +
        f'<PackageReference Include="Cordis.NET.AspNetCore.Management" Version="{version}"/>'
        f'<PackageReference Include="Cordis.NET.Profiles" Version="{version}"/>'
        '<FrameworkReference Include="Microsoft.AspNetCore.App"/>'
        '<PackageReference Include="IndependentEvents.Author" Version="1.0.0-alpha"/>',
        '<ItemGroup><CordisTypertModelRoot Include="DecisionRequested"/></ItemGroup>')
    shutil.copyfile(root / "tests/fixtures/ManagementDotnet/Host.cs", host / "Program.cs")
    run("standard-management-host-build", [dotnet, "build", host_project, "-c", "Release"])
    saved_web = source / "SavedWebEvents"
    saved_web.mkdir()
    host_model = (host / "obj/Release/net11.0/cordis-typert/ManagementHost.cordis.model.json").read_bytes()
    for service, name, source_model, references in (
        ("alpha/changed", "collections", event_model, False),
        ("fixture/decision", "decision", host_model, True),
    ):
        package_id = "IndependentEvents.Web." + name
        extra = ('<ItemGroup><CordisTypertWebReferenceModel Include="events.model.json"/></ItemGroup>'
            if references else "")
        folder, path = project("WebEvents" + name,
            f'<PackageId>{package_id}</PackageId><Version>1.0.0-alpha</Version>'
            f'<CordisTypertService>{service}</CordisTypertService>'
            '<CordisTypertWebModel>source.model.json</CordisTypertWebModel>', composition, extra)
        (folder / "source.model.json").write_bytes(source_model)
        if references:
            (folder / "events.model.json").write_bytes(event_model)
        run("saved-web-events-" + name + "-pack", [dotnet, "pack", path, "-c", "Release", "-o", contract_feed])
        generated = folder / "obj/Release/net11.0/cordis-typert/web"
        before = {asset.name: (asset.read_bytes(), asset.stat().st_mtime_ns) for asset in generated.iterdir()}
        run("saved-web-events-" + name + "-incremental", [dotnet, "build", path, "-c", "Release"])
        assert before == {asset.name: (asset.read_bytes(), asset.stat().st_mtime_ns) for asset in generated.iterdir()}, \
            "Unchanged saved event generation rewrote its artifacts"
        with zipfile.ZipFile(contract_feed / (package_id + ".1.0.0-alpha.nupkg")) as archive:
            for asset in ("remote.schema.json", "remote.mjs", "remote.d.mts", "cordis-remote.mjs", "cordis-remote.d.mts"):
                target = saved_web / (name + asset.removeprefix("remote") if asset.startswith("remote") else asset)
                payload = archive.read("cordis/typert/web/" + asset)
                assert not target.exists() or target.read_bytes() == payload, "Event packages disagree on shared runtime"
                target.write_bytes(payload)
        assets = json.loads((folder / "obj/project.assets.json").read_text(encoding="utf-8"))
        assert {Path(path).resolve() for path in assets["packageFolders"]} == {(source / "cache").resolve()}, \
            "Saved Web event consumer used a shared/fallback package cache"
        assert f"Cordis.NET.Remote/{version}" in assets["libraries"] and all(
            name.split("/", 1)[1] == version for name in assets["libraries"] if name.startswith("Cordis.NET.")), \
            "Saved Web event consumer did not resolve the selected candidate version"
        assert not any(key.startswith(("IndependentEvents.Author/", "ManagementHost/"))
            for key in assets["libraries"]), "Saved Web event generation acquired author assemblies"
        if references:
            (folder / "events.model.json").unlink()
            rejected = run("saved-web-events-missing-reference", [dotnet, "build", path, "-c", "Release"], expected_failure=True)
            assert any(line.strip().startswith(b"CORDISTYPERT: Could not find file '") and
                line.rstrip().endswith(b"events.model.json'.") for line in rejected.splitlines()), rejected[-5000:]
            assert not any(generated.glob("*")), "Failed event generation retained stale assets"
            (folder / "events.model.json").write_bytes(event_model)
            run("saved-web-events-reference-restored", [dotnet, "build", path, "-c", "Release"])
            run("saved-web-events-clean", [dotnet, "clean", path, "-c", "Release"])
            assert not any(generated.glob("*")), "Clean retained generated event assets"
            run("saved-web-events-cold-build", [dotnet, "build", path, "-c", "Release"])
    # The caller also subscribes with the real Management package's typed install event declarations.
    references = composition + f'<PackageReference Include="Cordis.NET.Management" Version="{version}"/>' + ''.join(contracts)
    caller, caller_project = project("ManagementCaller", '<OutputType>Exe</OutputType>', references)
    shutil.copyfile(root / "tests/fixtures/ManagementDotnet/Client.cs", caller / "Program.cs")
    run("standard-management-caller-build", [dotnet, "build", caller_project, "-c", "Release"])
    assert all("ProjectReference" not in path.read_text(encoding="utf-8") for path in source.glob("*/*.csproj"))
    native = source / "management-native"
    if aot:
        run("standard-management-caller-aot-publish", [dotnet, "publish", caller_project, "-c", "Release", "-p:PublishAot=true", "-o", native])
    node = shutil.which("node")
    if node is None:
        raise RuntimeError("The independent TypeScript management caller requires the repository's Node tool runtime.")
    node_commands = []
    node_env = dict(os.environ, NUGET_PACKAGES=str(source / "cache"), DOTNET_ROOT=str(Path(dotnet).parent))

    def node_run(name, command):
        result = subprocess.run([str(item) for item in command], cwd=source, env=node_env, capture_output=True, timeout=150)
        (output / (name + ".log")).write_bytes(result.stdout + result.stderr)
        node_commands.append({"name": name, "exitCode": result.returncode})
        print(name, "exit", result.returncode, flush=True)
        if result.returncode:
            print((result.stdout + result.stderr).decode("utf-8", "replace")[-10000:])
            raise RuntimeError(name + " failed")

    status = "failed"
    failures = []
    try:
        for mode in (["jit", "aot", "typescript"] if aot else ["jit", "typescript"]):
            ready = queue.Queue()
            lines = []
            with (output / ("standard-management-host-" + mode + ".log")).open("w", encoding="utf-8") as log:
                process = subprocess.Popen([str(dotnet), str(host / "bin/Release/net11.0/ManagementHost.dll"),
                    str(source / ("management-profile-" + mode))], cwd=source, env=node_env,
                    stdout=subprocess.PIPE, stderr=log, text=True, encoding="utf-8")

                def wait_ready():
                    announced = False
                    for line in process.stdout:
                        lines.append(line)
                        if not announced and line.startswith("READY "):
                            ready.put(line.strip()[6:])
                            announced = True
                    if not announced:
                        ready.put(None)

                reader = threading.Thread(target=wait_ready, daemon=True)
                reader.start()
                try:
                    address = ready.get(timeout=60)
                    assert address and address.startswith("http://127.0.0.1:"), address
                    if mode == "typescript":
                        node_run("standard-management-typescript", [node, root / "scripts/typert-management-client-consumer.mjs", address,
                            source / "ManagementTypescript", saved_web])
                    else:
                        command = [dotnet, caller / "bin/Release/net11.0/ManagementCaller.dll", address] if mode == "jit" else [
                            native / ("ManagementCaller.exe" if os.name == "nt" else "ManagementCaller"), address]
                        run("standard-management-" + mode, command)
                except Exception as error:
                    failures.append({"mode": mode, "error": str(error)})
                finally:
                    process.kill()
                    process.wait(timeout=30)
                    reader.join(timeout=30)
                    assert not reader.is_alive(), "Management Host reader did not retire."
                    log.write("".join(lines))
        if failures:
            raise RuntimeError("Standard management consumer failures: " + ', '.join(item["mode"] for item in failures))
        status = "requested-checks-passed"
    finally:
        (output / "standard-management-results.json").write_text(json.dumps({"status": status,
            "packageReferencesOnly": True,
            "callerPackageReferences": sorted(item.attrib["Include"] for item in
                ET.parse(caller_project).findall(".//PackageReference")),
            "nodeCommands": node_commands,
            "platformAdapter": "explicit fixture toolchain with actual prepared files; SDK execution is covered separately",
            "aotRequested": aot, "failures": failures}, indent=2) + "\n", encoding="utf-8")
    return node_commands
