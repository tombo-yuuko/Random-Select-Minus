using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Blitz;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;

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
/// Custom Run has no Random portrait; its Randomize button picks a character immediately (local only,
/// so already multiplayer-safe). Filter that pick the same way.
/// </summary>
[HarmonyPatch(typeof(NCustomRunScreen))]
internal static class CustomRunScreenPatches
{
    [HarmonyPostfix]
    [HarmonyPatch("InitCharacterButtons")]
    private static void InitPostfix(Control ____charButtonContainer) =>
        Checkboxes.Attach(____charButtonContainer, randomButton: null, skipLocked: true, visible: true);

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
