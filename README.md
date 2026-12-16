# VR QuickTest

VR QuickTest is a Unity Editor package for fast, deterministic testing of the
currently active scene on an Android standalone VR headset. It builds a temporary
single-scene APK, installs it with ADB, launches the actual Android player, and can
stream the application's device log into Unity.

> VR QuickTest does not eliminate the Android Player build requirement. It automates
> and minimizes that build by temporarily building only the active scene and
> automatically deploying it to the headset.

**Türkçe Özet:** VR QuickTest, Apple Silicon Mac (ve Windows) üzerindeki Unity geliştiricilerinin aktif VR sahnesini tek tıkla Android APK olarak derleyip ADB üzerinden Meta Quest veya Android XR başlığına yüklemesini ve canlı log akışını izlemesini sağlayan Unity Editor paketidir.

```mermaid
flowchart LR
    Scene["Active Unity Scene"] --> Build["Single-Scene Android APK Build"]
    Build --> Deploy["ADB Install & Launch (Meta Quest / Android XR)"]
    Deploy --> Logs["Live Device Logcat Stream in Unity"]
```

## Requirements

- Unity 2021.3 or newer.
- Unity Android Build Support with SDK & NDK Tools and OpenJDK installed.
- Android selected as the active Unity build target.
- XR Plug-in Management and an Android XR provider (normally OpenXR) configured by
  the project.
- A standalone Android headset with Developer Mode and USB debugging enabled.
- macOS is the primary host; the process and path layer also supports Windows.

The package does not silently enable OpenXR, change architecture, switch build
targets, or alter graphics settings. It reports configuration warnings instead.

## Installation

This repository is a Unity Package Manager package. Use one of these approaches:

1. Copy the repository into `Packages/com.vrquicktest.editor` in a Unity project.
2. In Package Manager, choose **Add package from disk** and select `package.json`.
3. Add it as a Git dependency when the repository has been published to Git.

The package is Editor-only and does not add runtime assemblies to the Player.

## Quest setup

1. Enable Developer Mode for the headset.
2. Connect it to the Mac by a data-capable USB cable.
3. Put on the headset and approve the USB debugging prompt. Selecting **Always
   allow from this computer** avoids repeated authorization prompts.
4. Open **Tools > VR QuickTest** and press **Refresh**.

`unauthorized` and `offline` devices remain visible with actionable guidance. If
more than one device is connected, select the intended serial in the window.

## Usage

1. Open and save the scene to test.
2. Make Android the active build target and wait for imports/compilation to finish.
3. Open **Tools > VR QuickTest**.
4. Select the headset and press **Quick Test Active Scene**.
5. Use **Stop** when testing ends.

The primary workflow validates the project, asks before saving dirty scenes,
builds only `SceneManager.GetActiveScene().path`, installs the APK, resolves the
real launcher activity from Android's package manager, launches it, and starts
filtered logcat. It never changes `EditorBuildSettings.scenes`.

Independent **Build Only**, **Install Last Build**, **Launch**, **Stop**, and
cleanup controls are also available. The log panel supports pause, clear, copy,
and save.

## Configuration

- **Development Build** defaults on.
- **Script Debugging** defaults off and requires a development build.
- **Autoconnect Profiler** defaults off.
- **Auto Install**, **Auto Launch**, and **Stream Logcat** default on.
- **Dedicated Application ID** appends `.quicktest` by default. The original
  Android application ID is restored in `Dispose`/`finally` semantics even when
  the build throws.
- **Reuse Verified Build** compares a conservative fingerprint before reusing the
  last APK. Scene dependencies, global scripts, Resources, StreamingAssets,
  package/project settings, Unity version, Android backend/architecture/graphics,
  application ID, and build flags participate. If verification fails, it rebuilds.
- **ADB Override** is optional. Unity's installed Android SDK is preferred, then
  Android SDK environment variables, the current Editor installation, and `PATH`.
- **Cleanup Mode** defaults to explicit cleanup because reliably detecting when a
  human finishes an in-headset test is not possible. Other modes are opt-in.

Preferences are stored in `EditorPrefs`. Developer-specific absolute SDK paths are
not written into project source control.

## Temporary files and safety

All owned artifacts are centralized under:

```text
<Project>/Temp/VRQuickTest/
├── Builds/ActiveScene.apk
├── Logs/build.log
├── Logs/device.log
├── State/session.json
├── State/fingerprint.json
└── Cache/
```

Cleanup canonicalizes every target, requires a directory-boundary match, rejects
paths outside the owned root, and refuses to traverse symbolic links/reparse
points in the owned path. Recursive deletion never targets the project root,
`Assets`, `Packages`, `ProjectSettings`, `UserSettings`, or `Library`.

If Unity exits or reloads assemblies, only child processes created by this package
are stopped. Artifacts are retained. A non-idle session is shown as recoverable on
the next window open and is never silently deleted.

## Architecture

```text
VRQuickTestWindow
  -> QuickTestPipeline / QuickTestStateMachine
     -> QuickTestValidator
     -> QuickTestBuilder -> BuildConfigurationSnapshot / BuildFingerprint
     -> ADBService -> ProcessRunner
     -> LogcatService
     -> QuickTestCleanupService -> PathSafety
```

The Editor window contains presentation and user interaction only. Build, Android,
logging, cleanup, configuration, and state responsibilities are isolated and
covered by EditMode tests where no Editor build or physical headset is required.

Run tests from **Window > General > Test Runner > EditMode** and select
`VRQuickTest.Editor.Tests`.

## Troubleshooting

### Android Build Support is not installed

Open Unity Hub, find the exact installed Unity version, choose **Add modules**, and
install Android Build Support including SDK & NDK Tools and OpenJDK.

### Device is unauthorized

Wake and wear the headset, approve USB debugging, then refresh. Replug the cable if
the prompt does not appear.

### Device is offline

Wake the headset, reconnect a data-capable USB cable, and refresh. Restarting the
ADB server is intentionally not automatic because it could affect unrelated tools.

### Build failed

Review the Unity Console, the status panel, and
`Temp/VRQuickTest/Logs/build.log`. VR QuickTest reports `BuildSummary` result,
duration, size, warnings, and errors, while Unity retains the detailed build report
in the Console.

### App installs but XR does not start

Verify **Project Settings > XR Plug-in Management > Android**, the OpenXR loader,
interaction profiles/features, ARM64, graphics APIs, and the headset vendor's
current requirements. VR QuickTest deliberately does not auto-fix these settings.

## Known limitations

- `BuildPipeline.BuildPlayer` is synchronous and Unity does not provide a safe
  mid-build cancellation API. Cancellation is honored before/after it and stops
  ADB/logcat children immediately, but the Editor may not repaint during the build.
- A single-scene build still includes project-wide content Unity normally includes,
  such as Resources, shaders, plug-ins, and script assemblies. This is necessary
  for correctness.
- Logcat uses the launched package PID when available. It falls back to Unity and
  AndroidRuntime tag filters if Android has not exposed the PID yet.
- The package cannot validate every vendor-specific OpenXR feature through stable
  cross-version APIs; ambiguous checks are warnings.

## Safe iteration optimizations

Because this repository is a standalone package and contains no host project's
`ProjectVersion.txt`, no exact Unity-version-specific optimization is enabled.

| Optimization | V1 status | Reason |
| --- | --- | --- |
| Unity/Bee build cache | Implemented implicitly | Normal `BuildPipeline.BuildPlayer` uses the host Editor's supported build cache. |
| Verified APK reuse | Implemented | Reuse occurs only when the conservative fingerprint matches. |
| `adb install -r` | Implemented | Replaces the dedicated QuickTest package while retaining the normal Android install path. |
| Incremental Android/Gradle output reuse | Possible, not implemented | Public support and behavior differ by Unity version; a normal APK output is the reliable baseline. |
| Script-only build | Not enabled | Unsafe when a scene or Player content changed and support depends on a compatible previous build. |
| Build Profiles | Possible, not required | Unity 6 projects can add an adapter later; V1 avoids version-specific persistent assets. |
| Android application patching | Not enabled | No cross-version official API is safe for arbitrary scene/content changes. |
| Addressables/remote content | Project-specific | Useful only when the host project already owns that content architecture. |

The package always prefers a deterministic rebuild over deploying a scene whose
fingerprint cannot be proven current.
