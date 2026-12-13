# Scav Craftatype
<p align="center">
  <img width="250" height="250" alt="image" src="https://github.com/user-attachments/assets/bd04cdba-29bc-4687-8656-4d4ab2e603b7" />
</p>

> [!WARNING]
> This mod is in beta and still has numerous bugs. Back up saves and expect things to break.

Mod that adds a crafting material cost calculator and an auto-crafting system
<img width="1319" height="841" alt="image" src="https://github.com/user-attachments/assets/1b7975b3-ca42-443d-9a79-a8821e354e1e" />
It will show what materials you're missing and allow you to pick which ones you're gonna craft and which ones you're gonna gather (for example you probably want to find a lightbulb for a flashlight instead of crafting one).<br>
Once you gather everything you can instantly craft the target item with one button
Demo:

https://github.com/user-attachments/assets/a03ef14c-d620-4fba-bb57-a797f2b8b89f

## Install

1. Install BepInEx 5 x64 into the game folder.
2. Install CUCoreLib into `BepInEx/plugins/`.
3. Grab `ScavCraftatype.dll` from the Releases page and put it in `BepInEx/plugins/ScavCraftatype/`.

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

More nerd documentation soon™
