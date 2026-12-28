namespace EntityVerticalTaskbar.Core;

/// <summary>What Windows allows right now, and the glass rules that follow from it (MyStandard WindowsGlassStandard.md).</summary>
public sealed record Look(bool LightTaskbar, bool LightApps, bool Transparency, bool HighContrast, bool Motion, int Build)
{
    public bool Glass => Transparency && !HighContrast && Build >= 22000;

    /// <summary>The backdrop actually drawn. Blur needs glass; high contrast forces solid. A plain see-through bar the user picked stays.</summary>
    public int Backdrop(BarConfig c) => HighContrast || (!Glass && c.Backdrop >= 2) ? 0 : c.Backdrop;

    /// <summary>0xRRGGBB (alpha ignored): the user's colour, else the theme token.</summary>
    public uint BarColour(BarConfig c) => c.ColourSet ? c.Colour : LightTaskbar ? 0xFFFFFFFF : 0xFF171F35;

    /// <summary>Alpha of the bar fill (solid, transparent) or of the acrylic tint.</summary>
    public byte BarAlpha(BarConfig c) => HighContrast || (!Glass && c.Backdrop >= 2) ? (byte)255 : (byte)(c.Opacity / 100.0 * c.Backdrop switch
    {
        0 => 255,
        1 => 0x40,
        _ => c.ColourSet ? 0xCC : LightTaskbar ? 0xB3 : 0xA8,
    });

    /// <summary>Whether a surface of this colour needs dark text.</summary>
    public static bool IsLight(uint rgb) => (((rgb >> 16) & 0xFF) * 299 + ((rgb >> 8) & 0xFF) * 587 + (rgb & 0xFF) * 114) / 1000 > 140;
}
