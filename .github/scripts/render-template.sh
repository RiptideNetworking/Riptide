#!/usr/bin/env bash
# Prints a template with each {{NAME}} placeholder replaced by the NAME environment variable
# Output always uses LF line endings, regardless of the template's
# Usage: render-template.sh <template file>
set -euo pipefail

template="${1:?Usage: render-template.sh <template file>}"

# Values are substituted literally, so commit messages containing characters like & or \ are safe
awk '
    {
        sub(/\r$/, "")
        line = $0
        out = ""
        while (match(line, /[{][{][A-Z_]+[}][}]/)) {
            name = substr(line, RSTART + 2, RLENGTH - 4)
            if (!(name in ENVIRON)) {
                print "Template value not set: " name > "/dev/stderr"
                exit 1
            }
            out = out substr(line, 1, RSTART - 1) ENVIRON[name]
            line = substr(line, RSTART + RLENGTH)
        }
        print out line
    }
' "$template"
