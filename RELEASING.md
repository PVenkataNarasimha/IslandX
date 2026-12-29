# Releasing IslandX

Installed copies of IslandX update themselves from this repository's **GitHub Releases**.
Publishing a release is all it takes; nobody has to download, clone or reinstall anything.

## How updates reach users

1. IslandX checks `https://api.github.com/repos/<owner>/<repo>/releases` one minute after it
   starts and every 6 hours (Settings > Updates: *Check automatically*), or on *Check for updates*.
2. It picks the highest version above the installed one. The **Stable** channel ignores
   pre-releases; **Preview** includes them. It never installs a lower version.
3. It gets `IslandX-<version>.msix` from the release (never the source-code archive):
   - **Usually, only what changed.** Windows' own deployment (`PackageManager.StagePackageByUriAsync`)
     reads the package's signed block map and downloads just the 64 KB blocks the installed version
     doesn't have, often a few MB instead of the whole package (0.18.1 to 0.19.0: about 5 MB of 68 MB).
     Windows checks every block against the signed map and stages the package without installing it.
     IslandX then installs exactly its own identity at the new version
     (`IslandX_<version>_x64__<publisher id>`), so a package with another name or publisher can't be.
   - **Otherwise the whole file.** If Windows can't do that (an error, a network problem), IslandX
     downloads the whole package and checks the SHA-256 against `IslandX-<version>.msix.sha256` and
     GitHub's own asset digest, and that the package is IslandX, from the same publisher, at that version.
4. It installs it with Windows' MSIX deployment. Windows accepts it only if it is signed by a
   trusted certificate with the installed app's publisher.
   Windows closes IslandX, replaces the package as one step, and IslandX restarts.
   If anything fails, the installed version keeps running.
5. Settings and data are in `%LOCALAPPDATA%\IslandX`, outside the package, so they are kept.

The owner and repository are set in **one place**, `Directory.Build.props`
(`IslandXGitHubOwner`, `IslandXGitHubRepo`).

## One-time setup

### 1. The signing certificate

Releases are signed with the self-signed certificate **`CN=IslandX`** whose friendly name is
*IslandX release signing*. `packaging\build.ps1` creates it in your certificate store the first
time it runs (exportable, valid 10 years). **Keep using the same certificate**: the subject
`CN=IslandX` is the package publisher. If it changed, installed copies could no longer update.
The Android app is signed with it too, and phones are stricter: they compare the key itself, not the
subject, so with a new certificate everyone would have to uninstall the app and pair again.

Export it once for GitHub Actions (PowerShell):

```powershell
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object FriendlyName -eq 'IslandX release signing' | Select-Object -First 1
$password = Read-Host 'Choose a password for the .pfx' -AsSecureString
Export-PfxCertificate -Cert $cert -FilePath "$env:USERPROFILE\IslandX-signing.pfx" -Password $password
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:USERPROFILE\IslandX-signing.pfx")) | Set-Clipboard
```

### 2. GitHub Actions secrets

In the repository: **Settings > Secrets and variables > Actions > New repository secret**:

| Name | Value |
|---|---|
| `SIGNING_CERT_PFX_BASE64` | the base64 text copied above |
| `SIGNING_CERT_PASSWORD` | the password you chose |

Then delete `IslandX-signing.pfx` from your profile folder (the certificate stays in your
certificate store). Never commit a `.pfx` or a password: `.gitignore` excludes `*.pfx`.

### 3. The repository must be public

Installed copies download releases without signing in, so the repository (or at least its
releases) has to be public.

## Publishing a version

1. Make and test your changes.
2. Raise the version in `Directory.Build.props`, for example `<Version>0.17.0</Version>`.
   Use three numbers. Every release must be higher than the last one.
3. Commit and push:
   ```powershell
   git add -A
   git commit -m "IslandX 0.17.0"
   git push
   ```
4. Tag that commit with the same version and push the tag:
   ```powershell
   git tag v0.17.0
   git push origin v0.17.0
   ```
5. The **Release** workflow (`.github/workflows/release.yml`) then:
   - checks that the tag matches the version;
   - builds and runs the tests;
   - packages and signs the app;
   - creates the GitHub Release `v0.17.0` with:
     - `IslandX-0.17.0.msix`: the update package;
     - `IslandX-0.17.0.msix.sha256`: its checksum;
     - `IslandX.cer`: the certificate;
     - `IslandX-0.17.0.zip`: the installer for new users;
   - then builds the Ubuntu app, checks that it installs and starts, and adds
     `islandx_0.17.0_amd64.deb` to the release, a few minutes after the rest. If only this part
     fails, the Windows release is out and complete: use *Re-run failed jobs* on the run's page.
     Ubuntu copies don't install updates themselves: from 0.21.0 on they say when a new version is
     out, and people install the new `.deb` over the old one;
   - and does the same for macOS, with `IslandX-0.17.0-mac-arm64.dmg` and `IslandX-0.17.0-mac-x64.dmg`;
   - and for Android, with `IslandX-0.17.0-android.apk`, signed with the same certificate. It doesn't
     update itself or say when a new version is out: people install the new `.apk` over the old one.

   Notes are generated from the commits. Edit the release on GitHub to write your own: IslandX
   shows them on its Updates page.
6. Installed copies find the update within 6 hours, or at once with *Check for updates*.

**Pre-release:** run the workflow by hand (*Actions > Release > Run workflow*) with an existing
tag and *prerelease* ticked. Only copies on the Preview channel install it.

### Without GitHub Actions

`powershell -ExecutionPolicy Bypass -File packaging\build.ps1` builds and signs the same files
into `artifacts\IslandX-<version>\` with the certificate from your store. Create the release on
GitHub by hand, with tag `v<version>`, and upload the `.msix`, the `.msix.sha256`, `IslandX.cer`
and the `.zip`.

`packaging/android/build-apk.sh` builds the `.apk` (its first lines say what it needs).

## First installation on a new PC

Download `IslandX-<version>.zip` from the latest release, extract it, and run `Install.cmd`.
It trusts `IslandX.cer` (one administrator prompt) and installs IslandX. After that, every
update arrives through IslandX itself.

## Testing an update without publishing

IslandX reads releases from a local test feed when the file `update-test-feed.txt` in
`%LOCALAPPDATA%\IslandX` contains a URL on this PC (`http://127.0.0.1:<port>/...`; any other
address is ignored). The feed must answer like GitHub's release list. Delete the file afterwards.
