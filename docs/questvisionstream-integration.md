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

## Next recommended use

1. Open `unity/TRI_Project` in Unity.
2. Let Package Manager import/resolve the new packages.
3. Fix any Project Setup Tool issues for Quest/OpenXR.
4. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
5. Wire the signaling server URL to the laptop server.
6. Test Quest -> laptop streaming first.
7. Then validate detections/results flowing back to the headset.
