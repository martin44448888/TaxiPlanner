# Taxi Planner

A Cities: Skylines II code mod that adds an info view showing whether your taxis are in the right places.

- **Paradox Mods:** https://mods.paradoxplaza.com/mods/167951/Windows
- **Forum thread:** https://forum.paradoxplaza.com/forum/threads/taxi-planner-see-where-your-taxis-are-needed-info-view.1950397/

To play with it, subscribe on Paradox Mods. This repository is the source code.

![The Taxi Planner view](TaxiPlanner/Properties/Screenshots/01-city-overview.jpg)

## What it does

- **Taxi depots** colored by how much of their fleet is out, with separate rows for depots with a call centre and stand-only depots.
- **Taxi stands** with a halo colored by how long people wait there, bigger the more people are waiting.
- **Phone calls**: a column for each person phoning for a taxi, and fading marks for earlier calls, served or given up.
- **Suggested stand spots** where calls pile up with no stand nearby.
- **Stand and depot lists**, worst first. Click one to go there.
- **Count an area**: hold Ctrl and drag a box for its own numbers.
- **Hover readout** for any depot or stand, with lines to where its taxis work.
- Nothing is stored in the save; safe to add or remove at any time.

## Under the hood

The mod only reads the game's data. It doesn't replace or patch any game system.

- `TaxiStats.cs`: reads the game's taxi data into two small tables, depots and stands, about once a second.
- `TaxiCalls.cs`: the memory of phone calls. It starts empty when a city loads.
- `TaxiSuggest.cs`: finds places where a stand would likely help.
- `TaxiColorSystem.cs`: puts the colors on the buildings right after the game's `ObjectColorSystem`.
- `TaxiHaloSystem.cs`: what is drawn on the ground: halos, calls and suggested spots.
- `TaxiAreaSystem.cs`: the box selection. `TaxiTooltipSystem.cs`: the hover readout.
- `TaxiInfoview.cs`: creates the view in the game's info view menu.
- `UI/TaxiPlanner.mjs`: the panel, written by hand, so there is no UI build step.

## Building

1. Install the Cities: Skylines II modding toolchain from the game (Options › Modding).
2. Open `TaxiPlanner.slnx` in Visual Studio 2022 (17.13 or newer) or later.
3. Build. The toolchain copies the build into the game's local `Mods` folder.

## License

MIT, see [LICENSE](LICENSE). Feel free to learn from it or reuse it.

This mod was created with the assistance of AI.
