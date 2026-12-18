# Open Rails Android build and performance notes

This directory contains the native Android shell for Open Rails. It targets .NET 10 for Android, uses MonoGame 3.8.6, and publishes an ARM64 APK. This document records the build commands, the effective Release build configuration, the consist-preview lifecycle, and the current Android optimization status.

## Project and runtime configuration

`OpenRails.Android.csproj` currently defines:

| Setting | Value |
|---|---|
| Target framework | `net10.0-android36.0` |
| Runtime identifier | `android-arm64` |
| Minimum Android API | 23 |
| Target Android API | 36 |
| Output/package | APK |
| MonoGame package | `MonoGame.Framework.Android` 3.8.6 |
| Shared runtime | Disabled (`AndroidUseSharedRuntime=false`) |
| Multidex | Enabled |
| Nullable reference types | Enabled |

The manifest requires OpenGL ES 3.0. New Android source files under `Source/Android/` are included by the SDK's default compile glob; `ConsistPreview/` therefore does not require a separate project-file entry.

This is a `Microsoft.NET.Sdk` Android application, not a MAUI application. MonoGame and Open Rails still contain reflection-sensitive code, so trimming must be treated as a compatibility change rather than a size-only switch.

## CI build and artifact installation

The authoritative workflow is `.github/workflows/build.yml`. It has two jobs: `compile-shaders` produces OpenGL `.mgfx` files, and `build-android` publishes the signed ARM64 APK.

### Shader compilation job (`windows-latest`)

The workflow installs the MonoGame shader compiler and compiles every top-level shader with the OpenGL profile:

```powershell
dotnet tool install -g dotnet-mgfxc --version 3.8.6

New-Item -ItemType Directory -Force -Path mgfx_out | Out-Null
Get-ChildItem Source\RunActivity\Content\*.fx | ForEach-Object {
    $out = Join-Path "mgfx_out" ($_.BaseName + ".mgfx")
    Write-Host "Compiling $($_.Name) -> $out"
    mgfxc $_.FullName $out /Profile:OpenGL
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
```

CI uploads `mgfx_out/*.mgfx` as the `compiled-shaders` artifact and downloads it into `Source/Android/Assets/Content` before the Android build.

### APK publish job (`ubuntu-latest`)

```bash
dotnet workload install android

dotnet publish Source/Android/OpenRails.Android.csproj \
  -c Release \
  -f net10.0-android36.0 \
  -r android-arm64 \
  -p:AndroidBuild=true \
  -o artifacts
```

CI uploads `artifacts/*-Signed.apk` as the `openrails-android-apk` artifact.

### Local equivalent

From the repository root, first compile the shaders with the commands above and place the resulting `.mgfx` files in `Source/Android/Assets/Content`. Then install the Android workload and publish:

```bash
dotnet workload install android

dotnet publish Source/Android/OpenRails.Android.csproj \
  -c Release \
  -f net10.0-android36.0 \
  -r android-arm64 \
  -p:AndroidBuild=true \
  -o artifacts
```

With a connected device and ADB available, install the signed APK with:

```bash
adb install -r artifacts/*-Signed.apk
```

The APK can also be downloaded from a successful CI run with GitHub CLI:

```bash
gh run download <run-id> \
  --repo <owner>/<repository> \
  --name openrails-android-apk \
  --dir artifacts

adb install -r artifacts/*-Signed.apk
```

On the Android device used for this work, Shizuku exposes an elevated shell through `rish`. When Shizuku is running, an APK copied to shared storage can be installed with:

```bash
cp artifacts/*-Signed.apk /storage/emulated/0/Download/
rish -c "pm install -r /storage/emulated/0/Download/<apk-file-name>"
```

`<apk-file-name>` must be replaced with the actual file name after the copy.

## What a green CI run proves

> [!IMPORTANT]
> Green CI is compilation and packaging evidence only. The workflow does not install or launch the APK, load a route, render a frame, exercise the consist preview, or collect device telemetry.

A successful workflow proves that the shaders compile for the OpenGL profile, the managed project compiles for the Android target, and an APK can be packaged. It does **not** prove application startup, route loading, rendering correctness, frame pacing, memory use, thermal behavior, touch gestures, or consist-preview visuals.

At the time of this documentation, Shizuku is stopped (`rish` reports `Server is not running`) and no ADB device is available. Consequently, this change set has **no device FPS, memory, thermal, gesture, or visual verification**. Performance gains must not be inferred from the CI status or from source inspection.

## Release trimming, AOT, and PGO

The project file deliberately does not override the .NET 10 Android Release defaults. For the supported .NET 10 Mono Android application path, the SDK defaults are:

| Effective Release property | SDK default | Meaning |
|---|---|---|
| `AndroidLinkMode` | `SdkOnly` | SDK assemblies are linked into the application. |
| `PublishTrimmed` | `true` | The application is trimmed. |
| `TrimMode` | `partial` | Only assemblies marked as trimmable are trimmed. |
| `RunAOTCompilation` | `true` | Mono AOT compilation is enabled. |
| `AndroidEnableProfiledAot` | `true` | The default Mono AOT profile is used. |

These values come from the .NET 10 Android SDK's `Microsoft.Android.Sdk.DefaultProperties.targets`; the project itself contains no conflicting `PublishTrimmed`, `TrimMode`, `AndroidLinkMode`, `RunAOTCompilation`, or `AndroidEnableProfiledAot` setting. Repeating the same values in the project file would not change the current Release artifact.

`AndroidEnableProfiledAot` is a valid .NET 10 property, but its name is easy to misread: it selects **static Mono AOT profiles**. It does not configure dynamic PGO, ReadyToRun, MIBC profiles, or NativeAOT. Dynamic PGO is a separate, profile-driven optimization and is not enabled by this project.

Full trimming (`TrimMode=full` or `AndroidLinkMode=Full`), NativeAOT, and full AOT are deferred. The baseline contains reflection and reflection-based serialization in paths such as:

- `Source/Orts.Common/GraphicsMarshal.cs`, which reflects over MonoGame threading methods and creates delegates.
- `Source/RunActivity/Viewer3D/WebServices/TrainCarOperationsWebpage.cs`, which resolves a type and method dynamically.
- The web-service JSON code, which uses Newtonsoft.Json reflection-based serialization.

Changing those modes requires a dedicated trimmer/linker audit, preservation metadata where needed, and a device regression pass. It is not justified by a successful partial-trim build alone.

Relevant upstream references:

- [.NET Android build properties](https://learn.microsoft.com/dotnet/android/building-apps/build-properties)
- [.NET 10 Android SDK default properties](https://github.com/dotnet/android/blob/release/10.0.1xx/src/Xamarin.Android.Build.Tasks/Microsoft.Android.Sdk/targets/Microsoft.Android.Sdk.DefaultProperties.targets)

## Consist preview lifecycle

The consist preview is an asset-inspection surface, not a second simulator. It is intentionally route-free and simulator-free:

- It reuses Open Rails' MSTS `ShapeFile`/`STFReader` parsing and ACE/DDS decoding primitives.
- It does not instantiate a fake `Viewer` or `Simulator`.
- It does not load a route, terrain, weather, signals, sound, physics, or a running simulation.
- It uses preview-only sky, ground/track, lighting, camera, and orbit/tilt/pinch interaction.

The intended public surface is `Orts.Android.ConsistPreview.ConsistPreviewView`:

```csharp
public void Attach();
public void Detach();
public Task DisposeBeforeRouteAsync();

public void SetCars(IReadOnlyList<ConsistPreviewCar> cars);
public void Select(string id, bool target = true);
public void Flip();
public void Reset();
public void Opposite();
```

The constructor must not create GL resources. `Attach()` creates the preview-only MonoGame game/view; `Detach()` immediately stops the runtime, cancels pending background loads, removes the game view, and drives asynchronous GPU/cache/game disposal without blocking the Android UI thread. `DisposeBeforeRouteAsync()` awaits the same teardown to completion. It is safe and idempotent before attachment, after detachment, or when called repeatedly; after it completes, a later `Attach()` may create a fresh preview runtime.

Every route launch must await that disposal/handshake before calling `StartActivity(MainActivity)`. This ensures there is never a live preview GL context and a live route GL context at the same time, and that stale background preview work cannot upload assets after the route starts. The preview teardown must not call `Game.Exit()`, because that moves the Android task to the background instead of completing GL-resource cleanup.

### Preview data adapters

The preview-local adapters under `Source/Android/ConsistPreview/` deliberately reuse Open Rails' existing MSTS `ShapeFile` and `STFReader` implementations instead of introducing a second parser or constructing a fake `Viewer` or `Simulator`:

- `MstsPreviewMetadataReader` reads `wagon(Size)`, `wagon(WagonShape)`, and `wagon(FreightAnim)` (with engine-block fallbacks) on a background/loading thread. Missing, malformed, non-finite, or non-positive car length uses exactly **20 m**, never the simulator's 40 m default. Missing or failed assets are non-fatal and produce bounded warnings.
- Shape resolution is relative to the rolling-stock file. The preview selection contract prefers `FreightAnim` when it resolves and otherwise falls back to the main `WagonShape`.
- `PreviewCpuShape` converts the first level of detail from the real `ShapeFile` into preview-local vertex, normal, UV, hierarchy-matrix, and bounds data. It keeps preview-local bounds types so it does not depend on simulator/world state.
- `ConsistPreviewLayout` is pure, deterministic, and testable without Android or MonoGame. Cars are laid out sequentially along the Z axis with stable builder-supplied IDs and a 20 m fallback for invalid lengths. The camera supports unrestricted azimuth, 5–75 degree pitch, and 4–80 m distance.
- `PreviewTextureCache` is a bounded 64-entry preview texture cache. It tries DDS before ACE and substitutes a small missing-texture placeholder rather than stalling on a missing asset. Texture creation must remain on the render thread; the preview runtime must dispose its GPU resources on that thread before the game window and cache are torn down.

## Android optimization status

The categories below distinguish baseline behavior from changes actually reported by this swarm and from ideas that still require measurement.

### Confirmed existing at the swarm baseline

| Optimization | Baseline behavior | Notes |
|---|---|---|
| Render-scale control | Configurable Android back-buffer scale and upscale mode exist. | A rendering/quality control, not a measured FPS guarantee. |
| Dynamic resolution/thermal handling | Android render-scale management, thermal status response, and a 60 Hz display preference exist. | Device behavior still requires testing. |
| ADPF performance hint | An Android Performance Hint Manager session exists. | The timing source must describe actual render cadence separately from CPU draw work. |
| Simulation update cap | Android gameplay updates are capped at 30 Hz while accumulated elapsed simulation time is preserved. | Menus/loading remain full-rate. |
| Train detail culling | Distant train details can be omitted; the optional aggressive whole-car cutoff defaults off. | Detailed cutoff and whole-car removal have different correctness risks. |
| Static-track draw-path guard | `StaticTrackShape` is excluded from Android model instancing by commit `d44c474e5`. | Preserves the established non-instanced track path. |
| Texture and draw budgets | Texture budget/cache eviction, maximum texture size, anisotropy, particle limits, track LODs, and shader-variant simplification settings exist. | These are user/runtime controls, not proof of a particular frame rate. |
| .NET 10 Release optimization defaults | The Android SDK enables partial trimming, Mono AOT, and static profiled AOT by default. | These are SDK defaults; full trimming and dynamic PGO are not enabled. |
| CI shader/build pipeline | OpenGL shaders are compiled separately and the ARM64 Release APK is published by GitHub Actions CI. | CI is not a runtime test. Local `dotnet publish` is blocked: only `adb`/`fastboot` binaries are present; no Android SDK `platforms`/`build-tools` directories exist, so `XA5300: The Android SDK directory could not be found`. |

### Implemented by this swarm

This section is populated only from completed author reports and reviewed diffs. A change remains unclassified if its author has not completed and reported it.

Based on the timing worker's completion report, the following changes are present in the shared working tree:

| Change | Files | Status |
|---|---|---|
| Android frame timing now separates render-loop cadence from CPU draw-work duration. Only valid active, unpaused samples update smoothed FPS/frame time; invalid samples reset DRS streaks. Desktop FPS behavior remains unchanged. | `Source/RunActivity/Viewer3D/Processes/RenderProcess.cs`, `Source/RunActivity/Viewer3D/Processes/GameStateViewer3D.cs` | Implemented; static validation only. |
| DRS uses cadence-driven scale state, while thermal pressure is an independent cap with recovery hysteresis. Applied scale is the lower of the DRS and thermal values, and applied changes are rate limited to one per 500 ms because each applied change reallocates the render target and the FSR intermediate surface. | `Source/Android/AndroidPerformanceManager.cs` | Implemented; device behavior is unmeasured. |
| ADPF receives the measured CPU draw-work duration rather than render cadence. | `Source/Android/AndroidPerformanceManager.cs`, `Source/RunActivity/Viewer3D/Processes/RenderProcess.cs` | Implemented; device behavior is unmeasured. |
| The render frame hook is detached when the performance manager is disposed, so a relaunch in the same process cannot keep invoking the frame callback of a disposed manager. | `Source/Android/AndroidPerformanceManager.cs` | Implemented; static validation only. |
| The aggressive whole-car distance cutoff was removed from train frame preparation. Whole bodies remain submitted and still use the existing per-primitive bounds/distance/FOV checks; detail-level savings remain. | `Source/RunActivity/Viewer3D/Trains.cs` | Implemented; route visual regression remains pending. |
| A submitted-render-item count was added. It is explicitly not a GPU draw-call or triangle count, mirrors `PrimitivePerFrame.Sum()`, and currently has no consumer; wiring it into the Android telemetry pill would require editing a file outside this worker's scope. | `Source/RunActivity/Viewer3D/Processes/RenderProcess.cs` | Implemented as a source metric; overlay wiring and device interpretation remain pending. |
| Percentile calculation reuses a cleared scratch list instead of allocating a list for every recomputation. | `Source/Orts.Common/SmoothedData.cs` | Implemented; static validation only. |
| Missing texture lookups use a lock-protected, case-insensitive canonical-path cache bounded to 256 entries and 30 seconds. Only a fully exhausted DDS-then-ACE lookup is cached; decode and I/O failures remain retryable and uncached. | `Source/RunActivity/Viewer3D/Materials.cs` | Implemented; static validation only. |
| Sound lookup preserves the established route/base and SMS root order, combining each root with the branch exactly once. Complete misses use the same bounded 256-entry/30-second negative cache; WAV/decode failures are not negative-cache results. | `Source/RunActivity/Viewer3D/Sound.cs` | Implemented; static validation only. |
| WAV missing/I/O/access failures produce invalid-but-non-null sound pieces that are not retained in the shared piece cache, so later attempts remain retryable. The shared piece cache and its set/sweep/reset paths are synchronized, and queued sound-piece use has null guards. | `Source/RunActivity/Viewer3D/ALSoundHelper.cs` | Implemented; static validation only. |
| Animated-clock detection ignores null or empty animation-node names before applying its name regex. | `Source/RunActivity/Viewer3D/Scenery.cs` | Implemented; static validation only. |
| File and trace logging now synchronize writes and flushes, `Write(char)` no longer throws, and the owned log file is disposed without disposing the caller-owned console writer. A last-chance crash logger installs idempotently for managed and Android unhandled exceptions, flushes best-effort output without suppressing the crash, and is explicitly flushed after the handled load-failure path. | `Source/Orts.Common/FileTeeLogger.cs`, `Source/Orts.Common/ORTraceListener.cs`, `Source/Orts.Common/CrashLogger.cs`, `Source/RunActivity/Program.cs`, `Source/RunActivity/Viewer3D/Processes/GameStateRunActivity.cs` | Implemented; static validation only. |
| Preview-local MSTS metadata, CPU shape, layout/camera, and texture-cache adapters are present. They reuse the existing `STFReader` and `ShapeFile`, do not instantiate a `Viewer`/`Simulator`, use an exact 20 m invalid-length fallback, prefer `FreightAnim` over the main shape, bound warnings, and keep GPU resources preview-local. | `Source/Android/ConsistPreview/MstsPreviewMetadata.cs`, `Source/Android/ConsistPreview/MstsPreviewMetadataReader.cs`, `Source/Android/ConsistPreview/PreviewCpuShape.cs`, `Source/Android/ConsistPreview/ConsistPreviewLayout.cs`, `Source/Android/ConsistPreview/PreviewCamera.cs`, `Source/Android/ConsistPreview/PreviewTextureCache.cs` | Adapter slice implemented. |
| `ConsistPreviewView` lifecycle hardened against crashes: static MonoGame reflection lookups wrapped in `static` constructor with `TypeInitializationException` fallback and graceful preview disable; `Attach()` no longer throws on rapid tab switch during teardown (sets `_pendingAttach` flag instead); `PreviewGame.GameView` null-check fallback added; `TeardownAsync` finally block re-attaches after teardown when `_pendingAttach` is set. | `Source/Android/ConsistPreview/ConsistPreviewView.cs` | Implemented; device testing pending. |
| `ApplyCarsLocked()` snapshot + cancellation safety: cancels in-flight `CancellationTokenSource`, snapshots `_cars` under lock to a local list, checks cancellation at metadata-read loop boundaries and before UI-thread layout update; `BeginTeardownLocked()` cancels pending `ApplyCarsLocked` work. | `Source/Android/ConsistPreview/ConsistPreviewView.cs` | Implemented; static validation only. |
| `LauncherActivity.OnCreate()` now installs `ORTS.Common.CrashLogger.Install()` as first line after `base.OnCreate`, so early launcher crashes produce diagnostics. | `Source/Android/LauncherActivity.cs` | Implemented; static validation only. |
| `ORTSSoundPlayCommand` restores `MissingFileIndexes` HashSet: sequential selection skips known-missing indexes on retry, `GetNextFile()` records missing indexes when `fullPath == null` and returns `""`, avoiding repeated disk probes on missing sounds. | `Source/RunActivity/Viewer3D/Sound.cs` | Implemented; static validation only. |

The preview runtime (`PreviewGame`), public `ConsistPreviewView`, and launcher integration are fully present in `Source/Android/ConsistPreview/` (10 files) and wired into `LauncherActivity` Tab 1 ("Consist Studio"). `SetCars`, `Select`, `Flip`, `Reset`, `Opposite`, touch orbit/pitch/pinch, 180° View / Reset View / Flip Car buttons, and the `Attach`/`Detach`/`DisposeBeforeRouteAsync` lifecycle contract are all implemented and statically reviewed. Device testing of touch gestures and visual rendering remains pending.

## Modern Dark Rail-Sim Launcher (`LauncherActivity`, `LauncherTheme`, `ConsistMetrics`)

`LauncherActivity.cs`, `LauncherTheme.cs`, and `ConsistMetrics.cs` provide the landscape-first dark rail-sim Android launcher with >=48dp touch targets and zero desktop dropdown `Spinner`s:

- **Left Navigation Rail (4 tabs):** **Drive** (Activity / Explore / Explore+ AI / Timetable / Resume), **Consist Studio** (3D preview + virtualized consist browser & `.con` builder), **Routes** (searchable route catalog + storage/maintenance tools), and **Settings** (graphics presets, HUD, audio & simulation physics).
- **Top Status Bar:** Live display of selected route, active consist name, vehicle count (`L+W`), and cached total train length (`m`) / mass (`t`) calculated via `ConsistFile`, `ServiceFile`, and `STFReader` without starting the 3D simulator.
- **Graphics Presets:** `Mali Balanced 30 FPS`, `Smooth 40 FPS`, and `High Visuals`, mapping cleanly into the existing `MainActivity` `Intent` extras (`performanceTarget`, `renderScale`, `upscaleMode`, `viewingDistance`, etc.) with all simulation/gameplay code untouched.

### Deferred pending A/B or device testing

| Proposal | Why it is deferred | Required evidence |
|---|---|---|
| Dynamic PGO | It is not enabled by `AndroidEnableProfiledAot` and needs a representative profiling workflow. | Repeatable profile collection, Release A/B, startup and steady-state measurements. |
| Full trimming/full linker/full AOT | Reflection in MonoGame integration, web services, and JSON serialization may be removed or changed. | Trimmer analysis, linker metadata review, and route/cab/web-service regression tests. |
| Broad static batching or draw-order changes | Can alter depth, sorting, render-target, and cab correctness. | Visual A/B plus draw-call and frame-time measurements with known camera/cab cases. |
| Shader permutation rewrites or Early-Z changes | Can change material behavior and require per-platform shader validation. | Per-profile shader compilation and visual regression. |
| Cached digital/DDU control rendering | Render-target and control-responsiveness behavior must be proven first; the cab audit was retired without such proof. | Render-state proof, interaction latency checks, and visual A/B. |
| Cab-before-world draw reordering, static cab/tile batching, compression, or shader permutations | These can change depth, sorting, render-target, and cab correctness. | Visual A/B plus draw-call and frame-time measurements with known camera/cab cases. |
| More aggressive train/body culling | Can make complete rolling stock disappear even when detail is not visible. | Bounds/FOV proof and route visual tests. |
| Dynamic-track LOD cap A/B | The dynamic-track viewer is subject to `AndroidMaxTrackLODs`; the Ultra profile disables that cap. This is a candidate for visual diagnosis, not a confirmed static-track defect. | Route/camera A/B with mesh presence and frame-time measurements. |
| Updater wall time and cab/world update milliseconds in the Android telemetry pill | `UpdaterProcess.Profiler.Wall` is not exposed to `Source/Android`, so this requires editing files outside the timing worker's scope. | A per-process timing row on device, plus a decision on which file owns the Android telemetry surface. |
| Any claimed FPS, memory, load-time, or temperature improvement | No trustworthy device measurements exist for this change set. | Repeated controlled measurements on named hardware/software versions. |

### Unsafe or incorrect suggestions

| Suggestion | Why it is incorrect or unsafe |
|---|---|
| Treating `WindowGlass` as an automatic 3D-cab windshield option. | `WindowGlass` controls the 2D popup-window glass shader/technique in `PopupWindow.fx`. It does not automatically create or configure a 3D-cab windshield. |
| Calling `AndroidEnableProfiledAot` “dynamic PGO.” | It selects static Mono AOT profiles and does not configure dynamic PGO. |
| Enabling `TrimMode=full` solely to reduce APK size. | Reflection-sensitive runtime paths can fail after trimming. |
| Treating a green CI run as device/runtime validation. | CI neither installs nor launches the APK. |
| Claiming a 60 FPS target, instant loading, lower memory use, or a specific thermal gain from source inspection. | Such claims require measured device evidence; none was collected because Shizuku was stopped. |
| Running device profiling or installation while Shizuku is stopped. | The elevated device shell is unavailable; device validation must wait for the supported service path to be running. |
