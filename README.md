# BakaSync

BakaSync is a native macOS menu-bar and window application that signs in to a
Bakaláři school server, caches the timetable and the signed-in user's events in
SQLite, and optionally mirrors lessons into an EventKit calendar.

It is written entirely in C# on .NET 11 using the `net11.0-macos` target and the
AppKit/EventKit bindings from the `macos` workload. There is no Swift,
Objective-C, Kotlin, Java, Mac Catalyst, or .NET MAUI code.

## Requirements

- macOS 14 or later (required for full EventKit calendar access).
- .NET SDK 11 with the `macos` workload:

  ```sh
  dotnet --version
  dotnet workload install macos
  ```

- Xcode with the macOS SDK selected through `xcode-select` for a full native
  application build, code signing, and running the app:

  ```sh
  xcode-select -p
  # /Applications/Xcode.app/Contents/Developer
  ```

The C# source can be compile-checked without Xcode, but the final `.app`
bundle and native linking require Xcode.

## Build and test

Build the whole solution (requires Xcode):

```sh
dotnet build BakaSync.slnx
```

Compile only the C# of the macOS host (works with Command Line Tools only):

```sh
dotnet build src/BakaSync.MacOS/BakaSync.MacOS.csproj -t:Compile
```

Run the portable test suite (no Xcode needed):

```sh
dotnet test tests/BakaSync.Core.Tests/BakaSync.Core.Tests.csproj
```

Launch a built app bundle:

```sh
open src/BakaSync.MacOS/bin/Debug/net11.0-macos/osx-arm64/BakaSync.app
```

Use `osx-x64` instead of `osx-arm64` on an Intel Mac. The exact bundle name and
runtime folder are produced by the macOS SDK.

## CI build without local Xcode

`.github/workflows/build-macos.yml` builds the native application on GitHub's
`xcode-27` macOS runner, where the Xcode version required by the .NET 11 macOS
workload is preinstalled. It:

- runs the portable test suite on Ubuntu;
- installs the .NET 11 macOS workload;
- selects and verifies Xcode 27.2 on the runner;
- builds the solution and publishes `osx-arm64` and `osx-x64` app bundles with
  ad-hoc signing;
- uploads them as the `BakaSync-macos` workflow artifact;
- on pushes to `main` (and manual runs from `main`), updates the public
  **Nightly** pre-release with both zip files and a `SHA256SUMS.txt`.

Run it from **Actions → Build macOS app → Run workflow**, or push to `main` or
open a pull request. Download the artifact and unzip the bundle. The artifact is
ad-hoc signed and not notarized, so Gatekeeper may require a right-click **Open**
or this on first launch:

```sh
xattr -dr com.apple.quarantine BakaSync.app
```

### Nightly pre-release

Every push to `main` refreshes the **Nightly** pre-release (tag `nightly`) with
the latest builds, so the downloads are public and need no GitHub login. The
file names are stable, so these links always point at the newest build:

- `https://github.com/acopier/BakaSync/releases/download/nightly/BakaSync-osx-arm64.zip`
- `https://github.com/acopier/BakaSync/releases/download/nightly/BakaSync-osx-x64.zip`

The `nightly` tag is force-moved to the built commit each time, and the release
notes show which commit and run produced the files. It is marked as a
pre-release, so it is never shown as the repository's latest release. Stable
releases can still be cut separately under their own `vX.Y` tags.

## Using the app

1. On first launch, enter the school's Bakaláři base URL, username, and password.
   The URL may be pasted from the browser, including a trailing `/login`.
2. The full current school year (September 1 through June 30) is downloaded and
   cached. Permanent timetable lessons are shown for ordinary school weeks, while
   any actual-timetable day completely replaces the permanent day as an exception.
   `GET /api/3/events/my` is fetched for the school-year range and shown in
   **Today** and **Week** alongside lessons. The cache remains readable offline.
3. In **Settings**, enable calendar synchronization, request Calendar access
   explicitly, and choose a writable destination calendar.
4. Use the menu-bar icon for **Open BakaSync**, **Sync Now**, **Calendar
   Status…**, **Settings…**, and **Quit**.
5. Closing the main window hides it; the app stays in the Dock and menu bar.
   Quit from the menu bar or with ⌘Q.

Synchronization runs on launch when the cache is stale, when the app becomes
active, on demand, and in the background through
`NSBackgroundActivityScheduler`. The shared sync engine serializes runs, so
foreground and background work cannot overlap.

## Calendar behavior

- Calendar access is only requested after the user chooses **Request Access…**.
- BakaSync creates, updates, and deletes only events it owns. Ownership is
  recorded by a `BakaSyncId: {mappingKey}` marker in the event notes and in the
  local `calendar_mappings` table.
- Mapping keys have the form `bakasync:v1:{accountId}:{lessonKey}`.
- **My Events** can be shown next to lessons in Today/Week and, optionally,
  copied into the managed calendar. The “Sync My Events to Calendar” setting is
  off by default to avoid duplicate schedule entries.
- **Class absences** are derived from `ChangeType=Canceled` and class day types.
  Full-day absence can be shown as “No learning”; partial absence is shown with
  the canceled period range. Both behaviors and optional managed-calendar
  markers are configurable in Settings.
- When calendar mirroring is disabled for My Events, an event that also appears
  in the timetable cannot produce a duplicate calendar entry.
- **Rebuild Calendar** removes only managed events and recreates them from the
  cached timetable. If an event cannot be removed, its mapping is retained so
  the next reconciliation updates it rather than creating a duplicate.
- Signing out always removes tokens, cached lessons, sync history, and calendar
  mappings. The confirmation dialog also offers to remove the managed calendar
  events.

## Architecture

```text
BakaSync.slnx
├── src/BakaSync.Core            net11.0, portable domain and use-cases
│   ├── Abstractions             platform and persistence contracts
│   ├── Api                      Bakaláři request/response models
│   ├── App                      AppSession UI/background facade
│   ├── Models                   accounts, lessons, school events, sync, settings
│   ├── Presentation             timetable and event text formatting
│   ├── Sync                     auth session, normalization, reconciliation
│   └── Validation               school URL and account identifiers
├── src/BakaSync.Infrastructure  net11.0, HTTP client and SQLite stores
├── src/BakaSync.MacOS           net11.0-macos, AppKit host and adapters
│   ├── Platform/Background      NSBackgroundActivityScheduler adapter
│   ├── Platform/Calendar        EventKit adapter
│   ├── Platform/Presence        NSStatusItem menu-bar adapter
│   ├── Platform/Security        Keychain token store
│   ├── Platform/Logging         local file logger
│   └── Views, *ViewController   programmatic AppKit UI
└── tests/BakaSync.Core.Tests    net11.0, xUnit
```

`BakaSync.Core` and `BakaSync.Infrastructure` have no AppKit or macOS
dependency. A future Windows or Linux front end can reuse `AppSession`,
`TimetableSyncService`, `CalendarReconciler`, and the persistence contracts by
supplying platform implementations of `ICalendarService`,
`IBackgroundSyncScheduler`, `IApplicationPresence`, and `ITokenStore`.

### Authentication

- `BakalariSession` refreshes access tokens before expiry and retries one
  request after a successful refresh.
- Passwords are never written to disk or logs.
- Tokens are stored as one generic-password item in the login Keychain under
  service `io.github.acopier.bakasync.app.tokens`; only the app can access it.
- An invalid refresh token clears authentication and surfaces an
  authentication-failure result.

### Storage and diagnostics

- Database: `~/Library/Application Support/BakaSync/bakasync.db`
- Log: `~/Library/Logs/BakaSync/bakasync.log` (rotated at 4 MB)

Because the app is sandboxed, the actual files live under the equivalent paths
inside `~/Library/Containers/io.github.acopier.bakasync.app/Data/`. The Settings view shows the
resolved paths for the running build.
- Keychain service: `io.github.acopier.bakasync.app.tokens`
- Background activity identifier: `io.github.acopier.bakasync.timetable.refresh`

The log deliberately contains no passwords, tokens, authorization headers,
calendar contents, or full API payloads.

## Permissions

- **Calendars** (`NSCalendarsFullAccessUsageDescription`): requested only from
  Settings, used to manage BakaSync-owned events in the selected calendar.
- **Network client** (sandbox entitlement): talks directly to the configured
  school server.
- **App Sandbox**: enabled, with only the network and calendar entitlements.

If access is denied, enable BakaSync under **System Settings → Privacy &
Security → Calendars** and reopen Settings.

## Known limitations

- A full build, code signing, and runtime validation require Xcode. The local
  development environment has only Command Line Tools installed, so the native
  bundle has not been produced or launched locally; use the macOS GitHub Actions
  workflow above to build and download it. The C# host compiles locally with zero
  warnings through `-t:Compile`.
- CI artifacts are ad-hoc signed for local testing and are not notarized.
  Distributing them requires a Developer ID certificate, hardened runtime, and
  notarization.
- `NSBackgroundActivityScheduler` is best effort; macOS decides when background
  work actually runs. The app also checks freshness on launch, activation, and
  manual sync.
- The app manages a single active account at a time.
- EventKit event identifiers are stored after each save. If a calendar account
  is rebuilt externally and EventKit can no longer resolve an identifier, the
  next reconciliation creates a replacement event and updates the mapping.
- There is no login-item registration, installer, app icon, notarization, or
  localization yet. Add a signing identity and provisioning configuration
  before distributing a signed build.
