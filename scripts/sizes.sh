#!/usr/bin/env bash
# Program sizes on the Commodore 64 and the Arduino Uno R4, checked against
# master's after a build.
#
# Why: those machines have 50 KB (the C64's whole program, heap and stacks)
# and 32 KB of RAM (the R4), and several samples sit within a few KB of the
# limit. A change elsewhere in lib/ or zerocore that adds a few KB to every
# program goes unnoticed until one stops fitting, long after; this makes
# the pull request that grows them say so.
#
# There is no ledger in the repository: every pull request that touched lib/
# changed the same lines of one, and each merge made the others conflict.
# Instead, CI on master saves the sizes it built as the artifact
# sizes-<target>, and a pull request is checked against those of the master
# it is based on.
#
#   bin/c64/sizes.txt  <sample> <bytes of the .prg>
#   bin/r4/sizes.txt   <sample> <flash bytes> <RAM bytes before the heap>
#
# A program more than SIZE_SLACK bytes (default 256) bigger than master's
# fails the check, unless the pull request (SIZE_PR, or the current branch's)
# has the label size-ok: growth that is worth it, said why in the PR. The
# label is read when the check runs, so after adding it, rerun the job.
# New programs, and any program when master's sizes can't be had (no gh, no
# network), are only reported.
#
# Usage:  scripts/sizes.sh c64|r4    (after ./build.sh --c64 / --r4)
#   SIZE_BASELINE=<file>  compare with this file instead of master's artifact
#   SIZE_BASE=<commit>    compare with the sizes of this master commit
#   SIZE_CHECK=record     only write bin/<target>/sizes.txt (CI on master)
#   SIZE_WAIT=<seconds>   how long to wait for the sizes of the master commit
#                         this build is based on while CI on master is still
#                         making them (default 1200 on CI, else 0)
#   SIZE_CREEP=<bytes>    growth allowed against the oldest sizes CI keeps,
#                         past what size-ok pull requests grew it by (below)
#                         (default 2048)
#   SIZE_CREEP_SKIP=...   programs left out of that (default: Guards, which
#                         grows by design with every guard case added; it
#                         still has the slack against its master). Growth a
#                         size-ok pull request was let through with, such as
#                         Blink's atomic and ordering tests (#222), needs no
#                         entry here: it is allowed for (below).
set -euo pipefail
cd "$(dirname "$0")/.."

target=${1:?c64 or r4}
case "$target" in
    c64) dir=bin/c64 ext=prg ;;
    r4) dir=bin/r4 ext=elf ;;
    *) echo "Error: c64 or r4, not $target" >&2; exit 2 ;;
esac

# Master's sizes: those of the master commit this build is based on (CI on
# a pull request builds a merge commit, whose first parent is master; here,
# the merge base with origin/master). A pull request updated just after a
# merge can get here before CI on that master has saved them, so wait while
# it runs. Without them the newest master's are shown, but don't fail the
# check: what master gained since would count as this build's growth (#218
# failed for that), or hide what it lost.
fetch_sizes() { # $1: a jq filter picking one artifact, $2: where to put sizes.txt
    local url
    url=$(gh api "repos/{owner}/{repo}/actions/artifacts?name=sizes-$target&per_page=100" \
            --jq "[.artifacts[] | select(.workflow_run.head_branch == \"master\" and (.expired | not))] | $1 | .archive_download_url // empty" \
            2> /dev/null || true)
    [ -n "$url" ] || return 1
    gh api "$url" 2> /dev/null | python3 -c '
import io, sys, zipfile
z = zipfile.ZipFile(io.BytesIO(sys.stdin.buffer.read()))
sys.stdout.write(z.read("sizes.txt").decode())' > "$2" 2> /dev/null || { rm -f "$2"; return 1; }
}
baseline=${SIZE_BASELINE:-}
nearby=no
if [ -z "$baseline" ] && [ "${SIZE_CHECK:-}" != record ] && command -v gh > /dev/null; then
    baseline=$dir/sizes-master.txt
    rm -f "$baseline"
    if [ -n "${SIZE_BASE:-}" ]; then
        base=$(git rev-parse "$SIZE_BASE")
    elif [ "${GITHUB_EVENT_NAME:-}" = pull_request ]; then
        base=$(git cat-file -p HEAD 2> /dev/null | awk '/^parent / { print $2; exit }')
    else
        base=$(git merge-base HEAD origin/master 2> /dev/null || true)
    fi
    wait=${SIZE_WAIT:-$([ -n "${GITHUB_ACTIONS:-}" ] && echo 1200 || echo 0)}
    waited=0
    found=no
    while [ -n "$base" ]; do
        if fetch_sizes "map(select(.workflow_run.head_sha == \"$base\")) | .[0]" "$baseline"; then
            found=yes
            break
        fi
        running=$(gh api "repos/{owner}/{repo}/actions/runs?head_sha=$base&event=push" \
                    --jq '[.workflow_runs[] | select(.path == ".github/workflows/test.yml" and .status != "completed")] | length' \
                    2> /dev/null || echo 0)
        [ "$running" != 0 ] && [ "$waited" -lt "$wait" ] || break
        [ "$waited" = 0 ] && echo "     sizes ($target): waiting for CI on master at ${base:0:7} to save its sizes"
        sleep 30
        waited=$((waited + 30))
    done
    if [ "$found" = yes ]; then
        echo "     sizes ($target): against master at ${base:0:7}"
    elif fetch_sizes ".[0]" "$baseline"; then
        nearby=yes
        echo "note sizes ($target): no sizes for master at ${base:0:7}; against the newest master's, only reported"
    fi
fi

# And the oldest sizes CI still keeps (the oldest of the last 100 master
# runs, 90 days at most): a program more than SIZE_CREEP bytes bigger than
# there fails too, so growth in steps under the slack, which no single pull
# request is stopped for, stops the one that takes it past SIZE_CREEP.
oldest=
if [ -z "${SIZE_BASELINE:-}" ] && [ "${SIZE_CHECK:-}" != record ] && command -v gh > /dev/null; then
    oldest=$dir/sizes-oldest.txt
    fetch_sizes ".[-1]" "$oldest" || { rm -f "$oldest"; oldest=; }
fi

# Growth a pull request was let through with (size-ok) isn't counted again
# against the ones after it: for each such pull request merged since the
# oldest sizes, what each program grew by in its merge (master's sizes just
# after it against those just before) is added to that program's allowance.
# Only the programs it grew get more room; slow growth in the others still
# counts. When CI on master saved no sizes for the merge or the commit before
# it (a newer merge cancels master's waiting run, so a burst of merges leaves
# gaps), the nearest master sizes after and before it stand in, and the
# growth between them is allowed once, however many size-ok merges share it.
accepted=
if [ -n "$oldest" ]; then
    accepted=$dir/size-ok
    rm -rf "$accepted"
    mkdir -p "$accepted"
    artifacts=$(gh api "repos/{owner}/{repo}/actions/artifacts?name=sizes-$target&per_page=100" \
                  --jq '.artifacts[] | select(.workflow_run.head_branch == "master" and (.expired | not)) | "\(.created_at) \(.workflow_run.head_sha)"' \
                  2> /dev/null || true)
    since=$(tail -1 <<< "$artifacts" | cut -d' ' -f1)
    merges=$(gh pr list --state merged --base master --label size-ok --limit 50 --json number,mergeCommit,mergedAt \
               --jq ".[] | select(.mergedAt > \"$since\") | \"\\(.number) \\(.mergeCommit.oid)\"" 2> /dev/null || true)
    if [ -n "$merges" ]; then
        # Master's commits, newest first, back past the oldest sizes. The list
        # holds the merged branches' commits too, so a busy day adds hundreds:
        # 5 pages lost #222's merge (Blink +6.6 KB) and failed Blink's creep
        # check. Up to 5000 commits; it stops at the oldest sizes' commit.
        commits=$(mktemp)
        for page in $(seq 1 50); do
            shas=$(gh api "repos/{owner}/{repo}/commits?sha=master&per_page=100&page=$page" --jq '.[].sha' 2> /dev/null) || break
            [ -n "$shas" ] || break
            echo "$shas" >> "$commits"
            grep -qx "$(tail -1 <<< "$artifacts" | cut -d' ' -f2)" "$commits" && break
        done
        # For each merge: the nearest commits with sizes at or after it and
        # before it; "-" when there is none.
        pairs=$(python3 - "$commits" <(cut -d' ' -f2 <<< "$artifacts") <(echo "$merges") <<'PY'
import sys
commits = [l.strip() for l in open(sys.argv[1]) if l.strip()]
sized = {l.strip() for l in open(sys.argv[2]) if l.strip()}
for line in open(sys.argv[3]):
    if not line.strip():
        continue
    number, merge = line.split()
    if merge not in commits:
        print(number, "-", "-")
        continue
    i = commits.index(merge)
    after = next((c for c in reversed(commits[: i + 1]) if c in sized), "-")
    before = next((c for c in commits[i + 1 :] if c in sized), "-")
    print(number, before, after)
PY
)
        rm -f "$commits"
        while read -r number before after; do
            [ -n "$number" ] || continue
            if [ -e "$accepted/$before-$after.after" ]; then
                echo "     sizes ($target): growth in #$number (size-ok) allowed, with the other size-ok merges between the same sizes"
            elif [ "$before" != - ] && [ "$after" != - ] \
                && fetch_sizes "map(select(.workflow_run.head_sha == \"$after\")) | .[0]" "$accepted/$before-$after.after" \
                && fetch_sizes "map(select(.workflow_run.head_sha == \"$before\")) | .[0]" "$accepted/$before-$after.before"; then
                echo "     sizes ($target): growth in #$number (size-ok) allowed, master ${before:0:7} to ${after:0:7}"
            else
                echo "note sizes ($target): no master sizes around #$number (size-ok); its growth still counts"
                rm -f "$accepted/$before-$after.after" "$accepted/$before-$after.before"
            fi
        done <<< "$pairs"
    fi
fi

# The label that lets a pull request grow programs, read now, not from the
# event that started the run.
allowed=no
if [ "${SIZE_CHECK:-}" != record ] && command -v gh > /dev/null; then
    labels=$(gh pr view ${SIZE_PR:-} --json labels --jq '.labels[].name' 2> /dev/null || true)
    grep -qx size-ok <<< "$labels" && allowed=yes
fi

python3 - "$target" "$dir" "$ext" "${baseline:-}" "${SIZE_CHECK:-check}" "${SIZE_SLACK:-256}" "$allowed" "$oldest" "${SIZE_CREEP:-2048}" "${SIZE_CREEP_SKIP-Guards}" "$nearby" "${accepted:-}" <<'PY'
import os, struct, sys

target, folder, ext, baseline, mode, slack, allowed, oldest, creep, creep_skip, nearby, accepted = sys.argv[1:13]
slack, creep = int(slack), int(creep)

def elf_sizes(path):
    # flash and RAM as llvm-size's default (Berkeley) totals give them:
    # text = allocated, not writable; data = allocated, writable, with
    # contents; bss = allocated, without (NOBITS). Flash holds text + data,
    # RAM before the heap is data + bss. 32-bit little-endian ELF.
    with open(path, "rb") as f:
        elf = f.read()
    shoff, = struct.unpack_from("<I", elf, 0x20)
    shentsize, shnum = struct.unpack_from("<HH", elf, 0x2E)
    text = data = bss = 0
    for i in range(shnum):
        _, kind, flags, _, _, size = struct.unpack_from("<IIIIII", elf, shoff + i * shentsize)
        if not flags & 2:   # SHF_ALLOC
            continue
        if kind == 8:       # SHT_NOBITS
            bss += size
        elif flags & 1:     # SHF_WRITE
            data += size
        else:
            text += size
    return [text + data, data + bss]

def measure(name):
    path = os.path.join(folder, f"{name}.{ext}")
    return [os.path.getsize(path)] if target == "c64" else elf_sizes(path)

built = sorted(f[: -len(ext) - 1] for f in os.listdir(folder) if f.endswith("." + ext))
now = {name: measure(name) for name in built}

mine = os.path.join(folder, "sizes.txt")
with open(mine, "w") as f:
    for name in built:
        f.write(" ".join([name] + [str(n) for n in now[name]]) + "\n")
if mode == "record":
    print(f"ok   sizes ({target}): {len(built)} programs written to {mine}")
    sys.exit(0)
def load(path):
    sizes = {}
    for line in open(path):
        parts = line.split()
        if parts:
            sizes[parts[0]] = [int(n) for n in parts[1:]]
    return sizes

what = ["bytes"] if target == "c64" else ["flash bytes", "RAM bytes"]
word = "note" if allowed == "yes" else "FAIL"
grew = False
checked = False

if baseline and os.path.exists(baseline):
    checked = True
    recorded = load(baseline)
    for name in built:
        if name not in recorded:
            print(f"note size of {name} ({target}): new, {' '.join(map(str, now[name]))}")
            continue
        for label, was, size in zip(what, recorded[name], now[name]):
            if size > was + slack and nearby == "yes":
                print(f"note size of {name} ({target}): {size} {label}, {size - was} more than on the newest master ({was})")
            elif size > was + slack:
                print(f"{word} size of {name} ({target}): {size} {label}, {size - was} more than on master ({was})")
                grew = True
            elif size < was - slack:
                print(f"note size of {name} ({target}): {size} {label}, {was - size} fewer than on master ({was})")

if oldest and os.path.exists(oldest):
    checked = True
    then = load(oldest)
    since = "the oldest sizes CI keeps"
    # Plus what each size-ok pull request since grew each program by.
    if accepted and os.path.isdir(accepted):
        raised = False
        for entry in sorted(os.listdir(accepted)):
            if not entry.endswith(".after"):
                continue
            after = load(os.path.join(accepted, entry))
            before = load(os.path.join(accepted, entry[: -len(".after")] + ".before"))
            for name, sizes in after.items():
                if name in then and name in before:
                    grown = [max(0, a - b) for a, b in zip(sizes, before[name])]
                    if any(grown):
                        then[name] = [t + g for t, g in zip(then[name], grown)]
                        raised = True
        if raised:
            since += " plus what size-ok pull requests grew it by"
    for name in built:
        if name in creep_skip.split():
            continue
        for label, was, size in zip(what, then.get(name, []), now[name]):
            if size > was + creep:
                print(f"{word} size of {name} ({target}): {size} {label}, {size - was} more than in {since} ({was}), over the {creep} allowed")
                grew = True

if not checked:
    print(f"note sizes ({target}): master's sizes not found (gh, network, or no run on master yet); not checked")
elif grew and allowed == "yes":
    print(f"ok   sizes ({target}): growth allowed by the pull request's size-ok label")
elif grew:
    print(f"       If the growth is worth it, say why in the pull request and give it the label size-ok.")
    sys.exit(1)
elif nearby == "yes":
    print(f"ok   sizes ({target}): {len(built)} programs within {creep} bytes of the oldest sizes; not checked against their master")
else:
    print(f"ok   sizes ({target}): {len(built)} programs within {slack} bytes of master and {creep} of the oldest sizes")
PY
