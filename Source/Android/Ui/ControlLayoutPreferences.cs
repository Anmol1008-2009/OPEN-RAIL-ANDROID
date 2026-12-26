#nullable enable

using Android.Content;

namespace Orts.Android.Ui;

/// <summary>
/// Persists customizable in-game touch HUD layout options matching mpvRx's player control customization.
/// </summary>
public static class ControlLayoutPreferences
{
    private const string KeyShowDyn = "hud_show_dyn_brake";
    private const string KeyShowEng = "hud_show_eng_brake";
    private const string KeyShowAux = "hud_show_aux_strip";
    private const string KeyShowPause = "hud_show_pause_pill";
    private const string KeyEmerHold = "hud_emer_hold_guard";
    private const string KeySwapSides = "hud_swap_power_brake";
    private const string KeyBorderless = "hud_borderless_controls";

    public static bool ShowDynamicBrake { get; set; } = true;
    public static bool ShowEngineBrake { get; set; } = true;
    public static bool ShowAuxStrip { get; set; } = true;
    public static bool ShowPausePill { get; set; } = true;
    public static bool EmerHoldToTrigger { get; set; } = false;
    public static bool SwapPowerBrakeSides { get; set; } = false;
    public static bool BorderlessControls { get; set; } = false;

    public static void Load(Context ctx)
    {
        var p = ctx.GetSharedPreferences(MpvThemeEngine.PrefsName, FileCreationMode.Private);
        if (p == null) return;
        ShowDynamicBrake = p.GetBoolean(KeyShowDyn, true);
        ShowEngineBrake = p.GetBoolean(KeyShowEng, true);
        ShowAuxStrip = p.GetBoolean(KeyShowAux, true);
        ShowPausePill = p.GetBoolean(KeyShowPause, true);
        EmerHoldToTrigger = p.GetBoolean(KeyEmerHold, false);
        SwapPowerBrakeSides = p.GetBoolean(KeySwapSides, false);
        BorderlessControls = p.GetBoolean(KeyBorderless, false);
    }

    public static void Save(Context ctx)
    {
        var ed = ctx.GetSharedPreferences(MpvThemeEngine.PrefsName, FileCreationMode.Private)?.Edit();
        if (ed == null) return;
        ed.PutBoolean(KeyShowDyn, ShowDynamicBrake);
        ed.PutBoolean(KeyShowEng, ShowEngineBrake);
        ed.PutBoolean(KeyShowAux, ShowAuxStrip);
        ed.PutBoolean(KeyShowPause, ShowPausePill);
        ed.PutBoolean(KeyEmerHold, EmerHoldToTrigger);
        ed.PutBoolean(KeySwapSides, SwapPowerBrakeSides);
        ed.PutBoolean(KeyBorderless, BorderlessControls);
        ed.Apply();
    }
}
