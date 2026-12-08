using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Blitz;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Runs;

namespace RandomSelectMinus;

/// <summary>
/// Adds the "include in Random" tickbox under each character portrait, using the game's own tickbox
/// (the one in the settings and mod menus): an NTickbox Control with res://scenes/ui/tickbox.tscn
/// instanced inside it as %TickboxVisuals, built the same way the mod menu rows do it.
/// </summary>
internal static class Checkboxes
{
    private const string NodeName = "RandomSelectMinusCheck";
    private const string VisualsScene = "res://scenes/ui/tickbox.tscn";

    // The game's tickbox is authored at 64x64; shrink it to sit under the portrait.
    private const float NativeSize = 64f;
    private const float TickScale = 0.66f;
    // Distance from the portrait's bottom edge to the tickbox's centre.
    private const float CentreBelow = 22f;

    private static PackedScene? _visuals;

    public static void Attach(Control container, NCharacterSelectButton? randomButton, bool skipLocked, bool visible)
    {
        foreach (NCharacterSelectButton button in Buttons(container))
        {
            if (button == randomButton || button.GetNodeOrNull(NodeName) != null)
            {
                continue;
            }
            if (skipLocked && button.IsLocked)
            {
                continue;
            }

            CharacterModel character = button.Character;
            NTickbox? tick = CreateTickbox(visible);
            if (tick == null)
            {
                return; // scene missing (game update?) - logged, leave the screen untouched
            }

            // IsTicked can only be set after NTickbox._Ready has found its images.
            void ApplySaved() => tick.IsTicked = Settings.IsIncluded(character);
            tick.Toggled += t => Settings.SetIncluded(character, t.IsTicked);
            button.AddChild(tick);
            if (tick.IsNodeReady())
            {
                ApplySaved();
            }
            else
            {
                tick.Ready += ApplySaved;
            }
        }
    }

    private static NTickbox? CreateTickbox(bool visible)
    {
        _visuals ??= ResourceLoader.Load<PackedScene>(VisualsScene);
        if (_visuals == null)
        {
            Log.Error($"[{ModEntry.Id}] Couldn't load {VisualsScene}; no tickboxes added.");
            return null;
        }

        var tick = new NTickbox
        {
            Name = NodeName,
            FocusMode = Control.FocusModeEnum.None, // don't steal controller focus from the portraits
            MouseFilter = Control.MouseFilterEnum.Stop, // clicks don't fall through to the portrait
            TooltipText = "Include in Random",
            Visible = visible,
            // Centred horizontally, just below the portrait's bottom edge.
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = -NativeSize / 2f,
            OffsetRight = NativeSize / 2f,
            OffsetTop = CentreBelow - NativeSize / 2f,
            OffsetBottom = CentreBelow + NativeSize / 2f,
            PivotOffset = new Vector2(NativeSize / 2f, NativeSize / 2f),
            Scale = new Vector2(TickScale, TickScale),
        };

        // NTickbox finds its images via %TickboxVisuals, so the visuals must be a unique-named node
        // owned by the tickbox - exactly how the game's own scenes are set up.
        Control visuals = _visuals.Instantiate<Control>();
        visuals.Name = "TickboxVisuals";
        tick.AddChild(visuals);
        visuals.Owner = tick;
        visuals.UniqueNameInOwner = true;
        visuals.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        return tick;
    }

    public static void SetVisible(Control container, bool visible)
    {
        foreach (NCharacterSelectButton button in Buttons(container))
        {
            if (button.GetNodeOrNull<Control>(NodeName) is { } tick)
            {
                tick.Visible = visible;
            }
        }
    }

    public static IEnumerable<NCharacterSelectButton> Buttons(Control container) =>
        container.GetChildren().OfType<NCharacterSelectButton>();
}

/// <summary>Standard character select. Checkboxes show only while the Random portrait is available.</summary>
[HarmonyPatch(typeof(NCharacterSelectScreen))]
internal static class StandardScreenPatches
{
    [HarmonyPostfix]
    [HarmonyPatch("InitCharacterButtons")]
    private static void InitPostfix(Control ____charButtonContainer, NCharacterSelectButton ____randomCharacterButton) =>
        Checkboxes.Attach(____charButtonContainer, ____randomCharacterButton, skipLocked: false, visible: ____randomCharacterButton.Visible);

    [HarmonyPostfix]
    [HarmonyPatch("UpdateRandomCharacterVisibility")]
    private static void VisibilityPostfix(Control ____charButtonContainer, NCharacterSelectButton ____randomCharacterButton) =>
        Checkboxes.SetVisible(____charButtonContainer, ____randomCharacterButton.Visible);
}

/// <summary>Blitz mode has the same Random portrait and lobby flow as Standard.</summary>
[HarmonyPatch(typeof(NBlitzScreen))]
internal static class BlitzScreenPatches
{
    [HarmonyPostfix]
    [HarmonyPatch("InitCharacterButtons")]
    private static void InitPostfix(Control ____charButtonContainer, NCharacterSelectButton ____randomCharacterButton) =>
        Checkboxes.Attach(____charButtonContainer, ____randomCharacterButton, skipLocked: false, visible: ____randomCharacterButton.Visible);

    [HarmonyPostfix]
    [HarmonyPatch("UpdateRandomCharacterVisibility")]
    private static void VisibilityPostfix(Control ____charButtonContainer, NCharacterSelectButton ____randomCharacterButton) =>
        Checkboxes.SetVisible(____charButtonContainer, ____randomCharacterButton.Visible);
}

/// <summary>
/// Custom Run has no Random portrait in the base game, so we add one. Selecting it puts the lobby on
/// RandomCharacter exactly like the Standard screen does, so the existing LobbyPatches resolve it the
/// same way (filtered, multiplayer-safe, hidden until the run starts). The screen's Randomize button,
/// which picks a character immediately, is filtered too.
/// </summary>
[HarmonyPatch(typeof(NCustomRunScreen))]
internal static class CustomRunScreenPatches
{
    private const string RandomButtonName = "RandomSelectMinusRandom";
    private const string ButtonScene = "res://scenes/screens/char_select/char_select_button.tscn";

    private static readonly AccessTools.FieldRef<NCustomRunScreen, NCharacterSelectButton?> SelectedButton =
        AccessTools.FieldRefAccess<NCustomRunScreen, NCharacterSelectButton?>("_selectedButton");

    [HarmonyPostfix]
    [HarmonyPatch("InitCharacterButtons")]
    private static void InitPostfix(NCustomRunScreen __instance, Control ____charButtonContainer)
    {
        NCharacterSelectButton? random = AddRandomButton(__instance, ____charButtonContainer);
        Checkboxes.Attach(____charButtonContainer, random, skipLocked: true, visible: true);
    }

    private static NCharacterSelectButton? AddRandomButton(NCustomRunScreen screen, Control container)
    {
        if (container.GetNodeOrNull(RandomButtonName) != null)
        {
            return container.GetNode<NCharacterSelectButton>(RandomButtonName);
        }
        var scene = ResourceLoader.Load<PackedScene>(ButtonScene);
        if (scene == null)
        {
            Log.Error($"[{ModEntry.Id}] Couldn't load {ButtonScene}; no Random portrait in Custom Run.");
            return null;
        }

        var random = scene.Instantiate<NCharacterSelectButton>();
        random.Name = RandomButtonName;
        container.AddChild(random); // container is ready, so the button's _Ready runs here
        random.InitAsRandom(screen);
        if (random.IsLocked)
        {
            // Like Standard: Random needs every character unlocked. (Vanilla resolves it from all of them.)
            container.RemoveChild(random);
            random.QueueFree();
            return null;
        }

        // Slot it into left/right controller navigation after the last character.
        var chars = Checkboxes.Buttons(container).Where(b => b != random).ToList();
        if (chars.Count > 0)
        {
            NCharacterSelectButton last = chars[^1];
            last.FocusNeighborRight = random.GetPath();
            random.FocusNeighborLeft = last.GetPath();
            random.FocusNeighborTop = last.FocusNeighborTop;
        }
        random.FocusNeighborRight = random.GetPath();
        random.FocusNeighborBottom = random.GetPath();
        return random;
    }

    /// <summary>
    /// Selecting Random: same as vanilla SelectCharacter minus the character select sound, which doesn't
    /// exist for Random (the Standard screen skips it too).
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(nameof(NCustomRunScreen.SelectCharacter))]
    private static bool SelectCharacterPrefix(NCustomRunScreen __instance, NCharacterSelectButton charSelectButton,
        Control ____charButtonContainer, StartRunLobby? ____lobby, NCustomGameModeDropdown ____gameModeDropdown)
    {
        if (!charSelectButton.IsRandom || ____lobby == null)
        {
            return true;
        }
        SelectedButton(__instance) = charSelectButton;
        foreach (NCharacterSelectButton other in Checkboxes.Buttons(____charButtonContainer))
        {
            if (other != charSelectButton)
            {
                other.Deselect();
            }
        }
        ____lobby.SetLocalCharacter(charSelectButton.Character);
        ____gameModeDropdown.FocusNeighborBottom = charSelectButton.GetPath();
        return false;
    }

    /// <summary>
    /// Dread runs can't take a Random character (the game throws), so hide the portrait in Dread and
    /// move anyone sitting on it to a real character. Runs on host and clients.
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(nameof(NCustomRunScreen.GameModeChanged))]
    private static void GameModeChangedPostfix(Control ____charButtonContainer, StartRunLobby? ____lobby)
    {
        if (____lobby == null || ____charButtonContainer.GetNodeOrNull<NCharacterSelectButton>(RandomButtonName) is not { } random)
        {
            return;
        }
        bool allowed = ____lobby.GameMode != GameMode.Dread;
        random.Visible = allowed;
        if (!allowed && random.IsSelected)
        {
            Checkboxes.Buttons(____charButtonContainer).FirstOrDefault(b => !b.IsRandom && !b.IsLocked)?.Select();
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch("RandomizeLocalCharacter")]
    private static bool RandomizePrefix(Control ____charButtonContainer)
    {
        // Same pool vanilla uses: unlocked, non-random portraits.
        List<NCharacterSelectButton> pool = Checkboxes.Buttons(____charButtonContainer)
            .Where(b => !b.IsLocked && !b.IsRandom)
            .ToList();
        NCharacterSelectButton? pick = Settings.PickFiltered(pool, b => b.Character);
        if (pick == null)
        {
            return true; // all or none checked: vanilla roll
        }
        pick.Select();
        return false;
    }
}
