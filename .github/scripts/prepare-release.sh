#!/usr/bin/env bash
# Bumps the version number and drafts the release notes for a new release, committing each step
# Also writes the new version to $GITHUB_OUTPUT when set
# Usage: prepare-release.sh <major|minor|patch>
set -euo pipefail

bump="${1:?Usage: prepare-release.sh <major|minor|patch>}"

fail() {
    echo "$1" >&2
    exit 1
}

cd "$(git rev-parse --show-toplevel)"
csproj=RiptideNetworking/RiptideNetworking/RiptideNetworking.csproj
installation=Docs/manual/overview/installation.md
toc=Docs/manual/toc.yml

previous_version="$(bash .github/scripts/get-version.sh)"
[[ "$previous_version" =~ ^([0-9]+)\.([0-9]+)\.([0-9]+)$ ]] \
    || fail "The current version ($previous_version) must be in the form <major>.<minor>.<patch>"
major="${BASH_REMATCH[1]}"
minor="${BASH_REMATCH[2]}"
patch="${BASH_REMATCH[3]}"
case "$bump" in
    major) version="$((major + 1)).0.0" ;;
    minor) version="$major.$((minor + 1)).0" ;;
    patch) version="$major.$minor.$((patch + 1))" ;;
    *) fail "Bump must be major, minor, or patch, not '$bump'" ;;
esac
notes="Docs/manual/updates/release-notes/v$version.md"

git rev-parse -q --verify "refs/tags/v$previous_version" > /dev/null \
    || fail "Tag v$previous_version not found. Fetch the repository's tags and try again"
[ ! -e "$notes" ] || fail "$notes already exists"
[ -z "$(git status --porcelain --untracked-files=no)" ] || fail "The working tree has uncommitted changes"

# Sort the commits since the last release by their first word so they can be tidied into release notes
additions=""
changes=""
fixes=""
while IFS=' ' read -r sha subject; do
    entry="- $subject ($sha)"
    case "${subject%% *}" in
        Add|Adds|Added) additions+="$entry"$'\n' ;;
        Fix|Fixes|Fixed) fixes+="$entry"$'\n' ;;
        *) changes+="$entry"$'\n' ;;
    esac
done < <(git log --no-merges --reverse --format='%h %s' "v$previous_version..HEAD")

# Bump the version number
sed -i -E \
    -e "s|<VersionPrefix>[^<]*</VersionPrefix>|<VersionPrefix>$version</VersionPrefix>|" \
    -e "s|(release-notes/v)[0-9.]+(\.html)|\1$version\2|" \
    "$csproj"
[ "$(bash .github/scripts/get-version.sh)" = "$version" ] || fail "Failed to update the version in $csproj"
git add "$csproj"
git commit -q -m "Bump version number to $version"

# Point the Unity Package Manager install instructions at the new version
sed -i -E "/Packages\/Core#[0-9]/ s/[0-9]+\.[0-9]+\.[0-9]+/$version/g" "$installation"
[ "$(grep -oF "$version" "$installation" | wc -l)" -eq 3 ] \
    || fail "Expected 3 version numbers in $installation's install instructions, check the file manually"

# Draft the release notes. The rest of the docs use CRLF line endings
VERSION="$version" \
PREVIOUS_VERSION="$previous_version" \
ADDITIONS="${additions%$'\n'}" \
CHANGES="${changes%$'\n'}" \
FIXES="${fixes%$'\n'}" \
    bash .github/scripts/render-template.sh Docs/release-templates/release-notes.md | sed 's/$/\r/' > "$notes"

# Add the release notes to the table of contents, right after the previous version's
awk -v version="$version" '
    { lines[NR] = $0 }
    /href: updates\/release-notes\/v/ { last = NR }
    END {
        if (!last || lines[last - 1] !~ /- name: v/) {
            print "Could not find the release notes entries in the table of contents" > "/dev/stderr"
            exit 1
        }
        for (i = 1; i <= NR; i++) {
            print lines[i]
            if (i == last) {
                # Copying the previous entry keeps its indentation and line endings
                for (j = last - 1; j <= last; j++) {
                    entry = lines[j]
                    sub(/v[0-9]+\.[0-9]+\.[0-9]+/, "v" version, entry)
                    print entry
                }
            }
        }
    }
' "$toc" > "$toc.tmp"
mv "$toc.tmp" "$toc"

git add "$installation" "$toc" "$notes"
git commit -q -m "Draft v$version release notes"

echo "Prepared v$version (previous version: v$previous_version)"
if [ -n "${GITHUB_OUTPUT:-}" ]; then
    echo "version=$version" >> "$GITHUB_OUTPUT"
fi
