# Releasing ZeepSDK

Releases come from one workflow: **Actions → release → Run workflow**. Pick:

- **bump**: `patch`, `minor` or `major`, applied to the latest stable tag
- **stage**: `stable`, or `alpha` / `beta` / `rc` for a pre-release

The workflow works out the version from the git tags, builds and tests it, tags it, creates the GitHub release with generated release notes, and publishes everywhere. Don't create tags or releases by hand.

| Latest tags | bump + stage | Result |
|---|---|---|
| `2.7.6` | patch + stable | `2.7.7` |
| `2.7.6` | minor + beta | `2.8.0-beta.1` |
| `2.7.6`, `2.8.0-beta.1` | minor + beta | `2.8.0-beta.2` |
| `2.7.6`, `2.8.0-beta.2` | minor + stable | `2.8.0` |

Stable releases must run from `main`. Pre-releases can run from any branch, which you pick under *Use workflow from*.

## Where things go

| | Stable | Pre-release (alpha / beta / rc) |
|---|---|---|
| GitHub release | latest release, zip attached | pre-release, zip attached |
| mod.io | uploaded, notes as changelog | skipped |
| NuGet | stable version | prerelease version (e.g. `2.8.0-beta.1`) |
| Docs | site root | [`/beta/`](https://donderjoekel.github.io/ZeepSDK/beta/) |
| `main` | gets a `chore: release X.Y.Z` commit | unchanged (version commit only reachable through the tag) |

Release notes are GitHub's generated notes since the previous tag: the last stable for a stable release, or the newest pre-release of the same version for a pre-release. Edit the GitHub release afterwards if you want to polish them; mod.io keeps the generated version.

## Versions

Git tags decide the next version, and each release writes it into `<Version>` in `ZeepSDK/ZeepSDK.csproj`. Don't edit `<Version>` by hand; the `version-check` workflow rejects PRs that do.

BepInEx needs a numeric version, so pre-releases get a fourth number in the DLL: alpha → `.1xx`, beta → `.2xx`, rc → `.3xx`, where `xx` is the iteration. `2.8.0-beta.2` is `2.8.0.202` in the mod and `2.8.0-beta.2` on NuGet.

## Retrying a failed step

If something fails after the tag was pushed:

- **NuGet**: run **Publish NuGet Package** by hand with the tag (e.g. `2.8.0`). Pushes skip versions that already exist.
- **Docs**: run **Publish DocFX** by hand from the tag, with **prerelease** and the version set for a pre-release.
- **mod.io**: re-run the failed `modio` job from the release run.

If it fails before the tag was pushed, nothing was published; fix the cause and run the release again.

## Workflows

| Workflow | File | Trigger |
|---|---|---|
| release | `.github/workflows/release.yml` | manual |
| Publish NuGet Package | `.github/workflows/publish-nuget.yml` | called by release, manual retry |
| Publish DocFX | `.github/workflows/publish-docs.yml` | called by release, manual |
| version-check | `.github/workflows/version-check.yml` | pull requests |

## Verification checklist

After a pre-release:

- [ ] NuGet lists the prerelease, and `dotnet add package ZeepSDK` still resolves the latest stable
- [ ] mod.io was not updated
- [ ] Beta docs are live under `/beta/`, stable docs unchanged
- [ ] The zip is attached to the GitHub pre-release

After a stable release:

- [ ] NuGet lists the new stable version
- [ ] mod.io received the new build
- [ ] Stable docs were updated at the site root
- [ ] `main` has the `chore: release` commit
