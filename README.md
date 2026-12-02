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

## Known limits

- Counts inventory and nearby craftable items within 10u, including container contents. Shows `have/need`, green when enough, red when not.
- No queue/step list yet. The planner already returns ordered `Plan.Steps`, UI display is next.
- Liquid total is shown, but container capacity and fill order are not planned yet.
- Consumed quality ingredients resolve to one concrete provider item, alternatives are not ranked by layer availability.
- Tested in-game on Linux/Proton: BepInEx loads the plugin, `F6` opens the UI, search and material rows work, and `[?]` tooltips render.

## Build

Requirements:

- Casualties: Unknown full release, with BepInEx 5 x64 installed.
- `CUCoreLib.dll` in `BepInEx/plugins/`.
- .NET SDK.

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
