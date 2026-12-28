# Light and shadows

The world is lit as in the original: the colour of the hour, the drawn masks of the lamps, the shade under the trees and one drawn shadow under each creature. The rules themselves are in [Art and graphics](../documentation/art-and-graphics.md#lighting-and-day--night).

URP's 2D lights are not used. The original computes one colour for a point of the ground and multiplies the picture by it, which a round `Light2D` cannot repeat. Instead the game lays a small **map of light** and the shaders of the world read it.

## Parts

| Part | What it does |
|---|---|
| `WorldLight` | Reads the light schemes and gives the two ambient colours of the hour; collects the lights of the sectors, the objects and the spells once a frame; decides when the map is laid again |
| `LightSource`, `LightSourceList` | One light: its mask, place, colour and flags; the list in the order of the original |
| `WorldLightMap` | The map: a point for every 40×20 pixels, in ten layers |
| `WorldMaterials` | The shared materials, and which of them a thing gets |
| `WorldLight.hlsl` with `WorldSprite`, `WorldTerrain` and `WorldShadow` | Read the map and draw |
| `CritterShadow` | The shadows of a creature |
| `SunShadows`, `SectorShadows`, `ShadowShapes`, `SunShadowMask` | The shadows of houses, trees and posts by the sun, for the option |
| `NocturnalController` | Switches the street lamps at 06:00 and 18:00 |

## The map of light

The map covers the view and a margin. It is laid again when the view leaves it, when the ambient colour changes, or when a light that reaches into it changes. At other times it costs nothing.

It has several layers since the original does not light everything alike. The ground blends between the points, a creature takes one colour at its feet, a wall sees only the lights on its near side, and each of these exists for indoor and for outdoor tiles. A second small texture tells the shaders which tile is which.

The project renders in linear colour space while the original multiplies bytes. The shaders therefore convert the picture to sRGB, multiply it, and convert it back. Any new shader for things in the world should use `ArcTint` for the same reason.

## Giving an object its light

Use `WorldMaterials.Of(body)` when a renderer is made for something in the world. It returns the shared material for the rule: at the feet, wall, door, own colours, or one that adds or multiplies its colours (`WorldObject.BlitFlags`, from the data). The size of the picture is `WorldObject.DrawnScale`. A plain sprite material would show the object at full brightness at night.

## Colours of a state

`WorldObject.StateTint` gives the colour that a spell leaves on a body: blue for the frozen, green for the raised dead, half see-through for the invisible. `SpellLook.ShowVisibility` puts it on the renderer whenever the flags change, and swaps the material for `WorldMaterials.Stone` when somebody is turned to stone, or for `WorldMaterials.Frozen`. Whatever changes the colour of a renderer for a while, like the highlight under the pointer, should go back to `StateTint`, not to the colour it found.

## Options

Both are on the Display page of the Options, are kept with the profile, and are off by default, as the original has neither. On a phone, where there is no resolution to choose, the page has only these two and the [fading of the roofs](roofs-and-walls.md).

| Option | Setting | Effect |
|---|---|---|
| Shadows by the sun and lamps | `GameplaySettings.ProjectedShadows` | Houses, walls, trees, posts and creatures throw shadows away from the sun; creatures also away from the nearest lamp |
| Smooth change of daylight | `GameplaySettings.SmoothDaylight` | The colour of the light changes by the minute, not by the hour |

## Shadows by the sun

The art of the game has pictures and no shapes, so a shadow is made from the picture. A pixel is taken to be as high above the ground as it lies above the foot of its picture, and it is moved away from the sun by that height. A wall has a slanted foot, known from its rotation; a roof lies flat on top of the walls.

1. **Each sector has one mesh** (`SectorShadows`) of everything in it that throws a shadow. `WorldState.FixtureRevision` tells when a door, a wall or a tree of the sector has changed, and the mesh is built again. Code that changes the picture of such an object by hand has to call `WorldState.NoteFixture`.
2. **The shapes of the pictures are kept in one texture** (`ShadowShapes`), at half their size, so that a sector is one draw call instead of one for each picture.
3. **The meshes near the view are drawn into one mask** (`SunShadowMask`): how much of the sun is taken away, and how high the thing is that does it. It is kept until the view or the sun has moved on.
4. **The shaders of the world read it** under the keyword `ARC_SUN_SHADOWS`. The ground takes the shade everywhere, a creature only as high as the shadow reaches. The shade weakens the light of the sky and leaves lamps alone.

There is a sun only where the light scheme of the place has a day and a night, and only on open-air tiles, so houses and mines have none.

## Checking

`WorldLightMapTests` compares the map with the formula of the original. In Play Mode, wait from evening to morning in a town with each of the two options on and off, then go into a house and into a mine: neither has a sun.
