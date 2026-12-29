# IslandX for Android

The island on the phone, linked with IslandX on the PC (Windows, Ubuntu and macOS). What you copy on the PC is on the
phone's clipboard at once; what you copy on the phone goes to the PC with one tap on the island.

## Use

1. On the PC: IslandX Settings > Phone > **Pair a phone** (this also turns the link on). Or type *pair* in the
   dashboard's Search, or run `islandx phone.pair` on Ubuntu.
2. On the phone: open IslandX, allow it over other apps (and its notification), and pick the PC in the list.
   If the list stays empty, type the address that the PC's Settings > Phone shows (`192.168.1.20:47811`).
3. Both screens show a six-digit code. Pair on both only if the codes match: a different code means another
   device may be listening in.

Then:

- **PC to phone:** copy on the PC, and it is on the phone's clipboard. The island says "From <PC>".
- **Phone to PC:** copy on the phone, then tap the island. Share > IslandX and the **Send to PC** tile in
  Quick Settings do the same. Android (10 and later) lets an app read the clipboard only while it is in front,
  so this can't happen by itself: the tap brings a see-through screen forward for an instant to read it.
- The dot on the island is lit while the PC is linked. A long press opens the app.
- The phone finds the PC again by itself after the network changes, a restart of either side, or the phone
  starting up.

## How it works

- The PC announces itself on the local network (mDNS, `_islandx._tcp`, with its id) and listens on port 47811,
  only while Settings > Phone is on.
- Pairing: the phone commits to a fresh P-256 key, the PC answers with its own, the phone opens its commitment,
  and both derive the paired key and the code from the shared secret (HKDF-SHA256). Because the phone committed
  first, a device in the middle can't pick keys that make the two codes match.
- Every connection mixes the paired key with a fresh key exchange, and each direction is sealed with
  AES-256-GCM, the frames numbered, so frames can't be read, changed, replayed or reordered.
- The same code is in C# (`IslandX.Core/PhoneLink.cs`, `PhoneLinkServer.cs`) and Kotlin (`Link.kt`, `PcLink.kt`).
  Both test suites check the same fixed values, which were also checked against a separate HKDF and AES-GCM.
- The PC keeps paired phones' keys in `phones.json`, readable by the user only: in `%LOCALAPPDATA%\IslandX` on
  Windows, `~/.local/share/IslandX` on Ubuntu and `~/Library/Application Support/IslandX` on a Mac. The phone keeps the
  PC's in its private storage, out of backups and phone-to-phone transfers.
- Windows' firewall: the installed IslandX brings a rule that lets phones in on that port (see
  [Known limitations](../README.md#known-limitations)).

## Install

Open `IslandX-<version>-android.apk` from the [latest release](../../../releases/latest) on the phone (Android 8 or
later). Android asks you to allow installs from the browser or file manager you opened it with. For a new
version, open its `.apk` the same way: the pairing and settings stay.

A test build from a pull request is signed with another key, so uninstall it before you install a release.

## Build

Needs the Android SDK (platform 35) and JDK 17:

```bash
./gradlew assembleDebug     # app/build/outputs/apk/debug/app-debug.apk
./gradlew testDebugUnitTest lintDebug
```

`PcLinkTest` also runs the phone's code against the PC's own, when a PC test host listens: set
`ISLANDX_TEST_PORT` and `ISLANDX_TEST_CODE_FILE` (see the test). Install the APK with
`adb install app/build/outputs/apk/debug/app-debug.apk`, or open it on the phone.
