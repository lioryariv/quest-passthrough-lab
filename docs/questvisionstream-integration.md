# QuestVisionStream Integration Notes

This repo uses the `Unity-QuestVisionStream` project as an integration source, not as a full project replacement.

## Included

- Embedded Unity package:
  - `unity/TRI_Project/Packages/com.questvisionstream/`
  - Includes the Android/WebRTC plugin runtime, Android manifest fragment, and package metadata.
- Core Unity-side QuestVisionStream assets:
  - `unity/TRI_Project/Assets/QuestVisionStream/`
  - Includes:
    - `PCAVideoStreamer`
    - `QuestVisionStreamBridge`
    - `QuestVisionStreamEvents`
    - YUV compute shader and frame-sending utilities
- Sample scene/assets:
  - `unity/TRI_Project/Assets/QuestVisionStreamSamples/StaticObjectDetection/`
  - Useful as the first end-to-end reference scene for:
    - Quest passthrough streaming
    - inference-result events
    - spatial tag spawning
- Curated PCA helper assets copied from the fork's vendored dependencies:
  - `unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/`
  - This brings in the exact helper scripts/prefabs that the QuestVisionStream sample expects, including:
    - `WebCamTextureManager`
    - `PassthroughCameraUtils`
    - `EnvironmentRayCastSampleManager`
    - `WebCamTextureManagerPrefab`
    - `EnvironmentRaycastPrefab`
- Example server:
  - `laptop/QuestVisionStreamServer/`
  - Includes:
    - WebRTC signaling / streaming server
    - detector implementations
    - example Python requirements

## Added project prerequisites

- `unity/TRI_Project/Packages/manifest.json`
  - added `com.meta.xr.mrutilitykit`
  - added `com.meta.xr.sdk.core`
- `unity/TRI_Project/Assets/Plugins/Android/AndroidManifest.xml`
  - added Quest passthrough/headset-camera permissions and features needed for PCA work

## Intentionally not imported

- The full `Unity-QuestVisionStream` project root as the active Unity project
  - We keep `unity/TRI_Project` as the main project instead of replacing it.
- Fork-specific project settings and build settings wholesale
  - Avoids clobbering TRI's current Unity/XR setup.
- Unneeded repo meta/config files from the fork
  - `.github/`
  - project-level dotfiles
  - release scripts
- The fork's full sample-project structure outside the useful assets listed above
  - We copied the reusable runtime/assets, not the entire project shell.

## Runtime fixes that turned out to matter

These were not cosmetic. They were required to make the TRI integration actually run.

### 1. Passthrough manager prefab script reference

`PCAVideoStreamer` was initially stuck forever on:

- `Start: waiting for passthrough camera`

Root cause:

- `Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Prefabs/WebCamTextureManagerPrefab.prefab`
  had a broken `WebCamTextureManager` script reference

Effect:

- passthrough camera manager never initialized
- QuestVisionStream never reached signaling / frame send

### 2. Missing Android runtime plugin jar in TRI

After the passthrough manager started working, TRI hit:

- `QuestVisionStreamBridge: plugin unavailable, cannot call updateFrameDataYUV`

Root cause:

- TRI was missing:
  - `Assets/Plugins/Android/QuestVisionStreamPlugin.androidlib/libs/questvisionstream-plugin.jar`

Effect:

- Unity C# side ran
- frames started processing
- Android bridge class `com.questvisionstream.QuestVisionStreamManager` was absent at runtime

### 3. Duplicate Android runtime bundle packaging

At one point TRI was packaging both:

- the synced source Android library under `Assets/Plugins/Android/QuestVisionStreamPlugin.androidlib`
- and the package-side prebuilt Android runtime under `Packages/com.questvisionstream/Runtime/Plugins/Android`

Effect:

- duplicate classes in Gradle
- duplicate `okhttp` / QuestVisionStream classes

Resolution:

- keep the synced source Android plugin in `Assets/Plugins/Android`
- remove the duplicate package-side Android runtime bundle from TRI

## Current recommended use

1. Open `unity/TRI_Project` in Unity.
2. Let Unity finish importing.
3. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
4. Update the signaling URL to the current live `wss://...` tunnel.
5. Start the laptop server.
6. `Build And Run`.
7. Validate:
   - Quest passthrough manager initializes
   - Android bridge initializes
   - laptop server receives traffic
   - results flow back to Unity

For the current operator flow, use:

- `docs/tri-questvisionstream-runbook.md`
