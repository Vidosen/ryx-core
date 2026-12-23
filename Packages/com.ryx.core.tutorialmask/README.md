# Ryx Core Tutorial Mask

UGUI focus mask for tutorial steps that ask the player to press one element. It dims the screen, cuts a
hole over the target, blocks every other UI tap and points a finger at the target. Everything is built at
runtime on its own canvas, so scenes and prefabs stay unchanged. The only dependency is `com.unity.ugui`.

## Usage

```csharp
using Ryx.Core.TutorialMask;

TutorialFocusMask.Show(this, buttonRect, hintText); // safe to call every frame
TutorialFocusMask.Hide(this);                       // clears only this owner's mask

TutorialFinger.Show(this, buttonRect);              // finger only: no dim, no blocked taps
TutorialFinger.Hide(this);
```

World input (camera, building, zoom) is blocked only if it checks the `EventSystem`.

## Types

| Type | Role |
| --- | --- |
| `TutorialFocusMask` | Dim, hole and finger over one target. |
| `TutorialFinger` | The same finger without the dim. |
| `TutorialFocusTarget` | Optional component on a target: extra hole size, corner source, corner radius. |
| `TutorialPopupGate` | Hides hints while a popup or an ad is open. |
| `TutorialFocusPointer` | Creates and places the finger, for custom gestures. |
| `ReverseMask`, `ReverseMaskHole` | The inverted UI mask, usable on its own in prefabs. |

## Game hooks

UI that covers the target is detected through `EventSystem` raycasts. Register states that a raycast
cannot see, such as a native ad:

```csharp
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
private static void Register()
{
    TutorialPopupGate.Register(target => Ads.IsShowing);
    TutorialFocusMask.ExternalPointerCheck = target => JoystickHint.IsShowingOn(target);
}
```

`ExternalPointerCheck` hides the mask's finger while the game draws its own gesture on the target.
Both hooks are cleared on play mode start, so register them from `BeforeSceneLoad` or later.

## Scene hands

Objects in `keepAbove` or under the target count as an old scene hand when their name contains `hand` or
`finger`, or their sprite is `Tutorial_Focus_Icon_Hand`. They are hidden while the mask is up, unless they
carry their own `MonoBehaviour`.
