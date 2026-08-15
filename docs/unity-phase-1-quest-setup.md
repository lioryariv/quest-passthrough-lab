# Unity Phase 1: Quest setup

> **Historical:** Phase 1 is complete. Use `STATUS.md` and
> `tri-questvisionstream-runbook.md` for the current runtime.

This document is historical setup context for the original Quest deployment bring-up.

If you want the current working TRI + QuestVisionStream flow, use:

- `docs/tri-questvisionstream-runbook.md`

This guide gets the current Unity project from template state to "builds and launches on the paired Quest."

## Current project facts

- Unity editor: `6000.4.10f1`
- Project path: `unity/TRI_Project`
- Headset pairing is already working on this Mac
- `unity/TRI_Project/Packages/manifest.json` already includes:
  - `com.unity.xr.openxr` `1.16.1`
  - `com.unity.xr.meta-openxr` `2.5.0`
- Unity-generated Quest/XR assets already exist under:
  - `unity/TRI_Project/Assets/Settings/Build Profiles/Meta Quest.asset`
  - `unity/TRI_Project/Assets/XR/`
- Current Android package id is still the Unity template default:
  - `com.UnityTechnologies.com.unity.template.urpblank`

## Goal

Do not touch passthrough camera code yet.

Success for this phase is only:

- the project switches to the `Meta Quest` build profile
- OpenXR + Meta OpenXR are enabled
- the app installs and launches on the headset

## Step 1: Open the project

1. Open Unity Hub.
2. Open the folder (relative to the repo root):
   - `unity/TRI_Project`
3. Use editor version `6000.4.10f1`.

## Step 2: Use the Meta Quest build profile

1. In Unity, open `File > Build Profiles`.
2. In the Platform Browser, select `Meta Quest` in the XR section.
3. If the profile is missing, click `Add Build Profile`.
4. Make the `Meta Quest` profile active.
5. Do not treat generic mobile `Android` as the primary profile for this project.
6. Wait for Unity to reimport if needed.

Expected result:

- Build target becomes the Quest-specific `Meta Quest` profile.
- This is still an Android app underneath, so Android player settings still matter.
- In practice: use the `Meta Quest` profile, then keep editing package id, SDK levels, permissions, and build/run settings in the Android sections for that active profile.

## Step 3: Verify XR packages instead of reinstalling them

1. Open `Window > Package Manager`.
2. In the package source dropdown, choose `Unity Registry`.
3. Confirm `OpenXR Plugin` is present.
   - package id: `com.unity.xr.openxr`
   - current repo version: `1.16.1`
4. Confirm `Unity OpenXR: Meta` is present.
   - package id: `com.unity.xr.meta-openxr`
   - current repo version: `2.5.0`
5. Only reinstall or change versions if Package Manager shows a broken state.

If Unity asks to install XR Plug-in Management dependencies, accept them.

## Step 4: Enable Quest XR

1. Open `Edit > Project Settings`.
2. Go to the XR / OpenXR settings area.
3. Verify OpenXR is enabled for the active `Meta Quest` / Android profile.
4. Verify the OpenXR loader and Meta Quest support features are enabled for that profile.
5. If Unity created the packages but left features disabled, finish the enablement here before trying to build.

Expected result:

- Android XR runtime is OpenXR-backed.
- Meta-specific Quest extensions are enabled through Unity Meta OpenXR.

## Step 5: Fix basic Android identity

1. Open `Edit > Project Settings > Player`.
2. Under Android settings for the active `Meta Quest` profile:
   - change `Company Name` from `DefaultCompany`
   - change `Product Name` from `TRI_Project` if you want
   - change the package name to something you own, for example:
     - `com.<yourname>.questpassthroughlab`
3. Keep the version simple for now:
   - version `0.1.0`
   - bundle version code `1`

Why:

- the current package id is still the Unity template default and should not be kept for real device work

## Step 6: Keep the first scene trivial

For this phase, do not add passthrough or transport code yet.

Use the existing sample scene or an empty scene with:

- one camera
- one light if needed
- one cube or other obvious object

The point is only to prove deployment.

## Step 7: Build and run

1. Keep the headset connected.
2. In `File > Build Profiles`, confirm:
   - active profile is `Meta Quest`
   - run device shows the Quest if Unity lists it
3. Click `Build And Run`.
4. Save the APK/build output somewhere under this repo if Unity asks.

Expected result:

- Unity builds an Android app
- the app installs on the Quest
- the trivial scene launches in the headset

## If it fails

Common first-pass failures:

- `Meta Quest` build profile not actually made active yet
- OpenXR packages present but loader / features not actually enabled for the active profile
- package name left invalid or colliding
- headset disconnected during build

## Stop point

Stop after the trivial scene launches on headset.

That is enough for Phase 1.

The next phase after that is:

- passthrough camera smoke test on-device
