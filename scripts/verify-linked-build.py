"""Build a linked author project against installed packages and observe one persistent Host."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

from package_inspection import inspect_package_consumer, prepare_package_consumer


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--version', help='Exact package version when consuming a separately identified local probe')
    parser.add_argument('--packages', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    fixture = root / 'tests/fixtures/LinkedBuild'
    output = options.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    batch = options.packages.resolve()
    dotnet = str(Path(shutil.which(options.dotnet) or options.dotnet).resolve())
    version = options.version or ET.parse(root / 'Directory.Build.props').findtext('.//Version')
    receipt = {'status': 'failed', 'version': version, 'msbuildNodeReuse': False,
               'steps': [], 'packageConsumers': {}}

    try:
        with tempfile.TemporaryDirectory(prefix='cordis-linked-build-') as temp:
            work = Path(temp).resolve()
            env = prepare_package_consumer(work, root, batch, dotnet)
            env['CordisTestVersion'] = version
            # An idle MSBuild worker can keep the package's task DLL open in this disposable cache.
            env['MSBUILDDISABLENODEREUSE'] = '1'

            def run(label, arguments, cwd):
                with (output / (label + '.log')).open('wb') as log:
                    result = subprocess.run([dotnet, *arguments], cwd=cwd, env=env,
                                            stdout=log, stderr=subprocess.STDOUT)
                receipt['steps'].append({'name': label, 'exitCode': result.returncode})
                if result.returncode:
                    raise RuntimeError(f'{label} failed; see {output / (label + ".log")}')

            host = work / 'Host'
            shutil.copytree(fixture / 'Host', host)
            run('build-host', ['build', str(host / 'Host.csproj')], host)
            receipt['packageConsumers']['host'] = inspect_package_consumer(
                host / 'Host.csproj', work / 'cache', batch, version)
            for mode in ('explicit', 'automatic'):
                project = work / mode / 'Author'
                shutil.copytree(fixture / 'Author', project)
                project_file = project / 'WorkflowPlugin.csproj'
                evidence = output / mode
                evidence.mkdir(exist_ok=False)
                run('restore-' + mode, ['restore', str(project_file)], project)
                receipt['packageConsumers'][mode] = inspect_package_consumer(project_file, work / 'cache', batch, version)
                if mode == 'automatic':
                    other = project.parent / 'Other'
                    shutil.copytree(fixture / 'Author', other)
                    other_project = other / 'OtherPlugin.csproj'
                    (other / project_file.name).rename(other_project)
                    manifest = other / 'cordis.plugin.json'
                    metadata = json.loads(manifest.read_text(encoding='utf-8'))
                    metadata['assembly'] = 'OtherPlugin.dll'
                    manifest.write_text(json.dumps(metadata), encoding='utf-8')
                    entry = other / 'Entry.cs'
                    entry.write_text(entry.read_text(encoding='utf-8').replace('"probe"', '"other-probe"'), encoding='utf-8')
                    run('restore-other', ['restore', str(other_project)], other)
                    receipt['packageConsumers']['other'] = inspect_package_consumer(other_project, work / 'cache', batch, version)
                run(mode, [str(host / 'bin/Debug/net11.0/Host.dll'), mode, str(batch), dotnet, str(evidence)], project.parent)
        receipt['status'] = 'requested-checks-passed'
    finally:
        (output / 'results.json').write_text(json.dumps(receipt, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
