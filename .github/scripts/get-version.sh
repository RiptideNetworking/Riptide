#!/usr/bin/env bash
# Prints the library's version number, as set in its project file
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
version="$(sed -n 's|.*<VersionPrefix>\([^<]*\)</VersionPrefix>.*|\1|p' RiptideNetworking/RiptideNetworking/RiptideNetworking.csproj)"
if [ -z "$version" ]; then
    echo "Could not find the VersionPrefix in RiptideNetworking.csproj" >&2
    exit 1
fi
echo "$version"
