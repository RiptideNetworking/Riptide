# How to Release a New Riptide Update
Releases are mostly automated by two GitHub Actions workflows:
- **Prepare Release** bumps the version number, drafts the release notes, and opens a pull request for you to finish.
- **Publish Release** builds, tags, and publishes everything once that pull request is merged.

Everything that gets published is built by GitHub Actions from a clean checkout of `main`, not from anyone's local copy of the repository. The release notes, GitHub release description, and Discord announcement are drafted from the templates in [Docs/release-templates](Docs/release-templates), and the scripts the workflows run are in [.github/scripts](.github/scripts) so they can also be run locally.

**Make your last source code change *before* proceeding with the following steps!**

## 1. Prepare the Release
1. Go to the [Prepare Release](https://github.com/RiptideNetworking/Riptide/actions/workflows/prepare-release.yml) workflow, click *Run workflow*, ensure `main` is selected, choose which part of the version number to increase (*patch*, *minor*, or *major*), and click *Run workflow*. Follow proper semantic versioning practices: *patch* for backwards compatible fixes, *minor* for backwards compatible additions, and *major* for breaking changes.
2. The workflow opens a `Release v<version here>` pull request with two commits:
    - `Bump version number to <version here>`, which updates `RiptideNetworking.csproj`.
    - `Draft v<version here> release notes`, which drafts the release notes from [the template](Docs/release-templates/release-notes.md), updates the version number in the Unity Package Manager installation instructions, and adds the release notes to the manual's table of contents.

## 2. Finish the Pull Request
1. Rewrite the drafted release notes in `Docs/manual/updates/release-notes/v<version here>.md`. The workflow lists every commit since the last release under *Additions*, *Changes*, or *Fixes* based on its first word, so move anything that's in the wrong section, merge related commits into one entry, drop anything users don't need to know about, and remove empty sections. The notes should use proper grammar & punctuation, be human readable, and link to any relevant issues or pull requests. [v2.1.0's release notes](Docs/manual/updates/release-notes/v2.1.0.md) are a good example.
2. Delete the `DRAFT` comment at the top of the release notes. The Publish Release workflow refuses to run while it's there.
3. If the update adds something the Unity demos should show off, or breaks anything they use, update the demos on this branch too. The `unity-package` branch already contains the update's code, so you can test against it by changing the end of the Riptide git URL in a demo's `Packages/manifest.json` from the version number to `#unity-package`. You don't need to change the URL back, as Publish Release points every demo at the new version.
4. Push your changes and make sure the docs build check passes (or [build the docs locally](Docs/manual/guides/build-docs.md) to see how they look).
5. Merge the pull request with a merge commit. This triggers the *Update Unity Package* workflow, which also updates the version number in the Unity package's `package.json`.

## 3. Publish the Release
1. Go to the [Publish Release](https://github.com/RiptideNetworking/Riptide/actions/workflows/publish-release.yml) workflow, click *Run workflow*, and ensure `main` is selected.
2. *Dry run* is enabled by default. A dry run checks that the release is ready, runs the tests, builds the release files, builds the docs, and shows what the demo update, GitHub release description, and Discord announcement will look like (in the run's summary), but it doesn't push or publish anything. Do one if you want to check everything first.
3. Run it again with *Dry run* disabled, which will:
    1. Check that the release is ready and hasn't been published already, then run the tests.
    2. Build the `.dll`, `.xml`, and `.nupkg` files and attest their provenance.
    3. Update the `unity-package` branch and tag it `<version here>` (without a `v`).
    4. Point the Unity demos at the new package version, commit that to `main` as `Update demos to v<version here>`, and tag it `v<version here>`.
    5. Build and deploy the docs site.
    6. Create a draft GitHub release for the `v<version here>` tag, with the `.dll` and `.xml` files attached.
    7. Wait for approval, then publish the package to NuGet.
4. **IMPORTANT:** Once a package version is published to NuGet it *cannot* be modified anymore. In the worst case (like if you accidentally include sensitive info) it can be unlisted, but you will *not* be able to publish the package with that same version number again. Everything before this step can still be undone, so your last chance to fix a problem with the release under this version number is before approving it!
5. To approve, open the workflow run, click *Review deployments*, check `release`, and click *Approve and deploy*.

Don't push to `main` while the workflow is running, as the demos job refuses to push if `main` has moved since the run started. If a job fails for any other reason, fix the cause and click *Re-run failed jobs*. *Re-run all jobs* won't work, because the first job refuses to run once the version's tags exist.

## 4. Publish the GitHub Release
1. Go to the [releases page](https://github.com/RiptideNetworking/Riptide/releases) and edit the draft release.
2. Replace the TODO with a short summary of the main additions, changes, and fixes.
3. Click *Publish release*.

## 5. Announce the Update
1. Open the Publish Release run's summary and copy the Discord announcement from the *Build release files* section.
2. In the Discord server's `riptide-updates` channel, paste the announcement, replace its TODO with a brief description of the release, and make sure it tags the `Riptide Updates` role.
3. Send the message.
4. Publish the message so any servers that are subscribed to the channel see it too.
