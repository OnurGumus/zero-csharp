"""Read the same source regions for snippet checks and links to the full sample."""
from functools import cache
from pathlib import Path
import re
import textwrap
from typing import NamedTuple

ROOT = Path(__file__).resolve().parents[1]
MARKER = re.compile(r'<!-- sample: (\S+) ([\w-]+) -->')
REGION_LINE = re.compile(r'^[ \t]*// docs:([\w-]+)[ \t]*$')


class Region(NamedTuple):
    text: str
    first: int
    last: int


@cache
def regions(path):
    """{name: Region} for a sample, or raises ValueError for unclosed, nested or repeated regions."""
    lines = path.read_text(encoding='utf-8').splitlines()
    where = path.relative_to(ROOT)
    found, current, start = {}, None, 0
    for number, line in enumerate(lines, 1):
        marker = REGION_LINE.match(line)
        if not marker:
            continue
        if marker[1] == 'end':
            if current is None:
                raise ValueError(f'{where}:{number}: docs:end without a region')
            text = textwrap.dedent('\n'.join(lines[start:number - 1])).strip('\n')
            found[current] = Region(text, start + 1, number - 1)
            current = None
        elif current is not None:
            raise ValueError(f'{where}:{number}: region {marker[1]} starts inside {current}')
        elif marker[1] in found or marker[1] == 'file':
            raise ValueError(f'{where}:{number}: region {marker[1]} is defined twice ("file" is the whole file)')
        else:
            current, start = marker[1], number
    if current is not None:
        raise ValueError(f'{where}: region {current} has no docs:end')
    text = '\n'.join(line for line in lines if not REGION_LINE.match(line)).strip('\n')
    found['file'] = Region(text, 1, len(lines))
    return found
