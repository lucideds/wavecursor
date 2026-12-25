using System;
using System.Globalization;

namespace WaveCursor
{
    /// <summary>
    /// Trail, click-effect and press options. They change live, without a new trial: the helper gets them in the payload
    /// and later as "tune &lt;line&gt;". The line is fifteen whole numbers:
    /// life (ms), width (%), opacity (%), fade, style, hue, rainbow, click, click colour,
    /// click size (%), click length (ms), click opacity (%), buttons, pressed size (% or 0 for off),
    /// trail colour.
    /// </summary>
    internal sealed class TrailTune
    {
        public const int Fields = 15;
        public const int MinOpacity = 10, MaxOpacity = 200, MinFade = 1, MaxFade = 3;
        public const int StyleAuto = 0, StyleDots = 1, StyleRibbon = 2;
        public const int ClickOff = 0, ClickRing = 1, ClickPulse = 2, ClickBurst = 3, ClickDouble = 4;
        public const int DefaultClickSize = 100, MinClickSize = 50, MaxClickSize = 250;
        public const int DefaultClickLength = 350, MinClickLength = 150, MaxClickLength = 1000;
        public const int DefaultClickOpacity = 100, MinClickOpacity = 10, MaxClickOpacity = 100;
        public const int ButtonsBoth = 0, ButtonsPrimary = 1, ButtonsAll = 2;
        public const int ShrinkOff = 0, DefaultShrink = 80, MinShrink = 50, MaxShrink = 95;
        public const int DefaultGrow = 130, MinGrow = 105, MaxGrow = 150; // osu! grows a cursor to 130 %

        public int Life = CursorTrail.DefaultLife;     // ms
        public int Width = CursorTrail.DefaultWidth;   // % of osu!wave's width
        public int Opacity = 100;                      // % of osu!wave's opacity
        public int Fade = 2;                           // 1 gentle, 2 normal (osu!wave), 3 quick
        public int Style = StyleAuto;                  // skin texture if there is one, else dots; or dots; or ribbon
        public int Hue;                                // degrees, applied to the texture, and to the pink of dots and ribbon without a TrailRgb
        public bool Rainbow;                           // older parts of the trail move round the colour wheel
        public int Click = ClickOff;                   // effect drawn where a mouse button goes down
        public int ClickRgb = -1;                      // its colour as 0xRRGGBB, or -1 for the newest trail colour
        public int ClickSize = DefaultClickSize;       // % of the normal reach (0.8 × the cursor size)
        public int ClickLength = DefaultClickLength;   // ms the effect lasts
        public int ClickOpacity = DefaultClickOpacity; // % of its normal opacity
        public int Buttons = ButtonsBoth;              // which buttons count as a press: left and right, the primary one, or all three
        public int Shrink = ShrinkOff;                 // the pointer's size while a button is held (%, over 100 to grow), or 0 to leave it alone
        public int TrailRgb = -1;                      // the dots' and ribbon's colour as 0xRRGGBB, or -1 for pink turned by Hue

        public bool IsValid()
        {
            return Life >= CursorTrail.MinLife && Life <= CursorTrail.MaxLife &&
                   Width >= CursorTrail.MinWidth && Width <= CursorTrail.MaxWidth &&
                   Opacity >= MinOpacity && Opacity <= MaxOpacity && Fade >= MinFade && Fade <= MaxFade &&
                   Style >= StyleAuto && Style <= StyleRibbon && Hue >= CursorRenderer.MinHue && Hue <= CursorRenderer.MaxHue &&
                   Click >= ClickOff && Click <= ClickDouble && ClickRgb >= -1 && ClickRgb <= 0xFFFFFF &&
                   ClickSize >= MinClickSize && ClickSize <= MaxClickSize &&
                   ClickLength >= MinClickLength && ClickLength <= MaxClickLength &&
                   ClickOpacity >= MinClickOpacity && ClickOpacity <= MaxClickOpacity &&
                   Buttons >= ButtonsBoth && Buttons <= ButtonsAll &&
                   TrailRgb >= -1 && TrailRgb <= 0xFFFFFF &&
                   (Shrink == ShrinkOff || Shrink >= MinShrink && Shrink <= MaxShrink || Shrink >= MinGrow && Shrink <= MaxGrow);
        }

        public override string ToString()
        {
            return string.Join(" ", Life, Width, Opacity, Fade, Style, Hue, Rainbow ? 1 : 0, Click, ClickRgb,
                ClickSize, ClickLength, ClickOpacity, Buttons, Shrink, TrailRgb);
        }

        /// <summary>Anything but fifteen in-range whole numbers is an error.</summary>
        public static TrailTune Parse(string line)
        {
            string[] parts = (line ?? "").Split(' ');
            if (parts.Length != Fields) throw new ArgumentException("tune");
            var n = new int[Fields];
            for (int i = 0; i < Fields; i++)
                if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) throw new ArgumentException("tune");
            if (n[6] != 0 && n[6] != 1) throw new ArgumentException("tune");
            var tune = new TrailTune
            {
                Life = n[0], Width = n[1], Opacity = n[2], Fade = n[3], Style = n[4], Hue = n[5], Rainbow = n[6] == 1, Click = n[7], ClickRgb = n[8],
                ClickSize = n[9], ClickLength = n[10], ClickOpacity = n[11], Buttons = n[12], Shrink = n[13], TrailRgb = n[14],
            };
            if (!tune.IsValid()) throw new ArgumentException("tune");
            return tune;
        }

        public TrailTune Clone() { return (TrailTune)MemberwiseClone(); }

        /// <summary>The helper polls the mouse buttons for a click effect or a pointer that shrinks or grows.</summary>
        public bool WatchesButtons { get { return Click != ClickOff || Shrink != ShrinkOff; } }

        public bool SameLook(TrailTune other)
        {
            return Width == other.Width && Opacity == other.Opacity && Fade == other.Fade && Style == other.Style &&
                   Hue == other.Hue && Rainbow == other.Rainbow && TrailRgb == other.TrailRgb;
        }
    }
}
