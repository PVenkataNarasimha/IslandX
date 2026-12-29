#!/bin/bash
# Tests the Android app and builds artifacts/IslandX-<version>-android.apk, signed. Needs JDK 17 or later
# and the Android SDK (ANDROID_HOME), which GitHub's Ubuntu machines have.
#
#   packaging/android/build-apk.sh               signs with the release certificate, the same one as the Windows
#                                                package: SIGNING_CERT_PFX_BASE64 and SIGNING_CERT_PASSWORD
#   packaging/android/build-apk.sh --test-key    signs with a key made for this build alone, to try the app. A phone
#                                                won't install a release over it: uninstall the test build first.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
[ -n "$version" ] || { echo "No <Version> in Directory.Build.props." >&2; exit 1; }
: "${ANDROID_HOME:?Set ANDROID_HOME to the Android SDK.}"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
key="$work/signing.pfx"
if [ "${1:-}" = --test-key ]; then
    export SIGNING_CERT_PASSWORD=only-for-this-build
    keytool -genkeypair -keystore "$key" -storetype PKCS12 -storepass:env SIGNING_CERT_PASSWORD -alias test \
        -keyalg RSA -keysize 2048 -validity 30 -dname "CN=IslandX test build"
else
    if [ -z "${SIGNING_CERT_PFX_BASE64:-}" ] || [ -z "${SIGNING_CERT_PASSWORD:-}" ]; then
        echo "::error::The SIGNING_CERT_PFX_BASE64 or SIGNING_CERT_PASSWORD secret is missing (see RELEASING.md)." >&2
        exit 1
    fi
    (umask 077; printf %s "$SIGNING_CERT_PFX_BASE64" | base64 --decode --ignore-garbage > "$key")
fi

# The build itself never sees the signing secrets.
(cd "$root/IslandX.Android" && env -u SIGNING_CERT_PFX_BASE64 -u SIGNING_CERT_PASSWORD \
    ./gradlew --no-daemon testReleaseUnitTest assembleRelease)

mkdir -p "$root/artifacts"
out="$root/artifacts/IslandX-$version-android.apk"
tools=$(ls -d "$ANDROID_HOME"/build-tools/*/ | sort -V | tail -n 1)
apksigner() { java -jar "${tools}lib/apksigner.jar" "$@"; }
# The v4 signature is a separate file that only adb uses. The key's name isn't needed: the file has just one.
apksigner sign --ks "$key" --ks-type PKCS12 --ks-pass env:SIGNING_CERT_PASSWORD --v4-signing-enabled false \
    --out "$out" "$root/IslandX.Android/app/build/outputs/apk/release/app-release-unsigned.apk"
apksigner verify --print-certs "$out"
echo "$out"
