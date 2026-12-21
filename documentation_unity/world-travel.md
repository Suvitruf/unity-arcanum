# Maps and travel

Press **M** to open the map. Route planning is available on the matching overland map outside a mapped town. In town you can inspect the town and continent views. Selecting a known destination for a teleport spell uses a separate selection mode.

## Building a route

`WorldMapWindow.Route.cs` accepts up to 30 waypoints. It checks bounds and nearby known areas before asking `WmapPath` for a path from the previous sector. The final tile must also be a valid landing. Removing a waypoint from the middle recalculates the following leg. Town markers and [optional notes](gameplay-options.md) are independent of these path steps.

`ArcanumSectorDemo.WorldTravel.cs` handles arrival and encounters. The overland path uses sectors. Local movement uses tile costs in `ArcanumSectorDemo.RouteCosts.cs`, including known traps, fire and lighting while prowling. [Terrain streaming](terrain-rendering.md) loads the nearby sectors and transfers mobile actors between them.

## Checking a change

Run `WmapPathTests`, `WmapViewTests`, `WmapZoomTests`, `TownMapTests`, `RouteCostsTests` and `MapNotesTests`. In Play Mode, leave a town, plot three points and remove the middle one. Check the new leg, then travel, save and reload. Verify the destination, party and map notes. Compare both lens settings independently of wheel zoom.
