#!/usr/bin/env bash
# Points every Unity demo project at a released version of the Unity package
# Usage: update-demos.sh <version> <unity-package commit SHA the version's tag points to>
set -euo pipefail

version="${1:?Usage: update-demos.sh <version> <package commit>}"
commit="${2:?Usage: update-demos.sh <version> <package commit>}"

fail() {
    echo "$1" >&2
    exit 1
}

[[ "$commit" =~ ^[0-9a-f]{40}$ ]] || fail "'$commit' is not a full commit SHA"

cd "$(git rev-parse --show-toplevel)"
mapfile -t manifests < <(git ls-files -- 'Demos/Unity/*/Packages/manifest.json')
[ "${#manifests[@]}" -gt 0 ] || fail "No Unity demo projects found"

for manifest in "${manifests[@]}"; do
    lock="$(dirname "$manifest")/packages-lock.json"

    # Replaces whichever version, branch, or commit the git URL currently ends with
    sed -i -E "s|(Riptide\.git\?path=/Packages/Core#)[^\"]*|\1$version|" "$manifest" "$lock"

    # Unity records the commit it resolved the git URL to in the lock file
    awk -v commit="$commit" '
        /"net\.tomweiland\.riptide": [{]/ { inside = 1 }
        inside && /"hash":/ { sub(/"hash": "[^"]*"/, "\"hash\": \"" commit "\""); inside = 0 }
        { print }
    ' "$lock" > "$lock.tmp"
    mv "$lock.tmp" "$lock"

    url="Packages/Core#$version\""
    grep -qF "$url" "$manifest" && grep -qF "$url" "$lock" && grep -qF "\"hash\": \"$commit\"" "$lock" \
        || fail "Failed to update $(dirname "$(dirname "$manifest")"). It must reference Riptide by git URL, not a local path"
    echo "Updated $(dirname "$(dirname "$manifest")")"
done
