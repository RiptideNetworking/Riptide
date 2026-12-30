#!/usr/bin/env bash
# Checks that the current version is ready to be published and hasn't been already
# Prints the version and the previous release's version, also writing them to $GITHUB_OUTPUT when set
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
version="$(bash .github/scripts/get-version.sh)"
notes="Docs/manual/updates/release-notes/v$version.md"
problems=()

previous_version="$(git tag --list 'v*' --sort=-v:refname | grep -v -x "v$version" | sed -n 1p || true)"
previous_version="${previous_version#v}"
[ -n "$previous_version" ] || problems+=("No previous release tag found. Fetch the repository's tags and try again")

git rev-parse -q --verify "refs/tags/v$version" > /dev/null && problems+=("Tag v$version already exists")
git rev-parse -q --verify "refs/tags/$version" > /dev/null && problems+=("Tag $version already exists")

grep -qF "release-notes/v$version.html" RiptideNetworking/RiptideNetworking/RiptideNetworking.csproj \
    || problems+=("PackageReleaseNotes in RiptideNetworking.csproj doesn't link to the v$version release notes")
grep -qF "Packages/Core#$version\`" Docs/manual/overview/installation.md \
    || problems+=("installation.md doesn't use v$version in its Unity Package Manager instructions")
grep -qF "updates/release-notes/v$version.md" Docs/manual/toc.yml \
    || problems+=("The v$version release notes aren't in Docs/manual/toc.yml")
if [ ! -f "$notes" ]; then
    problems+=("$notes doesn't exist")
elif grep -qF "<!-- DRAFT:" "$notes"; then
    problems+=("$notes is still a draft. Tidy it up and delete its DRAFT comment")
fi

# Versions can never be republished to NuGet, so check for this before anything else is released
if ! nuget_versions="$(curl -fsS https://api.nuget.org/v3-flatcontainer/riptidenetworking.riptide/index.json)"; then
    problems+=("Couldn't check which versions have been published to NuGet")
elif grep -qF "\"$version\"" <<< "$nuget_versions"; then
    problems+=("v$version has already been published to NuGet")
fi

if [ "${#problems[@]}" -gt 0 ]; then
    printf 'v%s is not ready to publish:\n' "$version" >&2
    printf -- '- %s\n' "${problems[@]}" >&2
    exit 1
fi

echo "Ready to publish v$version (previous version: v$previous_version)"
if [ -n "${GITHUB_OUTPUT:-}" ]; then
    echo "version=$version" >> "$GITHUB_OUTPUT"
    echo "previous-version=$previous_version" >> "$GITHUB_OUTPUT"
fi
