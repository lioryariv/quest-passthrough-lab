# Returned-frame reconstruction: calibrated display baseline

This guide concerns the **returned JPEG frame** after the wired or Wi-Fi
transport loop. It does not change capture, processing, or transport.

The return is still a mono image placed in the app's 3D scene; it is not a
replacement for Meta's native passthrough compositor. Therefore it cannot yet
match native passthrough at every display ray, nor provide true stereo or
motion parallax. The goal here is the most honest geometry for evaluating
returned-frame reconstruction.

## Meaningful comparison order

Cycle modes with the thumbstick in the test scene:

1. **return view (flat)** — the head-locked flat return panel. This is the
   visual baseline for the next mode.
2. **return view (flat curved wrap)** — the same head-locked panel bent onto a
   cylinder. This is the immediate curvature experiment.
3. **return view (camera-plane aligned)** — a separate physical-camera
   intrinsics/extrinsics baseline.
4. **return view (curved)** — the separately calibrated camera-plane geometry
   bent onto a cylinder.

Compare (1) and (2) first. At the calibrated setting, curvature changes only
the 3D surface shape; it should not deliberately zoom, widen, or move the flat
panel's center.

## Current calibrated curved preset

For **flat curved wrap**, `StaticObjectDetection.unity` uses:

- flat-panel distance/width/vertical offset inherited from `return view (flat)`:
  `1.05 m`, `1.2 m`, `0 m` (centered vertically)
- `flatCurvedCylinderRadiusMeters` controls left/right curvature.
- `flatCurvedVerticalRadiusMeters` controls top/bottom curvature. Use `1000`
  for an effectively flat vertical surface.
- `flatCurvedHorizontalOverfill` and `flatCurvedVerticalOverfill` control
  horizontal and vertical coverage, respectively.

Both arcs touch the same flat panel at its center. It is therefore a
doubly-curved bend of the baseline rather than a different screen placement.

The later physical-camera curved mode also now uses a separate conservative
calibrated preset: 1.5 m tangent distance, 5 m radius, and 1.0 H/V overfill.

## Why the old curved view looked wrong

The former flat-curved settings expanded the baseline panel by 1.65x
horizontally and 1.8x vertically before bending it. That created a different,
larger screen instead of a curved version of the flat baseline. The later
camera-curved mode similarly used 1.5x / 1.7x expansion.

`overfill = 1.0` is calibrated. Any value greater than 1.0 is an intentional
uncalibrated coverage guard band, not a correction. Do not tune it first.

## Gaps showing native passthrough

Those gaps mean the return surface does not cover those headset display rays.
For the flat-curved panel they are expected because it is intentionally only a
panel; for the physical-camera modes they can also result from the mono camera
FOV differing from the headset display FOV. Geometry cannot manufacture pixels.

Use this decision order:

1. Keep H/V overfill at `1.0` and compare the flat and flat-curved-wrap modes.
2. If a tiny seam is distracting, test a small guard band such as `1.03` in one
   axis at a time and record the visual cost. Do not jump to the old 1.5/1.7.
3. If the experiment requires no native background at all, enable
   `hideNativePassthroughInReplacementMode`. Areas outside the returned image
   will then be absent/black rather than secretly showing native passthrough;
   this is useful as a diagnostic, not a fidelity improvement.

## Curvature tuning after calibration

Only after the flat/curved comparison is documented, lower the appropriate
cylinder radius to add more curvature. For the flat-curved wrap:

- `1.15 m`: current visible curve, with the same baseline extent.
- `1.5–2 m`: gentler curve.
- `< 1 m`: aggressive wrap; validate comfort and edge behavior carefully.

Keep the flat-panel distance/width unchanged while testing radius. Change one
variable per build/run and record the mode, radius, H/V overfill, gaps, and
perceived zoom.

Relevant implementation:

- [WorldAwareReturnedFrameRenderer.cs](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs)
- [StaticObjectDetection.unity](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity)
