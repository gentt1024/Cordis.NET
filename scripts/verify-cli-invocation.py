"""Compile an independent CLR application and consume the actual public CLI run command."""
import asyncio
import json
import os
from pathlib import Path
import shutil
import signal
import subprocess
import tempfile
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[1]
dotnet = os.environ.get("DOTNET_HOST_PATH", "dotnet")
directory = Path(tempfile.mkdtemp(prefix="cordis-cli-invocation-"))
project = directory / "InvocationConsumer.csproj"
references = "".join(f'<Reference Include="Cordis.{name}"><HintPath>{escape(str(ROOT / "src" / ("Cordis." + name) / "bin/Release/net11.0" / ("Cordis." + name + ".dll")))}</HintPath></Reference>' for name in ("Core", "Loader", "Profiles", "Clr.Abstractions", "Clr", "Clr.Toolchain"))
references += f'<Reference Include="YamlDotNet"><HintPath>{escape(str(ROOT / "tools/Cordis.Cli/bin/Release/net11.0/YamlDotNet.dll"))}</HintPath></Reference>'
project.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup>{references}</ItemGroup></Project>')
(directory / "NuGet.Config").write_text('<configuration><packageSources><clear /></packageSources></configuration>')
(directory / "Directory.Build.props").write_text('<Project />')
(directory / "Directory.Build.targets").write_text('<Project />')
shutil.copyfile(ROOT / "tests/fixtures/InvocationConsumer/Module.cs", directory / "Module.cs")
(directory / "Program.cs").write_text('''using Cordis.Clr;
using Cordis.Application;
using Cordis.Clr.Toolchain;
await using var resolver = new ClrModuleResolver();
using var tools = new DotnetPluginToolchain(args[0], resolver, []);
await tools.PublishAsync(new PreparedPackage("Invocation", "1.0.0", args[1]));
''')
subprocess.run([dotnet, "build", str(project), "-c", "Release", "--configfile", str(directory / "NuGet.Config")], cwd=directory, check=True)
profile = directory / "profile"
bundle = profile / ".cordis/work/invocation"
shutil.copytree(directory / "bin/Release/net11.0", bundle)
(bundle / "cordis.plugin.json").write_text(json.dumps({"assembly": "InvocationConsumer.dll", "entryType": "Module"}))
(bundle / "package.json").write_text(json.dumps({"name": "Invocation", "version": "1.0.0"}))
(profile / "package.json").write_text(json.dumps({"name": "invocation-profile", "dependencies": {}}))
subprocess.run([dotnet, str(directory / "bin/Release/net11.0/InvocationConsumer.dll"), str(profile), str(bundle)], cwd=directory, check=True)
(profile / "package.json").write_text(json.dumps({"name": "invocation-profile", "dependencies": {"Invocation": "1.0.0"}}))
(profile / "cordis.yml").write_text('- id: app\n  name: nuget:invocation\n')
cli = ROOT / "tools/Cordis.Cli/bin/Release/net11.0/Cordis.Cli.dll"
for arguments, forwarded, code, marker in (
    (["--resume", "abc", "--source", "app-feed", "--help"], ["--resume", "abc", "--source", "app-feed", "--help"], 0, "APP_READY"),
    (["--", "--source", "app-feed"], ["--source", "app-feed"], 0, "APP_READY"),
    (["--help"], ["--help"], 0, "APP_HELP"),
    (["--invalid"], ["--invalid"], 7, "APP_ERROR"),
    (["--fail-cleanup"], ["--fail-cleanup"], 0, "APP_READY"),
    (["--hang-cleanup"], ["--hang-cleanup"], 0, "five-second grace"),
    (["--fail-ready"], ["--fail-ready"], 1, "Application readiness failed"),
):
    result = subprocess.run([dotnet, str(cli), "run", str(profile), *arguments], cwd=directory, capture_output=True, text=True, timeout=30)
    print(result.stdout, end="")
    print(result.stderr, end="")
    assert "ObjectDisposedException" not in result.stderr, result.stderr
    assert result.returncode == code, (arguments, code, result.returncode)
    lines = result.stdout.splitlines()
    actual = json.loads(next(line.removeprefix("APP_ARGS:") for line in lines if line.startswith("APP_ARGS:")))
    assert actual == forwarded, actual
    assert marker in result.stdout + result.stderr
    if "--fail-cleanup" in arguments:
        assert "Application cleanup failed" in result.stderr
    if marker == "five-second grace":
        assert "APP_CLEANUP_PENDING" in lines and "APP_DISPOSED" not in lines
        continue
    assert lines.count("APP_DISPOSED") == 1, "CLI must await application cleanup before returning"
    if marker in ("APP_HELP", "APP_ERROR"):
        assert "APP_READY" not in lines, "Early application exits must not commit readiness"
    else:
        assert lines.index("APP_READY") < lines.index("APP_LATE_READY") < lines.index("APP_DISPOSED")
print("PASS independent CLI application: verbatim arguments, help/error, readiness and orderly exit without a feed or web listener")

async def interrupt_cli(args, started, first, expected):
    proc = await asyncio.create_subprocess_exec(dotnet, str(cli), "run", str(profile), *args,
        cwd=directory, stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.STDOUT)
    lines = []
    try:
        async with asyncio.timeout(30):
            async for raw in proc.stdout:
                line = raw.decode(errors="replace").strip()
                lines.append(line)
                if started == "APP_STARTUP_PENDING" and line in (started, "APP_OBSERVER_ACTIVE"):
                    if started in lines and "APP_OBSERVER_ACTIVE" in lines:
                        proc.send_signal(first)
                elif line == "APP_OBSERVER_DISPOSED":
                    proc.stdin.write(b"complete activation\n")
                    await proc.stdin.drain()
                elif line == started:
                    proc.send_signal(first)
                elif line == "APP_CLEANUP_PENDING" and "--hang-cleanup" in args:
                    proc.send_signal(signal.SIGINT)
            code = await proc.wait()
    finally:
        if proc.returncode is None:
            proc.kill()
            await proc.wait()
    assert not any("ObjectDisposedException" in line for line in lines), lines
    assert code == expected and started in lines, (code, lines)
    if started == "APP_STARTUP_PENDING":
        assert "APP_READY" not in lines and "APP_OBSERVER_DISPOSED" in lines, lines
    if "--hang-cleanup" in args:
        assert "APP_CLEANUP_PENDING" in lines and "APP_DISPOSED" not in lines, lines
        assert not any("five-second grace" in line for line in lines), lines
    else:
        assert lines.count("APP_DISPOSED") == 1, lines


if os.name == "posix":
    asyncio.run(interrupt_cli(["--wait-for-signal"], "APP_READY", signal.SIGINT, 130))
    asyncio.run(interrupt_cli(["--wait-for-signal", "--hang-cleanup"], "APP_READY", signal.SIGTERM, 130))
    (profile / "cordis.yml").write_text(
        "- id: observer\n  name: nuget:invocation\n  config: signal observer\n"
        "- id: app\n  name: nuget:invocation\n")
    asyncio.run(interrupt_cli(["--signal-during-startup"], "APP_STARTUP_PENDING", signal.SIGTERM, 0))
    print("PASS CLI signals: SIGINT drains once, SIGTERM drains an active sibling during startup, second interrupt exits during cleanup")
