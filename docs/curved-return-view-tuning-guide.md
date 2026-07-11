# Curved Return View Tuning Guide

This guide explains the main settings that control the Quest "curved return view" in the Unity app.

Use this when:

- the curved return view feels too zoomed in
- the curved return view does not cover enough of the headset view
- the curved return view feels too flat or too wrapped
- passthrough is still visible behind the curved return view

## Which mode this guide is about

The main curved return mode is:

- `normal` = direct passthrough preview
- `flat` = front panel return view
- `curved` = wide curved return view

The current mode switching lives in [QuestVisionStreamEvents.cs](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs:133).

- `1` = normal
- `2` = flat
- `3` = curved
- `4` = camera-plane debug
- `5` = metadata

The thumbstick toggle cycles:

- `normal -> flat -> curved`

That logic lives in [QuestVisionStreamEvents.cs](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs:179).

## Where to tune it

Most curved-view tuning lives in [WorldAwareReturnedFrameRenderer.cs](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:24).

In the Unity Editor:

1. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
2. Select the `WorldAwareReturnedFrameRenderer` GameObject.
3. Edit the serialized fields in the Inspector.

The current scene values are serialized in [StaticObjectDetection.unity](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity:1914).

## The 3 main settings you should actually tune

These are the most important settings for the curved return view:

### 1. `cameraCurvedCylinderRadiusMeters`

Code:
- [WorldAwareReturnedFrameRenderer.cs:31](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:31)

What it does:
- controls how close and how wrapped the curved screen feels

How to think about it:
- smaller radius = more curved, more in-your-face
- bigger radius = flatter, farther away, less intense

Typical effect:
- if the curved screen feels too close, increase this
- if the curved screen feels too flat, decrease this

### 2. `cameraCurvedHorizontalOverfill`

Code:
- [WorldAwareReturnedFrameRenderer.cs:32](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:32)

What it does:
- stretches the image farther sideways across the curved screen

How to think about it:
- bigger value = more horizontal coverage
- bigger value also = more zoomed in feeling

Typical effect:
- if you see edges left/right, increase this
- if the view feels zoomed in, decrease this

### 3. `cameraCurvedVerticalOverfill`

Code:
- [WorldAwareReturnedFrameRenderer.cs:33](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:33)

What it does:
- stretches the image farther vertically across the curved screen

How to think about it:
- bigger value = more top/bottom coverage
- bigger value also = more zoomed in feeling

Typical effect:
- if you see edges top/bottom, increase this
- if the view feels zoomed in, decrease this

## The most important tradeoff

Overfill is what makes the curved screen cover more of your headset view.

But overfill is also what creates the zoomed-in feeling.

That means:

- more coverage usually means more zoom
- less zoom usually means less coverage

So tuning is mostly about finding the least overfill that still hides the edges.

## Quick tuning rules

If the curved view is too zoomed in:

- lower `cameraCurvedHorizontalOverfill`
- lower `cameraCurvedVerticalOverfill`

If the curved view does not cover enough of the view:

- increase `cameraCurvedHorizontalOverfill`
- increase `cameraCurvedVerticalOverfill`

If the curved view feels too close to your face:

- increase `cameraCurvedCylinderRadiusMeters`

If the curved view feels too flat:

- decrease `cameraCurvedCylinderRadiusMeters`

## Recommended tuning order

Tune in this order:

1. `cameraCurvedHorizontalOverfill`
2. `cameraCurvedVerticalOverfill`
3. `cameraCurvedCylinderRadiusMeters`

This works best because the overfill values are usually the main source of the zoomed-in feeling.

## Suggested presets

### Current aggressive preset

Current scene values:

- `cameraCurvedCylinderRadiusMeters = 0.32`
- `cameraCurvedHorizontalOverfill = 1.95`
- `cameraCurvedVerticalOverfill = 1.45`

This is a strong full-view replacement style setting.

Pros:
- covers more of the headset view
- clearly feels curved

Cons:
- more likely to feel zoomed in

### Less zoomed preset

Try:

- `cameraCurvedCylinderRadiusMeters = 0.38`
- `cameraCurvedHorizontalOverfill = 1.75`
- `cameraCurvedVerticalOverfill = 1.30`

### More neutral preset

Try:

- `cameraCurvedCylinderRadiusMeters = 0.42`
- `cameraCurvedHorizontalOverfill = 1.60`
- `cameraCurvedVerticalOverfill = 1.20`

This should feel less zoomed, but it may expose more edges.

## Settings that are not the main curved-view knobs

### `cameraCorrectPlaneDistanceMeters`

Code:
- [WorldAwareReturnedFrameRenderer.cs:30](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:30)

This is for the `camera-plane` debug mode, not the main curved mode.

You can usually ignore it unless you are testing mode `4`.

### `gridColumns` and `gridRows`

Code:
- [WorldAwareReturnedFrameRenderer.cs:27](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:27)
- [WorldAwareReturnedFrameRenderer.cs:28](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:28)

These control mesh smoothness.

- higher values = smoother curve
- higher values also = more geometry / a bit more compute

These do not directly fix zoom.

## Passthrough behind the curved view

The main passthrough-hide switch is:

- [WorldAwareReturnedFrameRenderer.cs:51](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:51) `hideNativePassthroughInReplacementMode`

The actual runtime hide call is:

- [WorldAwareReturnedFrameRenderer.cs:526](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:526)

The curved surface is forced opaque by:

- [WorldAwareReturnedFrameRenderer.cs:34](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:34) `forceOpaqueCurvedReplacement`

Important note:

If passthrough still appears around the edges, that does not always mean the hide flag failed.

It can also mean:

- the curved surface is not covering every edge of the headset view
- the overfill values are still too low for full visual coverage

## How the curved math works

The mapping function is:

- [WorldAwareReturnedFrameRenderer.cs:505](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:505)

The curved-view mesh rebuild is:

- [WorldAwareReturnedFrameRenderer.cs:646](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs:646)

At a high level:

1. each image pixel is turned into a camera ray
2. that ray is remapped onto a curved dome-style surface
3. horizontal and vertical overfill expand that mapping
4. the returned frame is drawn on the resulting mesh

## Practical advice

If your goal is:

- "make it look less zoomed"
  Lower overfill first.

- "make it cover more of the headset view"
  Raise overfill first.

- "make it feel less like a close-up screen"
  Raise radius a little.

- "make it more obviously curved"
  Lower radius a little.

## Recommended next step

For a slightly less zoomed curved view, try this first:

- `cameraCurvedCylinderRadiusMeters = 0.38`
- `cameraCurvedHorizontalOverfill = 1.75`
- `cameraCurvedVerticalOverfill = 1.30`

That is a good next compromise between:

- still curved
- still wide
- less zoomed than the current aggressive setting
