"""Show the numbered solutions in the guide and link to the matching tests and proofs."""
from html import escape
import re

TOPIC = re.compile(r'<!-- leetcode: (\w+) -->')
PROBLEM = re.compile(r'// (\d+)\. (.+)')
ALIAS = re.compile(r'using (\w+)\s*=.+;')


def leetcode_guide(html, root, repo):
    runner = 'samples/LeetCode75.cs'
    cases = {}
    for line, text in enumerate((root / runner).read_text().splitlines(), 1):
        if match := re.fullmatch(r'\s*case (\d+):', text):
            cases[match[1]] = line
    shown = set()

    def topic(marker):
        source = f'samples/LeetCode75/{marker[1]}.cs'
        proof = f'scripts/prove/leetcode/{marker[1]}.cs'
        proof_lines = {match[1]: n for n, text in enumerate((root / proof).read_text().splitlines(), 1)
                       if (match := PROBLEM.fullmatch(text))}
        lines = (root / source).read_text().splitlines()
        starts = [i for i, text in enumerate(lines) if PROBLEM.fullmatch(text)]
        aliases = {match[1]: line for line in lines if (match := ALIAS.fullmatch(line))}
        blocks = []
        for start, end in zip(starts, starts[1:] + [len(lines)]):
            number, title = PROBLEM.fullmatch(lines[start]).groups()
            if number in shown or number not in cases or number not in proof_lines:
                raise SystemExit(f'{source}:{start + 1}: duplicate LeetCode {number} or missing test or proof')
            shown.add(number)
            code = '\n'.join(lines[start + 1:end]).rstrip()
            imports = [line for name, line in aliases.items() if re.search(rf'\b{name}\b', code)]
            if imports:
                code = '\n'.join(imports) + '\n\n' + code
            blocks.append(
                f'<details class="lesson" id="problem-{number}">'
                f'<summary>{number}. {escape(title)}</summary>'
                f'<p data-pagefind-ignore><a href="{repo}/{source}#L{start + 1}">Source</a> · '
                f'<a href="{repo}/{runner}#L{cases[number]}">Test case</a> · '
                f'<a href="{repo}/{proof}#L{proof_lines[number]}">Proof</a></p>'
                f'<pre data-pagefind-ignore><code class="language-csharp">{escape(code)}</code></pre>'
                '</details>')
        return '\n'.join(blocks)

    html = TOPIC.sub(topic, html)
    if len(shown) != 75 or shown != cases.keys():
        raise SystemExit(f'LeetCode guide covers {len(shown)} problems. Check topics against {runner}.')
    return html
