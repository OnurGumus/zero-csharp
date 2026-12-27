"""The site's structure: which folders under docs/ are published, and what the sidebar calls them.

The site is sorted by topic. A section starts with its index.md, which explains the topic and lists all of its
pages. Bigger sections have groups, a folder each. Groups don't nest and have no index page of their own.
A page's place is the "index: <n>" of its front matter; a group's is the number below, in the same count.
Everything else in docs/ (plans, specs, notes) stays out of the site.
"""

# Folder under docs/ -> sidebar label, in sidebar order.
SECTIONS = {
    'get-started': 'Get started',
    'from-dotnet': 'From .NET',
    'memory': 'Memory',
    'guides': 'Guides',
    'errors': 'Errors and checks',
    'fsharp': 'F#',
    'platforms': 'Platforms',
    'reference': 'Reference',
}

# Section/folder -> (sidebar label, place in the section).
GROUPS = {
    'get-started/tutorial': ('Tutorial: a quiz', 3),
    'memory/temporary': ('Temporary scopes', 2),
    'memory/arenas': ('Arenas and scratch memory', 3),
    'memory/collections': ('Collections and queries', 4),
    'memory/checks': ('Find memory mistakes', 5),
    'guides/text': ('Text', 1),
    'guides/formats': ('JSON, XML and binary data', 2),
    'guides/system': ('Files, processes and time', 3),
    'guides/network': ('Network and security', 4),
    'guides/concurrency': ('Async, fibers and threads', 5),
    'guides/packages': ('Packages', 6),
    'guides/libraries': ('Make libraries and call C', 7),
    'guides/generated-code': ('Reflection and generated code', 8),
    'guides/speed': ('Speed, math and the GPU', 9),
    'guides/zeroscript': ('ZeroScript', 10),
    'errors/prove': ('Prove your code', 8),
    'platforms/web': ('The web', 4),
    'platforms/microcontrollers': ('Microcontrollers', 5),
    'platforms/c64': ('Commodore 64', 6),
    'platforms/x16': ('Commander X16', 7),
    'reference/library': ('Library API', 9),
}

# The pages scripts/gen-reference.py writes from lib/. They aren't committed.
GENERATED = 'reference/library'
