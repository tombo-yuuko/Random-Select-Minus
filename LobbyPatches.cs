using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;

namespace RandomSelectMinus;

/// <summary>
/// How vanilla handles Random: the lobby entry stays as RandomCharacter, and when the run begins every
/// machine rolls it in StartRunLobby.BeginRunLocally from the shared seed. Filtering that roll locally
/// would make machines disagree about your character and break multiplayer sync.
///
/// Instead, the local player's Random is swapped for a concrete, filtered pick before anyone else
/// needs to know, using the same "I changed my character" path a normal pick uses. Your own screen
/// keeps showing Random everywhere and the reveal animation plays when the run starts.
///
///   Singleplayer: right before BeginRunLocally (after vanilla saves preferred-ascension prefs).
///   Host:         right before BeginRunForAllPlayers sends the start message, so it's never visible.
///   Client:       when pressing Ready, because the host may start the run as soon as it gets the ready
///                 message. Only the message is sent; your own lobby data stays Random, so nothing on
///                 your screen gives it away. Other players can see the pick while you wait. Unready
///                 puts you back on Random for everyone.
///
/// If every character is checked (or none are), nothing is touched and vanilla behaviour applies.
/// </summary>
[HarmonyPatch(typeof(StartRunLobby))]
internal static class LobbyPatches
{
    private static readonly AccessTools.FieldRef<StartRunLobby, bool> IsBeginningRun =
        AccessTools.FieldRefAccess<StartRunLobby, bool>("_isBeginningRun");

    /// <summary>Client lobbies where we swapped Random for a concrete pick on Ready.</summary>
    private static readonly ConditionalWeakTable<StartRunLobby, object> ResolvedOnReady = new();

    [HarmonyPrefix]
    [HarmonyPatch("BeginRunLocally")]
    private static void BeginRunLocallyPrefix(StartRunLobby __instance)
    {
        if (__instance.NetService.Type == NetGameType.Singleplayer)
        {
            TryResolveLocalRandom(__instance, out _);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch("BeginRunForAllPlayers")]
    private static void BeginRunForAllPlayersPrefix(StartRunLobby __instance)
    {
        if (__instance.NetService.Type == NetGameType.Host && !IsBeginningRun(__instance))
        {
            TryResolveLocalRandom(__instance, out _);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(StartRunLobby.SetReady))]
    private static void SetReadyPrefix(StartRunLobby __instance, bool ready)
    {
        if (__instance.NetService.Type != NetGameType.Client || IsBeginningRun(__instance))
        {
            return;
        }

        // As a client, the pick is only SENT; our own lobby entry deliberately stays RandomCharacter.
        // SetReady refreshes our own lobby card from that entry, so writing the pick into it would
        // reveal it on our own screen. The local entry is replaced by the host's authoritative player
        // list (LobbyBeginRunMessage) when the run starts, which is also when the reveal plays.
        if (ready)
        {
            if (IsLocalRandom(__instance) && RollFiltered(__instance) is { } pick)
            {
                ResolvedOnReady.AddOrUpdate(__instance, pick);
                // Sent before SetReady's own message; both are reliable and ordered, so the host
                // always applies the character change before it sees us as ready.
                Broadcast(__instance, pick);
            }
        }
        else if (ResolvedOnReady.TryGetValue(__instance, out _))
        {
            ResolvedOnReady.Remove(__instance);
            Broadcast(__instance, ModelDb.Character<RandomCharacter>());
            Log.Info($"[{ModEntry.Id}] Unready: back to Random.");
        }
    }

    /// <summary>Singleplayer / host: swap our own Random entry for a filtered pick.</summary>
    private static bool TryResolveLocalRandom(StartRunLobby lobby, out CharacterModel? pick)
    {
        pick = null;
        if (!IsLocalRandom(lobby))
        {
            return false;
        }
        pick = RollFiltered(lobby);
        if (pick == null)
        {
            return false;
        }
        SetLocalEntry(lobby, pick);
        return true;
    }

    private static bool IsLocalRandom(StartRunLobby lobby)
    {
        int idx = lobby.Players.FindIndex(p => p.id == lobby.NetService.NetId);
        return idx >= 0 && lobby.Players[idx].character is RandomCharacter;
    }

    private static CharacterModel? RollFiltered(StartRunLobby lobby)
    {
        CharacterModel? pick = Settings.PickFiltered(ModelDb.AllCharacters.ToList(), c => c);
        if (pick != null)
        {
            // Goes to the game log only; nothing on screen.
            Log.Info($"[{ModEntry.Id}] Random resolved to {pick.Id.Entry} ({lobby.NetService.Type}). Excluded: {Settings.Describe()}");
        }
        return pick;
    }

    /// <summary>
    /// Edits the lobby entry directly instead of via ChangeCharacter, so the local UI isn't told and
    /// keeps showing Random.
    /// </summary>
    private static void SetLocalEntry(StartRunLobby lobby, CharacterModel character)
    {
        int idx = lobby.Players.FindIndex(p => p.id == lobby.NetService.NetId);
        if (idx < 0)
        {
            return;
        }
        StartRunLobbyPlayer entry = lobby.Players[idx];
        entry.character = character;
        lobby.Players[idx] = entry;
    }

    private static void Broadcast(StartRunLobby lobby, CharacterModel character)
    {
        lobby.NetService.SendMessage(new LobbyPlayerChangedCharacterMessage
        {
            character = character,
            isRotatingDread = false,
        });
    }
}
