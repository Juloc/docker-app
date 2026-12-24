# The catalog and its builder

The catalog (`/data/catalog.json`, read by `CatalogFile`; see `catalog.example.json` and `INSTALL-CONTRACT.md`) lists the apps, their versions by image fingerprint and the `install` block of each app. The app images are built by GitHub Actions and are public on `ghcr.io/juloc/<app>` (owner's decision of 2026-12-11); each app repository holds `store/install.json` (the `install` block) and a release workflow that pushes `ghcr.io/juloc/<app>:<version>` on a tag `v<version>`.

## Versions

`X.Y.Z` (a release) or `X.Y.Z-dev.N` (a pre-release, made by a dev release). A dev version sorts after every older release and before its own release (`0.5.0-dev.9` < `0.5.0`). An install, a reinstall, a take-over and the store's list take the newest version that is not vetoed, not held and may run now, dev versions included (decision 220); an update offers the same one, or a newer one that still waits with its day. The store marks a pre-release in the version column.

## The builder

`scripts/catalog-build` (bash-free: Python 3 standard library only, started with `python3 -I`) reads `catalog/sources.json` (a list of `{id, repo, image}` and, for a system app, `"system": true`) and, for each app:

1. asks `ghcr.io` anonymously (token endpoint, then the tag list) for the tags and keeps only version tags;
2. reads each tag's digest with a HEAD request on the manifest (`Docker-Content-Digest`; for a multi-arch image that is the index's digest, which a pull by digest needs);
3. reads `store/install.json` of each tag from `raw.githubusercontent.com` at `v<version>` (its `image` must equal the sources' `image`). A tag without it (404) predates the store and is skipped with a note; the app's `install` block is the one of the newest tag that has one, and an app with no such tag, or whose image is not public yet (token 401, 403 or 404), is skipped with a note.

It merges with an existing catalog given as the argument: versions are only ever added; everything else (`vetoed`, `may_run_from`, `notes`, apps not in the sources) stays. A version whose digest differs from the catalog, a digest that stands for two versions, a missing digest, or any other error than those 404/403 answers (network, 5xx) is a refusal: the reason on stderr, exit code 1, nothing written. The app's own build (the buttons on the Install page) refuses only the app it concerns, leaves its entry as it was and says so (decision 212); this script still refuses as a whole.

**System apps (decision 106).** An app entry of the catalog may carry `"system": true` (a boolean beside `id`, `versions` and `install`, never inside the install block; absent means false). It marks the apps the machine's own system consists of (`julos`, `docker-app`, `caddy`, `ai`): they are updated through the guarded update, never removed and never reinstalled. The owner sets the mark per app in `catalog/sources.json`; the builder carries it into the app's entry and replaces what the catalog had (a source without it removes the mark). An entry only exists once the app has a tag with `store/install.json`, so the builder invents neither entries nor install blocks for apps that have none yet. The reader accepts the mark on an entry without an `install` block and refuses a value that is not true or false.

```
scripts/catalog-build --out catalog.new.json /data/catalog.json    # merge into a copy
scripts/catalog-build > catalog.json                               # first catalog, to stdout
scripts/catalog-build --selftest out.json                          # fake registry, no network (the unit test runs this and the real parser over the result)
```

## From the result to the machine

After every release: the buttons "Check for new versions" and "Publish catalog" on the Install page (decision 171; a person only, no tool runs it, decision 183) builds the new catalog inside the app, shows what is new, refuses when a version would be lost, keeps `catalog.json.bak-<time>` next to the file and swaps it in. The check changes nothing; once a minute at most. The buttons and the hourly run are quick (decision 215): per app the tag list and only the versions newer than the catalog's newest; the run once a day at the quiet hour looks at every tag and checks that a known version never changed. Of the publisher's own copies the newest ten stay. Each new version is stored with `install_sha256`, the hash of its install block; a later build that reads another block for that version keeps the first and says so in a warning (decision 183). The old way, until the C# build has run live: `scripts/catalog-publish.sh <ssh host>` reads the catalog of the running docker app, builds the new one, shows what is new, refuses when a version would be lost, keeps `/data/catalog.json.bak-<time>` and swaps the file (`--dry-run` changes nothing). By hand, as it does:


Read the diff of `catalog.new.json` against the current file (new versions only), copy it to the machine as `/data/catalog.json` (the file named by `DOCKER_CATALOG`, mode readable by the app) and open the Install page: the app reads the file at every request and says `refused` if the real parser does not accept it. A version is vetoed by hand with `"vetoed": true` on its line; the builder keeps that.

**The store's tile (decision 160).** An app's `store/install.json` may carry `summary` (`{"de"?, "en"?}`, 1 to 120 characters each) and `symbol` (an icon name, `^[a-z][a-z0-9-]{0,31}$`). The builder checks both exactly as `CatalogFile` does (`check_block`); a block with a bad one skips its app with a line, and the selftest covers the good and the bad cases.

**The app pages (decision 216).** Beside the install block `store/install.json` may carry, all optional: `category` (text, 40), `homepage` (https without credentials), `icon` (a path inside the repository), `screenshots` (`[{"src": "path", "caption"?: text}]`, at most 6), `description` and `releaseNotes` (text or `{"de","en"}`, 2000), `features` (at most 12 texts or `{"de","en"}`, 160 each), `labels` (`{"de","en"}`, the name per language beside the block's `label`, 60 each, decision 239). The pictures are read at the version's tag (PNG, WebP or JPEG up to 256 KB; the icon also SVG, which is drawn to a WebP of 256 pixels, decision 217). A wrong field is left out with a warning. The keys are not part of the install block and its pin. The catalog keeps the texts of the newest tag under the app's `store`, and `added_at` / `updated_at` from now on. A docker app before this refuses a block with these keys: update the docker app first. The script leaves the keys out.

**The hub rights (decision 161).** `hub_scopes` is a list of 0 to 8 words (`^[a-z]{2,20}$`, no duplicate), the JulOS hub rights the app declares. `check_block` checks the form exactly as `CatalogFile` does and never the words against a list; an empty list counts as absent.

## Holding and releasing versions

`hold_app_version` {app, versions, reason} holds versions without editing the file: offered nowhere, started by nobody (decision 253). `release_app_version` releases them and asks the person; `release_app_version_by_right` does so without asking while the owner allows it (decision 254). `read_version_marks` shows what runs, what is offered and what waits. Settings → Updates has the two switches (decision 255): with "only after a release" on, a `-dev` version newer than what runs needs a release. The version that runs always counts.
