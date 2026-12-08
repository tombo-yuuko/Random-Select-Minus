using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;

namespace RandomSelectMinus;

/// <summary>
/// Remembers which characters are unchecked (excluded from Random). Stores exclusions rather than
/// inclusions so that characters added by future patches or mods default to checked.
/// Saved as plain text, one character id per line, in the game's user data folder
/// (%APPDATA%\SlayTheSpire2\mod_configs\RandomSelectMinus.cfg), not next to the DLL: Steam owns the
/// Workshop folder and may replace it on update or verify, which would reset everyone's ticks.
/// </summary>
internal static class Settings
{
    private static readonly HashSet<string> Excluded = new(StringComparer.Ordinal);

    private static string FilePath => Path.Combine(OS.GetUserDataDir(), "mod_configs", ModEntry.Id + ".cfg");

    /// <summary>Where 1.0.0-1.1.0 kept the file: next to the mod's DLL.</summary>
    private static string? LegacyFilePath
    {
        get
        {
            string? dir = Path.GetDirectoryName(typeof(Settings).Assembly.Location);
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "excluded_characters.cfg");
        }
    }

    public static bool IsIncluded(CharacterModel character) => !Excluded.Contains(character.Id.Entry);

    public static void SetIncluded(CharacterModel character, bool included)
    {
        bool changed = included ? Excluded.Remove(character.Id.Entry) : Excluded.Add(character.Id.Entry);
        if (changed)
        {
            Save();
        }
    }

    /// <summary>
    /// Picks a random character from the checked subset of <paramref name="pool"/>.
    /// Returns null when the mod should stay out of the way and let the game do its vanilla roll:
    /// everything is checked (nothing to filter) or nothing is checked (nothing to pick from).
    /// Uses its own RNG so it never consumes any of the game's seeded RNG streams.
    /// </summary>
    public static T? PickFiltered<T>(IReadOnlyList<T> pool, Func<T, CharacterModel> characterOf) where T : class
    {
        List<T> allowed = pool.Where(x => IsIncluded(characterOf(x))).ToList();
        if (allowed.Count == 0 || allowed.Count == pool.Count)
        {
            return null;
        }
        return allowed[Random.Shared.Next(allowed.Count)];
    }

    public static string Describe() => Excluded.Count == 0 ? "(none)" : string.Join(", ", Excluded.OrderBy(x => x));

    public static void Load()
    {
        if (File.Exists(FilePath))
        {
            ReadInto(FilePath);
            return;
        }

        // One-time migration from the old next-to-the-DLL location. The old file is left in place;
        // it's ignored from now on.
        if (LegacyFilePath is { } legacy && File.Exists(legacy) && ReadInto(legacy))
        {
            Save();
            Log.Info($"[{ModEntry.Id}] Moved settings from {legacy} to {FilePath}.");
        }
    }

    private static bool ReadInto(string path)
    {
        try
        {
            foreach (string line in File.ReadAllLines(path))
            {
                string id = line.Trim();
                if (id.Length > 0 && !id.StartsWith('#'))
                {
                    Excluded.Add(id);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModEntry.Id}] Failed to read {path}: {ex}");
            return false;
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath,
                new[] { "# Characters unchecked in Random Select Minus (one id per line)." }
                    .Concat(Excluded.OrderBy(x => x)));
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModEntry.Id}] Failed to write {FilePath}: {ex}");
        }
    }
}
