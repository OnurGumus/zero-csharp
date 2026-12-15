"""Pack the previews, then run actual NuGet consumers on .NET 8, 10 and 11."""
from pathlib import Path
import argparse
import json
import shutil
import os
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--output', type=Path, help='keep the tested packages in this directory')
output = parser.parse_args().output
ROOT = Path(__file__).resolve().parents[1]
os.chdir(ROOT)
version = ET.parse('dotnet/ZeroScript/Package.props').findtext('PropertyGroup/Version')
frameworks = ['net8.0', 'net10.0', 'net11.0']


def dotnet(*args):
    subprocess.run(['dotnet', *args], check=True)


def check(*args, stdin='', out='', err='', code=0):
    result = subprocess.run(args, input=stdin, encoding='utf-8', capture_output=True, timeout=30)
    got = result.returncode, result.stdout, result.stderr
    if got != (code, out, err):
        raise RuntimeError(f'{args}: got {got!r}, expected {(code, out, err)!r}')


with tempfile.TemporaryDirectory() as directory:
    work = Path(directory)
    feed = work / 'feed'
    for project in ['ZeroScript', 'ZeroScript.Cli']:
        dotnet('pack', f'dotnet/{project}', '-c', 'Release', '-o', feed)
        with zipfile.ZipFile(feed / f'{project}.{version}.nupkg') as package:
            spec = ET.fromstring(package.read(f'{project}.nuspec'))
            if spec.findall('.//{*}dependency'):
                raise RuntimeError(f'{project} has package dependencies')
            for target in frameworks:
                if project == 'ZeroScript':
                    package.getinfo(f'lib/{target}/ZeroScript.dll')
                else:
                    for dll in ['ZeroScript', 'ZeroScript.Cli']:
                        package.getinfo(f'tools/{target}/any/{dll}.dll')

    # A fresh package cache prevents testing a previous build of this version.
    # The SDK may also need the framework targeting packs restored above.
    cache = Path(os.environ.get('NUGET_PACKAGES', Path.home() / '.nuget/packages'))
    sources = ['--source', feed]
    if cache.is_dir():
        sources.extend(['--source', cache])
    dotnet('build', 'dotnet/Script.Consumer', '-c', 'Release',
           *sources, '--packages', work / 'packages')
    # Prove NuGet selected this build even if a cache contains the same version.
    local = feed / f'ZeroScript.{version}.nupkg'
    restored = work / 'packages' / 'zeroscript' / version / local.name.lower()
    if restored.read_bytes() != local.read_bytes():
        raise RuntimeError('The consumer restored a different build of ZeroScript')
    dotnet('build', 'dotnet/Script.Tests', '-c', 'Release', '-p:TestAllRuntimes=true')
    for tfm in frameworks:
        print(f'Testing {tfm}', flush=True)
        dotnet(f'dotnet/Script.Tests/bin/Release/{tfm}/Script.Tests.dll')
        check('dotnet', f'dotnet/Script.Consumer/bin/Release/{tfm}/Script.Consumer.dll',
              out='2000\n')
        dotnet('tool', 'install', 'ZeroScript.Cli', '--version', version, '--source', feed,
               '--tool-path', work / tfm, '--framework', tfm)
        cli = work / tfm / 'zeroscript'
        check(cli, 'eval', 'return input * 2;', '--input', '-21', out='-42\n')
        check(cli, 'run', '-', '--text', 'gold', stdin='return text + "!";', out='gold!\n')
        check(cli, 'eval', 'while (true) {} return 0;', '--fuel', '10',
              code=1, err='FuelExhausted\n')
        check(cli, 'eval', 'return 1;', '--fuel', '0', code=1, err='FuelExhausted\n')
        check(cli, 'run', '-', stdin=' ' * 4097, code=1,
              err='CompileLimitExceeded (maximum 4096 UTF-16 units)\n')
        source = work / 'price.zs'
        source.write_text('let x = 21;\nreturn x * 2;')
        check(cli, 'run', source, out='42\n')
        check(cli, 'check', source, out='Ready\n')
        unicode_rule = '\ufeffreturn "😀".length;'
        source_with_bom = work / 'unicode.zs'
        source_with_bom.write_text(unicode_rule, encoding='utf-8')
        check(cli, 'run', source_with_bom, out='2\n')
        check(cli, 'run', '-', stdin=unicode_rule, out='2\n')
        check(cli, 'repl', stdin=unicode_rule + '\n', out='2\n')
        check(cli, 'run', '-', stdin='return "blå 😀";', out='blå 😀\n')
        check(cli, 'check', '-', '--json', stdin='while (true) {} return 0;',
              out='{"status":"Ready","diagnostics":[]}\n')
        check(cli, 'check', '-', stdin='return 1 / 0;', out='Ready\n')
        check(cli, 'check', '-', stdin='return true + 1;',
              code=1, err='TypeError at line 1, column 16\n')
        bad = subprocess.run([cli, 'check', '-', '--json'], input='let x = "😀";\r\nreturn 2 + ;',
                             encoding='utf-8', capture_output=True, timeout=30)
        report = json.loads(bad.stdout)
        issue, = report['diagnostics']
        if (bad.returncode, bad.stderr, report['status'], issue['offset'],
                issue['line'], issue['column']) != (1, '', 'SyntaxError', 26, 2, 12):
            raise RuntimeError(f'Unexpected check result {bad}')
        check(cli, 'run', source, '--json',
              out='{"status":"Completed","value":42,"fuelUsed":6,"heapWordsUsed":0,"diagnostics":[]}\n')
        check(cli, 'run', '-', stdin='let x = 1;\r\nreturn 2 + ;',
              code=1, err='SyntaxError at line 2, column 12\n')
        check(cli, 'repl', stdin='return 2 + ;\nreturn 42;\n:quit\n',
              out='42\n', err='SyntaxError at line 1, column 12\n')
        check(cli, 'eval', 'return 0;', '--fuel', '-1', code=2,
              err='Invalid option or value for --fuel\n' +
                  subprocess.check_output([cli, '--help'], text=True))

    if output:
        output.mkdir(parents=True, exist_ok=True)
        for package in feed.glob('*.nupkg'):
            shutil.copy2(package, output)

print('PASS ZeroScript packages and CLI')
