#!/usr/bin/env python3
"""Build the documentation site from the Markdown pages in docs/ (see docs/README.md)."""
import argparse
from html import escape
import json
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path
from urllib.parse import quote

from doc_leetcode import leetcode_guide
from doc_samples import MARKER, regions
from doc_sections import GENERATED, GROUPS, SECTIONS

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / 'docs'
CONTENT = ROOT / '.livedocs/content'
OUTPUT = ROOT / 'output'
CONFIG = json.loads((ROOT / '.livedocs/config.json').read_text(encoding='utf-8'))
# FsLiveDocs 0.7.3 loads project assemblies only from absolute paths.
PROJECTS = [str(ROOT / project) for project in CONFIG['projects']]
EXAMPLES_PROJECT = ROOT / '.livedocs/examples/Examples.fsproj'

# Where the site is published, for the absolute links that link previews need.
SITE_URL = 'https://onurgumus.github.io/zero-csharp/'
# The link-preview image, drawn from docs/social/card.html.
# The ?v= changes with the image, so sites that cached the old one fetch it again.
SOCIAL_IMAGE = 'img/social.png?v=3'
SOCIAL_IMAGE_ALT = ('Zero C#, C# with nothing underneath. Kept: C# 15, real generics, interfaces, '
                    'records and lambdas. Left out: the garbage collector and the .NET runtime. '
                    'Runs on Linux, macOS, Windows, WebAssembly, DOS and UEFI.')
# Search synonyms. Each entry is one topic's names: a page that mentions any of them, by the
# pattern, gets all of the words added (hidden) to what Pagefind indexes; and a search for one of
# the spellings in "typed" is rewritten to those words first. So "F#" finds pages that say
# "fsharp", and "wasm" pages that say only "WebAssembly". Pagefind splits "F#", "C#" and ".NET"
# into nothing useful, hence the rewrite.
SYNONYMS = [
    # (pattern that finds the topic on a page, words indexed, spellings a search may use)
    (r'F#|\bfsharp\b|\.fsproj\b', 'fsharp', ['f#', 'f sharp']),
    (r'C#|\bcsharp\b|\.csproj\b', 'csharp', ['c#', 'c sharp']),
    (r'\.NET\b|\bdotnet\b', 'dotnet', ['.net']),
    (r'\bLeetCode 75\b', 'leetcode', ['leet code', 'leetcode75']),
    (r'WebAssembly|\bwasm\b|\bWASI\b', 'webassembly wasm wasi', ['web assembly']),
    (r'Commodore 64|\bC64\b', 'c64 commodore', ['commodore 64']),
    (r'Commander X16|\bX16\b|\bcx16\b', 'cx16 x16 commander', ['commander x16']),
    (r'Pico 2|Uno R4|microcontroller|\bRP2350\b', 'microcontroller pico arduino embedded',
     ['micro controller', 'mcu']),
    (r'\bGPU\b|\bMetal\b|\bCUDA\b', 'gpu metal cuda', []),
    (r'garbage collector|\bGC\b', 'gc garbage collector', ['garbage collection']),
    (r'\bfibers?\b|green thread', 'fiber fibers coroutine green', ['green threads', 'coroutines']),
    (r'\basync\b|\bawait\b', 'async await', []),
    (r'\bLINQ\b|AsQuery\(', 'linq query', []),
    (r'regular expression|\bRegex\b', 'regex regular expression', ['regexp']),
    (r'\bTLS\b|\bHTTPS\b|SslStream', 'tls https ssl', []),
    (r'Catch\.Run|\bexceptions?\b|\bthrow\b', 'exception exceptions catch throw', ['try catch']),
    (r'\bNativeAOT\b|PublishAot', 'nativeaot aot publishaot', ['native aot']),
    (r'\bZ3\b|\bprover\b|Contract\.', 'z3 prover proof contracts', ['theorem prover', 'code contracts']),
    (r'\[NoAlloc\]|\[NoLock\]|ZERO027', 'noalloc nolock interrupt', ['no alloc', 'no lock']),
    (r'\bSIMD\b|Vector128|Vector256', 'simd vector intrinsics', []),
    (r'\bDOS\b|FreeDOS', 'dos freedos msdos', ['ms-dos']),
]

# The search rewrite's code: each spelling, as a whole word, becomes its indexed words.
SEARCH_REWRITE = r'''window.zeroSearchTerm = (term) => {
  let text = ' ' + term.toLowerCase() + ' ';
  for (const [typed, words] of Object.entries(zeroSpellings)) {
    const escaped = typed.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    const pattern = new RegExp('(^|[\\s(])' + escaped + '(?=[\\s),.;:!?]|$)', 'g');
    text = text.replace(pattern, '$1' + words);
  }
  return text.trim();
};
'''
# Files and folders copied into the site as they are.
ASSETS = ['index.html', 'content', 'fonts', 'img']


def run(*command):
    print('+', ' '.join(command), flush=True)
    if subprocess.run(command, cwd=ROOT).returncode:
        raise SystemExit(f'Documentation build failed at: {" ".join(command)}')


def front_matter(source):
    """The page's front matter, and its "index: <n>" (its place in the sidebar)."""
    body = source.read_text(encoding='utf-8')
    front = re.match(r'---\n(.*?)\n---\n', body, re.S)
    if not front:
        raise SystemExit(f'{source.relative_to(ROOT)}: missing front matter')
    order = re.search(r'^index: (\d+)$', front[1], re.M)
    if not order:
        raise SystemExit(f'{source.relative_to(ROOT)}: front matter has no "index: <n>"')
    return body, front, int(order[1])


def prepare():
    """Copy the pages into .livedocs/content, named so FsLiveDocs orders them as the front matter says.
    Returns (address, title) of every page, in reading order."""
    if CONTENT.exists():
        shutil.rmtree(CONTENT)
    CONTENT.mkdir(parents=True)
    pages = []
    for number, section in enumerate(SECTIONS, 1):
        places = {}  # (group's place, page's place) -> page: two pages in one place would be ordered by name
        for source in sorted((DOCS / section).rglob('*.md')):
            body, front, order = front_matter(source)
            relative = source.relative_to(DOCS / section)
            if len(relative.parts) > 2:
                raise SystemExit(f'{source.relative_to(ROOT)}: groups don\'t nest')
            # FsLiveDocs orders folders and files by a numeric prefix and drops it from the address.
            name = 'index.md' if source.stem == 'index' else f'{order:03d}-{source.stem}.md'
            target = CONTENT / f'{number * 100 + 50:03d}-{section}'
            place = (order,)
            if len(relative.parts) == 2:
                group = f'{section}/{relative.parts[0]}'
                if group not in GROUPS:
                    raise SystemExit(f'docs/{group}: no such group in scripts/doc_sections.py')
                target /= f'{GROUPS[group][1]:03d}-{relative.parts[0]}'
                place = (GROUPS[group][1], order)
            if place in places:
                raise SystemExit(f'{source.relative_to(ROOT)}: "index: {order}" is also that of {places[place]}')
            places[place] = source.name
            target /= name
            target.parent.mkdir(parents=True, exist_ok=True)
            # Front matter keys FsLiveDocs doesn't know are removed from the front matter only.
            matter = re.sub(r'^(?:category|categoryindex|index): .*\n', '', front[0], flags=re.M)
            # "no-sample" is for check-doc-snippets.py: FsLiveDocs refuses an F# fence with a word it
            # doesn't know. (On a C# fence it ignores it.)
            text = re.sub(r'^( *```fsharp) no-sample\b', r'\1', body[front.end():], flags=re.M)
            target.write_text(matter + text, encoding='utf-8')
            title = re.search(r'^title: (.*)$', front[1], re.M)
            if not title:
                raise SystemExit(f'{source.relative_to(ROOT)}: front matter has no title')
            pages.append(((number, *place), f'{section}/{relative.with_suffix(".html").as_posix()}', title[1].strip()))
        for group in GROUPS:
            if group.startswith(f'{section}/') and (GROUPS[group][1],) in places:
                raise SystemExit(f'scripts/doc_sections.py: {group} has the place of {places[(GROUPS[group][1],)]}')
    return [(address, title) for _, address, title in sorted(pages)]


def breadcrumb(address, up):
    """Where a page is: its section, which links to the section's first page, and its group."""
    section, *rest = address.split('/')
    crumbs = [] if rest == ['index.html'] else [f'<a href="{up}{section}/index.html">{escape(SECTIONS[section])}</a>']
    if len(rest) == 2:
        label = escape(GROUPS[f'{section}/{rest[0]}'][0])
        crumbs.append(label if address != f'{GENERATED}/index.html' else '')
    crumbs = [crumb for crumb in crumbs if crumb]
    if not crumbs:
        return ''
    return ('<nav class="crumbs not-prose" aria-label="Breadcrumb" data-pagefind-ignore>'
            + '<span aria-hidden="true">/</span>'.join(crumbs) + '</nav>')


def neighbours(before, after, up):
    """Links to the previous and the next page in reading order."""
    links = [f'<a class="{kind}" rel="{kind}" href="{up}{page[0]}"><small>{label}</small>{escape(page[1])}</a>'
             for kind, label, page in (('prev', 'Previous', before), ('next', 'Next', after)) if page]
    return f'<nav class="neighbours not-prose" aria-label="Previous and next page" data-pagefind-ignore>{"".join(links)}</nav>'


def redirect(old, new, anchors):
    """A page at an old address that sends the reader on. A link's #anchor and ?query go along:
    anchors has the ones that got another name or page, and new's own #anchor is for links without one."""
    page = OUTPUT / old
    if page.exists():
        raise SystemExit(f'docs/redirects.txt: {old} is a page again; drop its line')

    def away(address):
        return os.path.relpath(OUTPUT / address, page.parent).replace(os.sep, '/')
    target = away(new)
    moved = {anchor: away(address) for anchor, address in anchors.items()}
    page.parent.mkdir(parents=True, exist_ok=True)
    page.write_text('<!doctype html><html lang="en"><head><meta charset="utf-8"><title>Moved</title>'
                    f'<link rel="canonical" href="{SITE_URL}{new}">'
                    f'<script>(function () {{ var to = {json.dumps(target)}, moved = {json.dumps(moved)};'
                    'var hash = location.hash.slice(1);'
                    'if (hash && Object.hasOwn(moved, hash)) to = moved[hash];'
                    'else if (hash && "*" in moved) to = moved["*"];'
                    'else if (hash) to = to.split("#")[0] + "#" + hash;'
                    'var parts = to.split("#");'
                    'location.replace(parts[0] + location.search + (parts[1] ? "#" + parts[1] : "")); })();</script>'
                    f'<noscript><meta http-equiv="refresh" content="0; url={target}"></noscript></head>'
                    f'<body><a href="{target}">This page has moved.</a>'
                    + ''.join(f'<a hidden href="{address}"></a>' for address in moved.values())
                    + '</body></html>\n', encoding='utf-8')


# An F# block FsLiveDocs couldn't type-check is coloured by spelling: every capitalised name is a
# "type". So in ctx.WebSockets.IsWebSocketRequest or part.Count the members came out in the type
# colour, and half of each line was brown. Two kinds of name become plain ones, as highlight.js
# leaves them in the C# next to it:
# - a capitalised name after the dot of a value (a name that starts in lower case, a closing
#   bracket, a string, or a line that starts with the dot);
# - a method called on a type: the BadRequest of Results.BadRequest(), a name before "(" or the
#   "<" of its type arguments, or before an argument on the same line (Out.Line text).
# A name after a type or a namespace otherwise stays as it is (System.Text, Color.Red).
LEXICAL_BLOCK = re.compile(r'<div class="livedocs-code livedocs-lexical-code\b.*?</code>', re.S)
TOKEN = re.compile(r'<span class="tok-([a-z-]+)">([^<]*)</span>')
# true, false and null are keywords to FsLiveDocs and literals, in the numbers' colour, to
# highlight.js: the F# takes the C#'s colour.
LITERAL = re.compile(r'<span class="tok-keyword">(true|false|null)</span>')


# In lexical blocks, Foo.Bar x can be either a method or a constructor.
# Keep the qualified constructors used without "new" in the F# examples.
def qualified_constructor(owner, name):
    return ((owner == 'Shapes' and name.endswith('Shape')) or
            (owner == 'CsLib' and name == 'IntStack'))


def members_as_names(block):
    tokens = [[m[1], m[2], m.start(), m.end()] for m in TOKEN.finditer(block)]

    def same_line(a, b):   # line breaks are between the token spans, not in them
        return '\n' not in block[tokens[a][3]:tokens[b][2]]

    previous, after_dot = 'plain', ''   # after_dot: 'value', 'type' or ''
    constructing = False                # in the type's path after new or inherit
    for n, token in enumerate(tokens):
        kind, text = token[0], token[1]
        if kind == 'keyword':
            constructing = text in ('new', 'inherit')
        elif kind not in ('type', 'plain') and not (kind == 'operator' and text == '.'):
            constructing = False
        if kind == 'type' and after_dot and not constructing:
            call = (n + 1 < len(tokens) and tokens[n + 1][1] in ('(', '&lt;')
                    and same_line(n, n + 1))
            # F#'s call without brackets: File.ReadAllText path, Out.Line "text", Async.Sleep 1.
            if (not call and n + 2 < len(tokens) and tokens[n + 1][0] == 'plain'
                    and same_line(n, n + 2)):
                call = tokens[n + 2][0] in ('identifier', 'string', 'number') or tokens[n + 2][1] == '('
            if after_dot == 'value' or (call and not qualified_constructor(tokens[n - 2][1], text)):
                kind = token[0] = 'identifier'
        after_dot = ''
        if kind == 'operator' and text == '.':
            after_dot = 'type' if previous in ('type', 'module', 'namespace') else \
                        '' if previous == 'operator' else 'value'
        # A member of a value is a value: in a.B.C, C follows B as B follows a.
        previous = 'identifier' if token[0] == 'identifier' else kind
    out, at = [], 0
    for kind, text, start, end in tokens:
        out += [block[at:start], f'<span class="tok-{kind}">{text}</span>']
        at = end
    return ''.join(out) + block[at:]


def social_tags(title, address):
    """The meta tags link previews read, for a guide page."""
    tags = [
        ('property', 'og:type', 'article'),
        ('property', 'og:site_name', CONFIG['siteName']),
        ('property', 'og:title', title),
        ('property', 'og:url', address),
        ('property', 'og:image', SITE_URL + SOCIAL_IMAGE),
        ('property', 'og:image:width', '1200'),
        ('property', 'og:image:height', '630'),
        ('property', 'og:image:alt', SOCIAL_IMAGE_ALT),
        ('name', 'twitter:card', 'summary_large_image'),
    ]
    return ''.join(f'<meta {kind}="{key}" content="{value}">' for kind, key, value in tags)


def sample_link(match):
    path, region = match.groups()
    if region == 'file':
        return match[0]
    source = regions(ROOT / path)[region]
    url = f'{CONFIG["repoUrl"]}/blob/master/{quote(path)}#L{source.first}-L{source.last}'
    return (f'<small class="sample-source" data-pagefind-ignore>'
            f'<a href="{escape(url)}">View in {escape(Path(path).name)}</a></small>')


def finish(pages):
    # The API pages (and llms.txt) document F# projects; this site has only the placeholder.
    # Its reference section takes their place, also for FsLiveDocs's "a" keyboard shortcut.
    shutil.rmtree(OUTPUT / 'api', ignore_errors=True)
    (OUTPUT / 'llms.txt').unlink(missing_ok=True)
    (OUTPUT / 'api').mkdir()
    (OUTPUT / 'api/index.html').write_text(
        '<!doctype html><html lang="en"><head><meta charset="utf-8">'
        '<meta http-equiv="refresh" content="0; url=../reference/index.html"><title>Reference</title></head>'
        '<body><a href="../reference/index.html">Reference</a></body></html>\n')
    # The samples' WebAssembly builds, for "Run it in your browser". CI builds them first
    # (./build.sh --wasm); without them the page still builds, and says so when run.
    modules = sorted((ROOT / 'bin/wasm').glob('*.wasm'))
    # ZeroScript has its own SDK project. It also works in a checkout
    # without any of the other sample binaries.
    runner = ROOT / 'dotnet/ZeroScript.Wasm/bin/Release/zero03/wasm/ZeroScriptRunner.wasm'
    if runner.is_file():
        modules.append(runner)
    if modules:
        (OUTPUT / 'wasm').mkdir(exist_ok=True)
        (OUTPUT / 'wasm/src').mkdir(exist_ok=True)
        for directory in ['zerocore', 'lib']:
            shutil.copyfile(ROOT / directory / 'THIRD-PARTY-NOTICES.txt',
                            OUTPUT / 'wasm' / f'{directory}-THIRD-PARTY-NOTICES.txt')
        for module in modules:
            shutil.copyfile(module, OUTPUT / 'wasm' / module.name)
            # The sample's source, which the page shows next to its output.
            source = ROOT / 'samples' / (module.stem + '.cs')
            if source.exists():
                shutil.copyfile(source, OUTPUT / 'wasm/src' / source.name)
    else:
        print('No bin/wasm/*.wasm: the browser page will have nothing to run.', flush=True)
    for name in ASSETS:
        source = DOCS / name
        if source.is_dir():
            shutil.copytree(source, OUTPUT / name, dirs_exist_ok=True)
        else:
            shutil.copyfile(source, OUTPUT / name)
    # Both Beacon pages have their own canvas host, outside the WASI runner.
    for variant in ['', 'fsharp']:
        beacon = ROOT / 'bin/wasm/Beacon' / variant
        page = OUTPUT / 'beacon' / variant
        if (beacon / 'Beacon.wasm').is_file():
            page.mkdir(parents=True, exist_ok=True)
            for name in ['index.html', 'game.js', 'Beacon.wasm']:
                shutil.copyfile(beacon / name, page / name)
    # The search rewrite, from SYNONYMS: each spelling a search may use becomes the indexed words.
    spellings = {typed: indexed for _, indexed, typed_list in SYNONYMS for typed in typed_list}
    (OUTPUT / 'content/search.js').write_text(
        '// Written by scripts/build-docs.py from its SYNONYMS table.\n'
        f'const zeroSpellings = {json.dumps(spellings, sort_keys=True)};\n' + SEARCH_REWRITE,
        encoding='utf-8')
    labels = [*SECTIONS.items(), *((group, label) for group, (label, _) in GROUPS.items())]
    reading = [page for page in pages if not page[0].startswith(f'{GENERATED}/')]
    places = {address: n for n, (address, _) in enumerate(reading)}
    listed = {address for address, _ in pages}
    for page in OUTPUT.rglob('*.html'):
        text = page.read_text(encoding='utf-8')
        if 'id="sidebar-root"' not in text:
            continue
        depth = len(page.relative_to(OUTPUT).parts) - 1
        up = '../' * depth
        # Let readers find declarations, callers and cleanup omitted from an excerpt.
        text = MARKER.sub(sample_link, text)
        # Pages with a sample runner get the script that runs the WebAssembly builds.
        if 'data-wasm-runner' in text and 'content/run-wasm.js"' not in text:
            text = text.replace('</body>', f'<script type="module" src="{up}content/run-wasm.js"></script></body>')
        # FsLiveDocs has no setting for extra scripts: add the highlighter for C#, shell and C.
        if 'content/csharp.js' not in text:
            text = text.replace('</body>', f'<script src="{up}content/highlight.min.js" defer></script>'
                                           f'<script src="{up}content/csharp.js" defer></script></body>')
        # F# blocks that FsLiveDocs colours by spelling alone: a member of a value isn't a type.
        text = LEXICAL_BLOCK.sub(lambda m: members_as_names(m[0]), text)
        text = LITERAL.sub(r'<span class="tok-number">\1</span>', text)
        # Drop what FsLiveDocs adds for the (removed) API pages: links to them (relative ones only, so a
        # link to someone else's api/ survives), the list items they leave empty, and the sidebar's
        # empty "API Reference" section.
        text = re.sub(r'<a\b[^>]*href="(?:\.\./)*api/[^"]*"[^>]*>.*?</a>', '', text, flags=re.S)
        text = re.sub(r'<li data-sidebar-item="true">\s*</li>', '', text)
        text = re.sub(r'<div data-sidebar-section="true">\s*<h3 id="api-reference".*?</ul>\s*</div>', '',
                      text, flags=re.S)
        # Sidebar sections are named after their folders; give them their labels.
        for section, label in labels:
            text = re.sub(rf'(data-docs-group="{section}"><summary[^>]*><span>)[^<]*(</span>)',
                          lambda m: m[1] + label + m[2], text)
        # Guides use the base prose size on every screen width; FsLiveDocs enlarges it from md up.
        text = re.sub(r'(<main\b[^>]*class="[^"]*?)\s+md:prose-lg', r'\1', text, count=1)
        # Link previews (Open Graph and Twitter): the page's title, its address and the site's card.
        if 'property="og:image"' not in text:
            title = re.search(r'<title>(.*?)</title>', text, re.S)
            title = ' '.join(title[1].split()).replace('"', '&quot;') if title else CONFIG['siteName']
            address = SITE_URL + page.relative_to(OUTPUT).as_posix()
            text = text.replace('</head>', social_tags(title, address) + '</head>', 1)
        # The site's icon, as the landing page has it: FsLiveDocs adds none.
        if 'rel="icon"' not in text:
            text = text.replace('</head>', f'<link rel="icon" href="{up}img/favicon.svg" type="image/svg+xml">'
                                           '</head>', 1)
        # Search synonyms (SYNONYMS): the other names of the page's topics, hidden, for Pagefind.
        main = re.search(r'<main\b.*?</main>', text, re.S)
        if main and 'data-zero-synonyms' not in text:
            body = re.sub(r'<[^>]+>', ' ', main[0])
            words = ' '.join(indexed for pattern, indexed, _ in SYNONYMS if re.search(pattern, body))
            if words:
                text = text.replace('</main>', f'<span data-zero-synonyms class="sr-only">{words}</span></main>', 1)
        # Searches are rewritten with the same table before Pagefind sees them.
        if 'content/search.js' not in text:
            text = text.replace('<script src="../pagefind/pagefind-ui.js">'.replace('../', up),
                                f'<script src="{up}content/search.js"></script>'
                                f'<script src="{up}pagefind/pagefind-ui.js">', 1)
            text = text.replace("new PagefindUI({ element: '#search-ui', showSubResults: true })",
                                "new PagefindUI({ element: '#search-ui', showSubResults: true, "
                                "processTerm: window.zeroSearchTerm })", 1)
        address = page.relative_to(OUTPUT).as_posix()
        if address == 'guides/leetcode-75.html':
            text = leetcode_guide(text, ROOT, CONFIG['repoUrl'] + '/blob/master')
        # Where the page is, above its title, and the pages before and after it, below its text.
        if address in listed and 'class="crumbs' not in text:
            text = re.sub(r'(<main\b[^>]*>.*?)(<h1\b)', lambda m: m[1] + breadcrumb(address, up) + m[2],
                          text, count=1, flags=re.S)
        if address in places:
            n = places[address]
            text = text.replace('</main>', neighbours(reading[n - 1] if n else None,
                                reading[n + 1] if n + 1 < len(reading) else None, up) + '</main>', 1)
        # Search indexes page content only, not navigation.
        if 'data-pagefind-body' not in text:
            text, found = re.subn(r'<main(?=[\s>])', '<main data-pagefind-body', text, count=1)
            if not found:
                raise SystemExit(f'{page.relative_to(OUTPUT)}: no <main> element to index for search')
        page.write_text(text, encoding='utf-8')
    missing = [page for page, _ in pages if not (OUTPUT / page).is_file()]
    if missing:
        raise SystemExit('Pages missing from the site: ' + ', '.join(missing))
    # Pages that moved (docs/redirects.txt): a page at each old address sends the reader on.
    moved = {}
    for line in (DOCS / 'redirects.txt').read_text(encoding='utf-8').splitlines():
        if line.strip() and not line.startswith('#'):
            old, new = line.split()
            old, _, anchor = old.partition('#')
            moved.setdefault(old, {})[anchor] = new
    # The library's pages were in reference/ itself.
    for page in (OUTPUT / GENERATED).glob('*.html'):
        if page.stem != 'index':
            moved.setdefault(f'reference/{page.name}', {'': f'{GENERATED}/{page.name}'})
    for old, targets in moved.items():
        if '' not in targets:
            raise SystemExit(f'docs/redirects.txt: {old} needs a line without an #anchor')
        redirect(old, targets.pop(''), targets)
    print(f'Built {len(pages)} pages.', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--prepare-only', action='store_true', help='Assemble the pages without building.')
    options = parser.parse_args()
    run(sys.executable, 'scripts/gen-reference.py')
    run(sys.executable, 'scripts/check-doc-snippets.py')
    pages = prepare()
    if options.prepare_only:
        return
    run('dotnet', 'build', '-v', 'q', '-nologo', str(EXAMPLES_PROJECT))
    if OUTPUT.exists():
        shutil.rmtree(OUTPUT)
    run('dotnet', 'livedocs', 'build', *PROJECTS, '--version', 'latest', '--interactive', 'false', '--banner', 'false')
    finish(pages)
    # Index the final site, including the homepage; fail if Pagefind can't.
    run('npx', '--yes', 'pagefind@1.5.2', '--site', 'output')
    run(sys.executable, 'scripts/check-doc-links.py')


if __name__ == '__main__':
    main()
