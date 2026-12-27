#!/usr/bin/env python3
"""Turns the complete programs written directly on the docs pages into projects, so a test can compile them.

Most code on the pages is quoted from a sample (check-doc-snippets.py). A `no-sample` fence isn't, so nothing
would notice when an API it uses is renamed. Here every `no-sample` fence that is a whole program (it starts
with `using` or `open` lines, or has a class with a Main) becomes a project of its own. Fragments stay unchecked.

    scripts/doc-programs.py <output folder> <SDK version>

writes <output folder>/<page>-<line>/ for each program and <output folder>/all.proj, which compiles them all:

    dotnet build all.proj

sdk/test/run.sh doc_programs does both with the packed SDK. A program that this can't compile needs an entry
in SKIP, with the reason; an entry that matches nothing is an error, so the list can't go stale.
"""
import re
import sys
import textwrap
from pathlib import Path
from xml.sax.saxutils import quoteattr

DOCS = Path(__file__).resolve().parent.parent / 'docs'
FENCE = re.compile(r'(?ms)^( *)```(csharp|fsharp) no-sample[^\n]*\n(.*?)^ *```')

# (page, language, a line of the program): why it isn't compiled here.
SKIP = {
    ('from-dotnet/check-compatibility.md', 'fsharp', 'GetProperties'):
        'an example of code that the compatibility check refuses',
    ('from-dotnet/port-in-parts.md', 'csharp', 'using Shop;'):
        'uses the library made earlier on the page',
    ('from-dotnet/port-in-parts.md', 'fsharp', 'open Shop'):
        'uses the library made earlier on the page',
    ('guides/libraries/build-a-native-library.md', 'csharp', 'MathLib.'):
        "a .NET program that uses the library's generated bindings",
    ('guides/libraries/build-a-native-library.md', 'csharp', '[DllImport("MathLib")]'):
        'a .NET program, where extern methods need no safe or unsafe',
    ('guides/libraries/create-a-library.md', 'csharp', 'using Geometry;'):
        'uses the library made earlier on the page',
    ('guides/libraries/create-a-library.md', 'fsharp', 'open Geometry'):
        'uses the library made earlier on the page',
    ('guides/generated-code/generate-code-at-build-time.md', 'csharp', 'using Microsoft.CodeAnalysis.CSharp'):
        'a source generator, an ordinary .NET library that the compiler loads',
    ('memory/arenas/work-with-an-arena.md', 'fsharp', 'arena.AllocArray<int>(10)'):
        'continues the program earlier on the page',
}

# A namespace that the program opens -> what its project needs.
PACKAGES = {
    'Microsoft.AspNetCore.Builder': 'ZeroCSharp.HttpServer',
    'Microsoft.AspNetCore.Authentication': 'ZeroCSharp.Authentication',
    'Microsoft.Data.Sqlite': 'ZeroCSharp.Data.Sqlite',
    'Microsoft.Extensions.Caching.Memory': 'ZeroCSharp.MemoryCache',
    'System.IO.Compression': 'ZeroCSharp.Compression',
    'System.Net.Http': 'ZeroCSharp.Http',
    'System.Net.ServerSentEvents': 'ZeroCSharp.Http',
    'System.Net.WebSockets': 'ZeroCSharp.Http',
    'ZeroScript': 'ZeroCSharp.Script',
}
PROPERTIES = {
    'Zero.Reflection': '<ZeroReflection>Automatic</ZeroReflection>',
    'Hardware': '<ZeroTarget>pico2</ZeroTarget>',
    'Rp2350': '<ZeroTarget>pico2</ZeroTarget>',
    'System.Device.Gpio': '<ZeroTarget>pico2</ZeroTarget>',
}


def is_program(code, language):
    # Comments and directives (#nowarn, #nullable) may stand before the first `open` or `using`.
    lines = [l.strip() for l in code.split('\n') if l.strip() and not re.match(r'//|#', l.strip())]
    if language == 'fsharp':
        return bool(lines) and re.match(r'open [A-Z]|module [A-Z]|namespace ', lines[0]) is not None
    return bool(lines) and (re.fullmatch(r'using (static )?[A-Z][\w.]*;', lines[0]) is not None
                            or re.search(r'(?m)^ +(public )?static (async )?(void|int|Task|Task<int>) Main\(', code) is not None)


def programs():
    for page in sorted(DOCS.rglob('*.md')):
        relative = page.relative_to(DOCS)
        if relative.parts[0] == 'superpowers' or 'reference' in relative.parts:
            continue
        text = page.read_text(encoding='utf-8')
        for m in FENCE.finditer(text):
            code = textwrap.dedent(m[3])
            if is_program(code, m[2]):
                yield relative.as_posix(), text.count('\n', 0, m.start()) + 1, m[2], code


def project(language, code, version):
    opened = set(re.findall(r'(?m)^\s*(?:using|open)\s+([A-Z][\w.]*);?\s*$', code))
    packages = sorted({PACKAGES[n] for n in opened if n in PACKAGES})
    properties = sorted({PROPERTIES[n] for n in opened if n in PROPERTIES})
    entry = language == 'fsharp' or re.search(r'\bMain\(', code) or has_statements(code)
    items = ['<Compile Include="Program.fs" />'] if language == 'fsharp' else []
    items += [f'<PackageReference Include={quoteattr(p)} Version="$(ZeroSdkVersion)" />' for p in packages]
    return (f'<Project Sdk="ZeroCSharp.Sdk/{version}">\n  <PropertyGroup>\n'
            f'    <OutputType>{"Exe" if entry else "Library"}</OutputType>\n'
            + ''.join(f'    {p}\n' for p in properties)
            + '  </PropertyGroup>\n  <ItemGroup>\n' + ''.join(f'    {i}\n' for i in items)
            + '  </ItemGroup>\n</Project>\n')


def has_statements(code):
    """Whether a C# file has top-level statements: a line at the left edge that isn't part of a type."""
    for line in code.split('\n'):
        if not line or line[0] in ' \t{}/[)' or re.match(r'using (static )?[A-Z][\w.]*;', line):
            continue
        if not re.match(r'((public|internal|static|sealed|abstract|partial|readonly|unsafe|file|ref) )*'
                        r'(class|struct|record|interface|enum|union|delegate|namespace)\b', line):
            return True
    return False


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    out, version = Path(sys.argv[1]), sys.argv[2]
    used, names = set(), []
    for page, line, language, code in programs():
        skip = next((k for k in SKIP if k[0] == page and k[1] == language and k[2] in code), None)
        if skip:
            used.add(skip)
            continue
        name = f'{Path(page).stem}-{line}'
        folder = out / name
        folder.mkdir(parents=True, exist_ok=True)
        extension = 'fs' if language == 'fsharp' else 'cs'
        (folder / f'Program.{extension}').write_text(f'// docs/{page}, line {line}\n{code}', encoding='utf-8')
        (folder / f'{name}.{extension}proj').write_text(project(language, code, version), encoding='utf-8')
        names.append(f'{name}/{name}.{extension}proj')
    stale = [k for k in SKIP if k not in used]
    if stale:
        sys.exit('SKIP entries that match no program: ' + '; '.join(' | '.join(k) for k in stale))
    projects = ''.join(f'    <Program Include="{n}" />\n' for n in names)
    (out / 'all.proj').write_text(f'''<Project DefaultTargets="Build">
  <ItemGroup>
{projects}  </ItemGroup>
  <Target Name="Restore">
    <MSBuild Projects="@(Program)" Targets="Restore" BuildInParallel="true" ContinueOnError="ErrorAndContinue" Properties="ForRestore=true" />
  </Target>
  <!-- Compile, not Build: enough to find a missing or changed API, and it needs no linker for the boards. -->
  <Target Name="Build">
    <MSBuild Projects="@(Program)" Targets="PrepareForBuild;Compile" BuildInParallel="true" ContinueOnError="ErrorAndContinue" Properties="EmitCompilerGeneratedFiles=false" />
  </Target>
</Project>
''', encoding='utf-8')
    print(f'{len(names)} programs, {len(used)} skipped.')


if __name__ == '__main__':
    main()
