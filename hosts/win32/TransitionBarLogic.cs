using Microsoft.UI.Xaml.Controls;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

/// <summary>
/// The T-bar state machine and preset resolution shared by the main window and the switcher
/// window. Both windows own the same controls and flags; keeping the rules here means the two
/// can no longer drift apart (the switcher used to skip <see cref="TransitionCatalog.ApplyKindDefaults"/>).
/// </summary>
internal static class TransitionBarLogic
{
    /// <summary>The preset the T-bar uses, falling back to a cut when the session has none.</summary>
    public static TransitionPreset Preset(IReadOnlyList<TransitionPreset> presets, int index)
    {
        if (presets.Count == 0)
            return new TransitionPreset { Kind = MixerNative.TransitionCut, Swap = true };
        var preset = presets[Math.Clamp(index, 0, presets.Count - 1)];
        TransitionCatalog.ApplyKindDefaults(preset);
        return preset;
    }

    /// <summary>Runs a preset: a cut, or the preset's own auto transition.</summary>
    public static void Fire(MixingUnitEntry unit, TransitionPreset preset)
    {
        if (preset.Kind == MixerNative.TransitionCut || preset.DurationValue <= 1)
            MixerApply.Cut(unit.Id, preset.Swap);
        else
            preset.ApplyAuto(unit.Id, unit);
    }

    /// <summary>
    /// Applying the mix while the operator drags. Reaching the end commits with a cut (the mix
    /// is already complete), and the bar is pinned at 1 until the pointer is released.
    /// </summary>
    public static void OnValueChanged(
        double value,
        Slider bar,
        MixingUnitEntry unit,
        IReadOnlyList<TransitionPreset> presets,
        int presetIndex,
        ref bool latching,
        ref bool locked)
    {
        if (latching)
            return;
        if (locked)
        {
            if (value < 1)
            {
                latching = true;
                bar.Value = 1;
                latching = false;
            }
            return;
        }
        var mix = (float)value;
        if (mix >= 0.999f)
        {
            locked = true;
            latching = true;
            bar.Value = 1;
            latching = false;
            MixerApply.Cut(unit.Id, Preset(presets, presetIndex).Swap);
            return;
        }
        MixerApply.SetMix(unit.Id, mix, Preset(presets, presetIndex));
    }

    /// <summary>Release: return the bar to 0 and unlock it.</summary>
    public static void Finish(Slider bar, ref bool latching, ref bool locked)
    {
        if (!locked)
            return;
        latching = true;
        bar.Value = 0;
        latching = false;
        locked = false;
    }
}
