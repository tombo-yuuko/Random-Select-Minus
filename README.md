# Random Select Minus

A Slay the Spire 2 mod to enhance random selection.  Adds a checkbox under each character portrait in character select, the **Random** pick only rolls between checked characters.  Uncheck a character to remove them from the random roll.

- Works with the Random portrait on the Standard, Blitz, and Custom character select screens.
- Adds a Random portrait to the Custom Run screen, which has none in the base game. The Custom Run **Randomize** button also follows the checks.
- Hidden in Dread mode, which can't take a Random character.
- With everything ticked (or nothing ticked) the game behaves exactly as unmodded.
- Unticked characters are saved in `%APPDATA%\SlayTheSpire2\mod_configs\RandomSelectMinus.cfg`, so they survive Workshop updates.

## Multiplayer

The manifest sets `affects_gameplay: false`, so players without the mod can still join you.

In the unmodded game, a Random pick is sent to every player as "Random", and each player's game rolls it from the shared seed when the run starts. This mod resolves your Random to a real character on your machine and sends it like a normal pick:

| Role | When the pick is made |
|---|---|
| Singleplayer | At run start |
| Host | Just before the run-start message is sent |
| Client | When you press Ready. Unready returns you to Random. |

Your own screen keeps showing Random until the run starts and the reveal plays. Other players may see your pick after you ready up as a client.

When some characters are unchecked, the pick uses its own roll instead of the run seed, and it never touches the game's seeded random number generators.

## Build and install

Requires the .NET 9 SDK.

```
dotnet build -c Release
```

## Publishing to the Steam Workshop

`tools/WorkshopUploader` uploads through your running Steam client, using the Steamworks.NET and `steam_api64.dll` that ship with the game. It doesn't need SteamCMD or your Steam password.

1. Run `dotnet build -c Release`. The uploader refuses to run if any source file is newer than the built DLL.
2. Check that `workshop/preview.png` (square, under 1 MB) and `workshop/description.txt` (Steam BBCode) are up to date.
3. With Steam running and signed in to the account that owns the game, run:

```
dotnet run --project tools/WorkshopUploader -- --dry-run
dotnet run --project tools/WorkshopUploader -- --note "What changed"
```

The first upload creates the item as **private** and writes its ID to `workshop/published_id.txt`; commit that file so later uploads update the same item. When you're ready, run the uploader with `--visibility public`. On later uploads, visibility only changes when you pass `--visibility` (private, friends, unlisted or public). The item title and version come from `RandomSelectMinus.json`, so bump `version` there for each release.

The build assumes the repo is cloned at `<game folder>\mods_src\RandomSelectMinus`. If it's somewhere else, pass `-p:GameDir="<game folder>"`. The build copies only `RandomSelectMinus.dll` and `RandomSelectMinus.json` into `<game folder>\mods\RandomSelectMinus\`. Copy only those files: the game treats every `.json` file in a mod folder as a mod manifest.
