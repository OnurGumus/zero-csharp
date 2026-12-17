#!/usr/bin/env bash
# Stage only source files. Never copy a local database, build output or node_modules.
set -euo pipefail
cd "$(dirname "$0")/../.."
version=$1
templates=sdk/ZeroCSharp.Templates
sample=web/TodoMvc
stage=$templates/obj/todo
rm -rf "$stage"
# The documentation quotes these sources by "// docs:<name>" lines
# (scripts/check-doc-snippets.py). A generated project has no use for them.
copy_source() { sed -E '/^[[:space:]]*\/\/ docs:[a-z0-9-]+[[:space:]]*$/d' "$1"; }
for ext in cs fs; do
    src=$sample
    dest=$stage/zerotodo
    if [[ $ext == fs ]]; then src=$src/FSharp; dest=$dest-fs; fi
    mkdir -p "$dest"/{Client/wwwroot,Server,Reference,.config,.vscode}
    cp "$sample"/{Directory.Build.props,Client.targets,package.json,package-lock.json,test.mjs,run.sh} "$dest/"
    cp "$sample/.gitignore" "$dest/gitignore"
    cp "$sample"/Client/app.js "$dest/Client/"
    cp "$sample"/Client/wwwroot/{app.css,index.html} "$dest/Client/wwwroot/"
    copy_source "$src/Rules.$ext" > "$dest/Rules.$ext"
    for file in "$src"/Client/*."$ext"; do
        copy_source "$file" > "$dest/Client/${file##*/}"
    done
    # Keep both hosts' preprocessor branches in the generated project.
    { echo '//-:cnd:noEmit'; copy_source "$src/Server/Program.$ext"; echo '//+:cnd:noEmit'; } > "$dest/Server/Program.$ext"
    cp scripts/prove/.config/dotnet-tools.json "$dest/.config/"
    # Standalone projects use the packaged SDK and the local tool manifest.
    sed '/^if \[\[ -f Worktree.targets/,/^fi$/d; /^if \[\[ \$# -gt 0 /,$d' "$sample/prove.sh" > "$dest/prove.sh"
    for project in "Server.${ext}proj" "Client/TodoMvc.${ext}proj"; do
        sed -E -e "s|Version=\"[0-9.]+\"|Version=\"$version\"|" \
            -e "s@^  <Import .*TodoRoot.*(Worktree.targets|Sdk.targets).*@  <Import Project=\"Sdk.targets\" Sdk=\"ZeroCSharp.Sdk\" Version=\"$version\" />@" \
            "$src/$project" > "$dest/$project"
    done
    sed '/NoAlloc.cs/d' "$src/Reference/Reference.${ext}proj" > "$dest/Reference/Reference.${ext}proj"
    if [[ $ext == cs ]]; then cp lib/NoAlloc.cs "$dest/Reference/"; fi
    cp "$templates/vscode/zero_lldb.py" "$src"/.vscode/{settings,tasks,extensions}.json "$dest/.vscode/"
    sed -E 's|(\.\./)+sdk/ZeroCSharp.Templates/vscode/|.vscode/|g' "$src/.vscode/launch.json" > "$dest/.vscode/launch.json"
    cp "$templates/todo-readme.md" "$dest/README.md"
done
