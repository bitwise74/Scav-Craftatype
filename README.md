# Scav Craftatype

> [!WARNING]
> This mod is in beta and still has numerous bugs. Back up saves and expect things to break.

Crafting calculator and auto-craft assistant for **Casualties: Unknown**.

Press `F6` in a run. Search for a craftable item or liquid. The right panel shows:

- every raw material needed for one craft of the selected result,
- liquid amounts in mL,
- condition floors, e.g. `(>= 90% condition)`,
- reusable tools and quality requirements,
- warnings for cycles and consumed quality ingredients.

## Install

1. Install BepInEx 5 x64 into the game folder.
2. Install CUCoreLib into `BepInEx/plugins/`.
3. Grab `ScavCraftatype.dll` from the Releases page and put it in `BepInEx/plugins/ScavCraftatype/`.

## What is implemented

- Live recipe graph from `Recipes.recipes`, so vanilla, modded, and future recipes work without a hand-written recipe table.
- Cheapest-recipe selection using a tunable raw-item cost table.
- Shared intermediate aggregation, recipe yields, liquid mL, condition floors, reusable tools.
- CUCoreLib UI (`CUCoreUI`) with game-style sprites and fonts.
- Planner core is independent of Unity and covered by console tests.

## Craft everything

The **Craft everything** button builds the full dependency chain, checks that all raw materials and tools are available, then crafts each step in order. If any step is above the player's INT, it first shows a Continue/Cancel warning with the affected recipes and the 50% failure risk. It stops if a craft fails.

## Source choices

The calculator starts from the **base recipe**: direct ingredients are shown as materials, and craftable intermediates are not expanded by default. Each intermediate appears under **SOURCES** with a `Gather` checkbox. Checked keeps it as a base material, unchecked expands it into its recipe. Hover the checkbox for the explanation. Existing intermediates are netted out before their recipe is expanded.

Quality tools are resolved to concrete items and included in the totals with `have/need`: cutting resolves to flimsy knife, low hammering to stick, higher hammering to makeshift digging tool, nails to nails, firestarter to firestarter, heat source to campfire. Any item with the required quality counts, not only the suggestion. Unresolved qualities fall back to the cheapest provider.

## Build

Requirements:

- Casualties: Unknown full release, with BepInEx 5 x64 installed.
- `CUCoreLib.dll` in `BepInEx/plugins/`.
- .NET SDK.

The game's assemblies and CUCoreLib are not shipped with this repo, because they are the game's own code. Compiling the mod therefore requires a legal copy of the game installed. CI only runs the planner tests, and the release DLL is built locally from a full install.

On Linux/Proton, BepInEx needs this Steam launch option once:

```text
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

Set the game path if auto-detection misses it:

```xml
<!-- vars.targets -->
<ManualBaseGamePath>/path/to/Casualties Unknown</ManualBaseGamePath>
```

Build:

```bash
dotnet build src/ScavCraftatype.Mod/ScavCraftatype.Mod.csproj
```

The DLL is copied to `BepInEx/plugins/ScavCraftatype/`.

To build and publish a GitHub release in one go, with `gh` authenticated:

```bash
./release.sh v0.1.0
```

## Raw-item costs

Costs only affect recipe choice and queue ordering. The built-in table is a seed. Override it next to the DLL in `costs.json`:

```json
{
  "plasticchunk": 1,
  "rawcopper": 3,
  "circuitboard": 3,
  "titaniumsheet": 4
}
```

Lower is easier. Missing items default to tier `2`.

## Planner tests

```bash
dotnet run --project tests/ScavCraftatype.Tests/ScavCraftatype.Tests.csproj
```

Covers shared-material aggregation, recipe yields, liquid goals, condition floors, reusable tools, cycles, and recipe choice.
