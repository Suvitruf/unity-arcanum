# Roofs and near walls

Walk into a house and its roof is gone. Walk behind it and the walls and the edge of the roof in front of the character turn see-through. This happens from one step to the next, as in the original; the rules are in [Art and graphics](../documentation/art-and-graphics.md#roofs--gone-when-you-walk-under-see-through-when-you-walk-behind).

## Parts

| Part | What it does |
|---|---|
| `RoofPieces` (Formats) | What the art id of a roof says: the piece, the tiles it covers, the houses it belongs to |
| `NearWalls` | Finds the walls between the character and the viewer |
| `HouseView` | Decides what is drawn: open roofs, see-through walls, things under a roof |
| `Roof`, `CornerFade` | One roof piece, and how much of a picture is left at each of its corners |
| `SectorLoader` | Makes the roofs of a sector |
| `ArcanumSectorDemo` | Tells `HouseView` once a frame where the character stands |

`HouseView` is made together with the `WorldState` of a map and goes with it. It knows the `WorldState`, not the other way round: `WorldState` raises `Placed` when something comes to a tile and asks `IsRoofAt` before it looks for a thing under the pointer.

## What follows from it

- **A thing under a closed roof is not drawn.** `HouseView` sets `Renderer.forceRenderingOff` and leaves `enabled` alone. Code that asks whether something is on the screen should look at both. In a town about 1,700 things are left out this way, which saves four draw calls in ten.
- **The pointer finds only what is seen.** On a roof it finds the ground. Everywhere else `WorldState.ObjectUnder` asks which picture is drawn at the point. `SpriteShapes` answers from the frame of the art file where that stays in memory, and otherwise from one bit for each pixel noted when `ArtCache` makes the sprite, so no texture has to stay readable. A picture it does not know counts with its whole rectangle.
- **Whatever moves is handled by itself.** A creature that walks into a closed house disappears at the door, one that comes out appears there. No other system has to know about roofs.

## The picture

A see-through picture has the alpha of its four corners in a property block, and `WorldSprite.shader` blends between them. The original blends bytes while the project renders in linear space, where the same alpha looks much denser. `ArcTint` in `WorldLight.hlsl` corrects this for every picture that is not whole, so a new shader for things in the world should use it.

## Option

"Roofs and near walls fade" on the Display page (`GameplaySettings.SmoothRoofs`), kept with the profile and off by default. The roofs and walls then change within half a second.

## Checking

The rules are tested without a scene in `RoofPieceTests`, `NearWallsTests` and `HouseViewTests`. In Play Mode, walk into a house, along the outside of its walls and out again.
