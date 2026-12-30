# Release Templates

Templates used by the release workflows (see `UPDATING.md`). Docfx doesn't build this folder, so these never show up on the docs site.

- `release-notes.md`: the starting point for each version's release notes, filled in by the Prepare Release workflow.
- `github-release.md`: the GitHub release description, filled in by the Publish Release workflow.
- `discord-announcement.md`: the Discord announcement, which the Publish Release workflow shows in its run summary.

Each `{{NAME}}` placeholder is replaced when the template is filled in.
