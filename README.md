# Random Select Minus

A Slay the Spire 2 mod that adds a tickbox under each character portrait. The **Random** pick only rolls between ticked characters, so you can untick a character to take them out of the random roll.

- Works on the Standard and Blitz character select screens (the Random portrait) and the Custom Run **Randomize** button.
- With everything ticked (or nothing ticked) the game behaves exactly as unmodded.
- Unticked characters are saved in `excluded_characters.cfg` next to the mod's DLL.

## Multiplayer

The manifest sets `affects_gameplay: false`, so players without the mod can still join you.

In the unmodded game, a Random pick is sent to every player as "Random", and each player's game rolls it from the shared seed when the run starts. This mod resolves your Random to a real character on your machine and sends it like a normal pick:

| Role | When the pick is made |
|---|---|
| Singleplayer | At run start |
| Host | Just before the run-start message is sent |
| Client | When you press Ready. Unready returns you to Random. |

Your own screen keeps showing Random until the run starts and the reveal plays. Other players may see your pick after you ready up as a client.

When some characters are unticked, the pick uses its own roll instead of the run seed, and it never touches the game's seeded random number generators.

## Build and install

Requires the .NET 9 SDK.

```
dotnet build -c Release
```

The build assumes the repo is cloned at `<game folder>\mods_src\RandomSelectMinus`. If it's somewhere else, pass `-p:GameDir="<game folder>"`. The build copies only `RandomSelectMinus.dll` and `RandomSelectMinus.json` into `<game folder>\mods\RandomSelectMinus\`. Copy only those files: the game treats every `.json` file in a mod folder as a mod manifest.
