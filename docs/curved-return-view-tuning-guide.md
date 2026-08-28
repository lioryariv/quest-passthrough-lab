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

## Current empirical curved preset

For **flat curved wrap**, `StaticObjectDetection.unity` uses:

- flat-panel distance/width/vertical offset inherited from `return view (flat)`:
  `1.05 m`, `1.2 m`, `0 m` (centered vertically)
- `flatCurvedCylinderRadiusMeters = 5` controls the retained gentle left/right
  curvature.
- `flatCurvedVerticalRadiusMeters = 5` controls the retained gentle top/bottom
  curvature. Use `1000` for an effectively flat vertical surface.
- `flatCurvedHorizontalOverfill` and `flatCurvedVerticalOverfill` control
  horizontal and vertical coverage. Both are currently `2.1`.

Both arcs touch the same flat panel at its center. It is therefore a
doubly-curved bend of the baseline rather than a different screen placement.

The flat-curved preset is empirical rather than calibrated: `2.1` overfill was
selected to cover the display, but it necessarily introduces zoom/stretch.
The gentle 5 m horizontal and vertical radii add a subtle wrap to close
remaining peripheral gaps without the stronger distortion of a tight radius.

The later physical-camera curved mode uses a separate conservative calibrated
preset: 1.5 m tangent distance, 5 m radius, and 1.0 H/V overfill.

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

For a new calibration experiment, use this decision order:

1. Keep H/V overfill at `1.0` and compare the flat and flat-curved-wrap modes.
2. If a tiny seam is distracting, test a small guard band such as `1.03` in one
   axis at a time and record the visual cost. Do not jump to the old 1.5/1.7.
3. If the experiment requires no native background at all, enable
   `hideNativePassthroughInReplacementMode`. Areas outside the returned image
   will then be absent/black rather than secretly showing native passthrough;
   this is useful as a diagnostic, not a fidelity improvement.

## Curvature tuning after calibration

Only after the flat/curved comparison is documented, lower the appropriate
cylinder radius to add more curvature. Reference points are:

- `5 m`: retained subtle horizontal/vertical curve.
- `1.5–2 m`: noticeably stronger curve than the retained 5 m preset.
- `< 1 m`: aggressive wrap; validate comfort and edge behavior carefully.

Keep the flat-panel distance/width unchanged while testing radius. Change one
variable per build/run and record the mode, radius, H/V overfill, gaps, and
perceived zoom.

Relevant implementation:

- [WorldAwareReturnedFrameRenderer.cs](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs)
- [StaticObjectDetection.unity](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity)
