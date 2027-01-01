using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Phase-6 shared zero-UGUI Hi8 liquid-glass UI skin generator (allocated once, zero per-frame GC).
    /// Produces crisp SDF anti-aliased 9-slice rounded panels, amber active frames, glowing amber CTAs,
    /// dashed empty-slot borders, pill toggles, thin thumbstick rings, slider knobs, and VHS noise strips.
    /// </summary>
    public sealed class UnlistedUiSkin
    {
        public static readonly Color ColPhosphor = new Color(0.910f, 0.894f, 0.847f, 1f); // #E8E4D8
        public static readonly Color ColDimWhite = new Color(0.541f, 0.525f, 0.478f, 1f); // #8A867A
        public static readonly Color ColAmber = new Color(0.784f, 0.573f, 0.180f, 1f);    // #C8922E
        public static readonly Color ColAmberBright = new Color(0.898f, 0.663f, 0.231f, 1f); // #E5A93B
        public static readonly Color ColRecRed = new Color(0.839f, 0.220f, 0.180f, 1f);   // #D6382E
        public static readonly Color ColStopBlue = new Color(0.110f, 0.137f, 0.420f, 1f); // #1C236B
        public static readonly Color ColOffBlack = new Color(0.043f, 0.043f, 0.035f, 1f); // #0B0B09

        public static Action<Rect, float, float, float> FrostPanelHook;
        public static Action ClearFrostHook;

        private static UnlistedUiSkin _shared;
        public static UnlistedUiSkin Shared => _shared ?? (_shared = new UnlistedUiSkin());

        public Texture2D White;
        public Texture2D StopBlue;
        public Texture2D GlassCard;      // 18px radius frosted card rim
        public Texture2D GlassCardAmber; // 14px radius amber-rimmed update/CTA card
        public Texture2D DarkCard;       // 10px radius rounded mode/unit card
        public Texture2D AmberCard;      // 10px radius amber-outlined active card
        public Texture2D DashedSlot;     // 10px radius dashed EMPTY SLOT card
        public Texture2D BtnDark;        // 8px radius subtle dark glass button
        public Texture2D BtnAmberOutline;// 8px radius amber-outline button
        public Texture2D BtnAmberSolid;  // 8px radius solid glowing amber CTA
        public Texture2D PillDark;       // Full pill OFF toggle
        public Texture2D PillAmber;      // Full pill ON amber-outline toggle
        public Texture2D MenuAmberGrad;  // Left-to-right fading amber selection bar
        public Texture2D RecDot;         // Crisp crimson dot w/ soft halo
        public Texture2D AmberDot;       // Small amber mic-on dot
        public Texture2D ThumbOuter;     // Delicate double-ring thumbstick outer circle
        public Texture2D ThumbKnob;      // Translucent hollow-look thumbstick knob
        public Texture2D SliderKnob;     // Round glowing amber slider knob
        public Texture2D SoftGlow;       // Warm radial amber glow halo behind primary CTAs
        public Texture2D VhsNoiseStrip;  // Bottom static snow band for VCR STOP screens
        public Texture2D ScanlineTile;   // 1-draw-call repeating scanline overlay for STOP screens

        public GUIStyle BoxGlassCard;
        public GUIStyle BoxDarkCard;
        public GUIStyle BoxAmberCard;
        public GUIStyle BoxDashedSlot;
        public GUIStyle BoxGlassAmber;
        public GUIStyle BtnDarkStyle;
        public GUIStyle BtnAmberOutlineStyle;
        public GUIStyle BtnAmberSolidStyle;
        public GUIStyle PillDarkStyle;
        public GUIStyle PillAmberStyle;

        private UnlistedUiSkin()
        {
            White = MakeSolid(Color.white);
            StopBlue = MakeSolid(ColStopBlue);

            GlassCard = MakeRoundedTex(64, 18f, new Color(0.075f, 0.072f, 0.060f, 0.70f), new Color(0.39f, 0.37f, 0.33f, 0.85f), 1.6f, false);
            GlassCardAmber = MakeRoundedTex(64, 14f, new Color(0.070f, 0.066f, 0.055f, 0.80f), new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.90f), 1.8f, false);
            DarkCard = MakeRoundedTex(48, 10f, new Color(0.16f, 0.15f, 0.13f, 0.62f), new Color(0.45f, 0.43f, 0.39f, 0.65f), 1.5f, false);
            AmberCard = MakeRoundedTex(48, 10f, new Color(0.46f, 0.33f, 0.10f, 0.44f), new Color(ColAmberBright.r, ColAmberBright.g, ColAmberBright.b, 0.98f), 2.2f, false);
            DashedSlot = MakeRoundedTex(64, 10f, new Color(0.09f, 0.085f, 0.072f, 0.28f), new Color(0.40f, 0.38f, 0.34f, 0.85f), 1.8f, true);
            BtnDark = MakeRoundedTex(40, 8f, new Color(0.15f, 0.14f, 0.12f, 0.68f), new Color(0.48f, 0.46f, 0.41f, 0.75f), 1.5f, false);
            BtnAmberOutline = MakeRoundedTex(40, 8f, new Color(0.30f, 0.22f, 0.08f, 0.28f), new Color(ColAmberBright.r, ColAmberBright.g, ColAmberBright.b, 0.95f), 1.8f, false);
            BtnAmberSolid = MakeAmberSolidTex(40, 9f);
            PillDark = MakeRoundedTex(36, 17f, new Color(0.13f, 0.125f, 0.11f, 0.65f), new Color(0.48f, 0.46f, 0.41f, 0.78f), 1.6f, false);
            PillAmber = MakeRoundedTex(36, 17f, new Color(0.36f, 0.26f, 0.09f, 0.32f), new Color(ColAmberBright.r, ColAmberBright.g, ColAmberBright.b, 0.95f), 1.8f, false);

            MenuAmberGrad = MakeHorizontalAmberGrad(128, 8);
            RecDot = MakeGlowDot(32, ColRecRed, true);
            AmberDot = MakeGlowDot(24, ColAmberBright, false);
            ThumbOuter = MakeRingTex(160, 74f, 2.2f, 52f, 1.4f, new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, 0.55f));
            ThumbKnob = MakeFilledCircleBorderTex(96, 36f, new Color(0.88f, 0.86f, 0.80f, 0.20f), new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, 0.55f), 2.2f);
            SliderKnob = MakeGlowDot(32, ColAmberBright, true);
            SoftGlow = MakeSoftRectGlow(64, ColAmberBright);
            VhsNoiseStrip = MakeVhsNoiseTex(256, 20);
            ScanlineTile = MakeScanlineTileTex();

            BoxGlassCard = Make9SliceBox(GlassCard, 22, ColPhosphor);
            BoxGlassAmber = Make9SliceBox(GlassCardAmber, 18, ColPhosphor);
            BoxDarkCard = Make9SliceBox(DarkCard, 14, ColPhosphor);
            BoxAmberCard = Make9SliceBox(AmberCard, 14, ColPhosphor);
            BoxDashedSlot = Make9SliceBox(DashedSlot, 14, ColDimWhite);
            BtnDarkStyle = Make9SliceBox(BtnDark, 12, ColPhosphor);
            BtnAmberOutlineStyle = Make9SliceBox(BtnAmberOutline, 12, ColAmberBright);
            BtnAmberSolidStyle = Make9SliceBox(BtnAmberSolid, 12, ColOffBlack);
            PillDarkStyle = Make9SliceBox(PillDark, 17, ColDimWhite);
            PillAmberStyle = Make9SliceBox(PillAmber, 17, ColAmberBright);
        }

        private float _lastAppliedScale = -1f;

        /// <summary>
        /// Phase-6b fix: Scales ALL 9-slice button/pill/slot GUIStyle fonts proportionally so mobile
        /// 2400x1080 text is razor-crisp and never stuck at Unity's default 12px!
        /// </summary>
        public void ApplyScale(float sc)
        {
            if (Mathf.Abs(sc - _lastAppliedScale) < 0.01f) return;
            _lastAppliedScale = sc;
            BoxDarkCard.fontSize = Mathf.RoundToInt(20f * sc);
            BoxAmberCard.fontSize = Mathf.RoundToInt(20f * sc);
            BoxDashedSlot.fontSize = Mathf.RoundToInt(18f * sc);
            BtnDarkStyle.fontSize = Mathf.RoundToInt(18f * sc);
            BtnAmberOutlineStyle.fontSize = Mathf.RoundToInt(19f * sc);
            BtnAmberSolidStyle.fontSize = Mathf.RoundToInt(19f * sc);
            PillDarkStyle.fontSize = Mathf.RoundToInt(16f * sc);
            PillAmberStyle.fontSize = Mathf.RoundToInt(16f * sc);
        }

        public static void RequestFrost(Rect guiRect, float cornerPx, float darkTintAlpha, float blurStrength)
        {
            FrostPanelHook?.Invoke(guiRect, cornerPx, darkTintAlpha, blurStrength);
        }

        public static void ClearFrost()
        {
            ClearFrostHook?.Invoke();
        }

        public void DrawGlowingAmberButton(Rect r, string label, GUIStyle textStyle)
        {
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.42f);
            GUI.DrawTexture(new Rect(r.x - 10f, r.y - 8f, r.width + 20f, r.height + 16f), SoftGlow);
            GUI.color = prev;

            GUI.Box(r, GUIContent.none, BtnAmberSolidStyle);
            Color prevC = textStyle.normal.textColor;
            TextAnchor prevA = textStyle.alignment;
            textStyle.alignment = TextAnchor.MiddleCenter;
            textStyle.normal.textColor = ColOffBlack;
            GUI.Label(r, label, textStyle);
            textStyle.alignment = prevA;
            textStyle.normal.textColor = prevC;
        }

        public bool ButtonGlowingAmber(Rect r, string label, GUIStyle textStyle)
        {
            DrawGlowingAmberButton(r, label, textStyle);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        public void DrawStopBlueBackdrop(float w, float h)
        {
            GUI.DrawTexture(new Rect(0f, 0f, w, h), StopBlue);
            Color prev = GUI.color;
            float t = Time.unscaledTime;

            // Single tiled draw call instead of 216+ per-frame DrawTexture calls!
            GUI.color = new Color(1f, 1f, 1f, 1f);
            GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), ScanlineTile, new Rect(0f, 0f, 1f, h / 5f));

            float bandA = Mathf.Repeat(t * 0.08f, 1f) * h;
            float bandB = Mathf.Repeat(t * 0.045f + 0.52f, 1f) * h;
            GUI.color = new Color(0.88f, 0.90f, 1f, 0.055f);
            GUI.DrawTexture(new Rect(0f, bandA, w, 18f), White);
            GUI.color = new Color(0.88f, 0.90f, 1f, 0.04f);
            GUI.DrawTexture(new Rect(0f, bandB, w, 9f), White);

            // Crisp animated white VHS head-switching snow strip along bottom edge
            float stripH = Mathf.Clamp(h * 0.042f, 22f, 44f);
            float uShift = Mathf.Repeat(Mathf.Floor(t * 18f) * 0.31f, 1f);
            GUI.color = new Color(1f, 1f, 1f, 0.88f);
            GUI.DrawTextureWithTexCoords(new Rect(0f, h - stripH, w, stripH), VhsNoiseStrip, new Rect(uShift, 0f, 2.2f, 1f));
            GUI.color = prev;
        }

        public float DrawAmberSlider(Rect trackRect, float t01, float knobSize)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0.45f, 0.43f, 0.39f, 0.65f);
            GUI.DrawTexture(trackRect, White);
            GUI.color = ColAmberBright;
            GUI.DrawTexture(new Rect(trackRect.x, trackRect.y, trackRect.width * Mathf.Clamp01(t01), trackRect.height), White);
            GUI.color = prev;

            float kx = trackRect.x + trackRect.width * Mathf.Clamp01(t01);
            float ky = trackRect.center.y;
            GUI.DrawTexture(new Rect(kx - knobSize * 0.5f, ky - knobSize * 0.5f, knobSize, knobSize), SliderKnob);

            Rect hit = new Rect(trackRect.x - 10f, trackRect.center.y - knobSize * 0.95f, trackRect.width + 20f, knobSize * 1.9f);
            Event ev = Event.current;
            if (ev != null && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag) && hit.Contains(ev.mousePosition))
            {
                float nt = Mathf.Clamp01((ev.mousePosition.x - trackRect.x) / Mathf.Max(1f, trackRect.width));
                ev.Use();
                return nt;
            }
            return t01;
        }

        private static GUIStyle Make9SliceBox(Texture2D tex, int border, Color textColor)
        {
            GUIStyle s = new GUIStyle(GUI.skin.box)
            {
                border = new RectOffset(border, border, border, border),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(14, 14, 4, 4)
            };
            s.normal.background = tex;
            s.normal.textColor = textColor;
            return s;
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Color[] px = { c, c, c, c };
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        private static Texture2D MakeRoundedTex(int s, float radius, Color fill, Color border, float borderW, bool dashed)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float half = s * 0.5f - 1.5f;
            float r = Mathf.Min(radius, half - 1f);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) - s * 0.5f) - (half - r);
                    float dy = Mathf.Abs((y + 0.5f) - s * 0.5f) - (half - r);
                    float ox = Mathf.Max(dx, 0f);
                    float oy = Mathf.Max(dy, 0f);
                    float sdf = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;

                    float fillA = Mathf.Clamp01(0.5f - sdf);
                    float borderBand = Mathf.Clamp01(0.5f - (sdf)) * Mathf.Clamp01(sdf + borderW + 0.5f);
                    if (dashed && borderBand > 0.01f)
                    {
                        float p = (x + y) % 10f;
                        if (Mathf.Abs(y - s * 0.5f) > half - borderW - 2f) p = x % 10f;
                        else if (Mathf.Abs(x - s * 0.5f) > half - borderW - 2f) p = y % 10f;
                        if (p > 5.5f) borderBand = 0f;
                    }

                    Color c = new Color(fill.r, fill.g, fill.b, fill.a * fillA);
                    if (borderBand > 0.01f)
                    {
                        float ba = border.a * borderBand;
                        c = Color.Lerp(c, new Color(border.r, border.g, border.b, 1f), ba);
                        c.a = Mathf.Max(c.a, ba);
                    }
                    t.SetPixel(x, y, c);
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeAmberSolidTex(int s, float radius)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float half = s * 0.5f - 1.5f;
            float r = Mathf.Min(radius, half - 1f);
            Color top = new Color(0.92f, 0.70f, 0.25f, 1f);
            Color bot = new Color(0.79f, 0.55f, 0.16f, 1f);
            Color rim = new Color(0.98f, 0.82f, 0.44f, 0.9f);
            for (int y = 0; y < s; y++)
            {
                Color fill = Color.Lerp(bot, top, y / (float)(s - 1));
                for (int x = 0; x < s; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) - s * 0.5f) - (half - r);
                    float dy = Mathf.Abs((y + 0.5f) - s * 0.5f) - (half - r);
                    float sdf = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f)) + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;
                    float a = Mathf.Clamp01(0.5f - sdf);
                    float edge = a * Mathf.Clamp01(sdf + 1.5f);
                    Color c = Color.Lerp(fill, rim, edge * 0.65f);
                    c.a = a;
                    t.SetPixel(x, y, c);
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeHorizontalAmberGrad(int w, int h)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                float a = Mathf.Lerp(0.86f, 0.10f, Mathf.Pow(u, 0.82f));
                Color c = new Color(ColAmber.r, ColAmber.g, ColAmber.b, a);
                for (int y = 0; y < h; y++) t.SetPixel(x, y, c);
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeGlowDot(int s, Color core, bool glow)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float half = s * 0.5f;
            float r = glow ? s * 0.30f : s * 0.42f;
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                    float coreA = Mathf.Clamp01(r + 0.7f - d);
                    float haloA = glow ? Mathf.Clamp01(1f - (d / half)) * 0.35f : 0f;
                    Color c = new Color(core.r, core.g, core.b, Mathf.Clamp01(coreA + haloA));
                    t.SetPixel(x, y, c);
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeRingTex(int s, float rOuter, float wOuter, float rInner, float wInner, Color col)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Vector2 mid = new Vector2(s * 0.5f, s * 0.5f);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), mid);
                    float aOut = Mathf.Clamp01(wOuter * 0.5f + 0.7f - Mathf.Abs(d - rOuter));
                    float aIn = Mathf.Clamp01(wInner * 0.5f + 0.7f - Mathf.Abs(d - rInner)) * 0.45f;
                    t.SetPixel(x, y, new Color(col.r, col.g, col.b, col.a * Mathf.Max(aOut, aIn)));
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeFilledCircleBorderTex(int s, float r, Color fill, Color rim, float rimW)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Vector2 mid = new Vector2(s * 0.5f, s * 0.5f);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), mid);
                    float inside = Mathf.Clamp01(r + 0.7f - d);
                    float band = inside * Mathf.Clamp01(d - (r - rimW) + 0.7f);
                    Color c = new Color(fill.r, fill.g, fill.b, fill.a * inside);
                    if (band > 0.01f)
                    {
                        c = Color.Lerp(c, rim, band);
                        c.a = Mathf.Max(c.a, rim.a * band);
                    }
                    t.SetPixel(x, y, c);
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeSoftRectGlow(int s, Color col)
        {
            Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
            {
                float ny = Mathf.Abs((y + 0.5f) / s - 0.5f) * 2f;
                for (int x = 0; x < s; x++)
                {
                    float nx = Mathf.Abs((x + 0.5f) / s - 0.5f) * 2f;
                    float d = Mathf.Clamp01(Mathf.Max(nx, ny));
                    float a = Mathf.Pow(1f - d, 2.2f);
                    t.SetPixel(x, y, new Color(col.r, col.g, col.b, a));
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeScanlineTileTex()
        {
            Texture2D t = new Texture2D(1, 5, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            Color line = new Color(0.75f, 0.80f, 0.96f, 0.035f);
            t.SetPixel(0, 0, line);
            t.SetPixel(0, 1, Color.clear);
            t.SetPixel(0, 2, Color.clear);
            t.SetPixel(0, 3, Color.clear);
            t.SetPixel(0, 4, Color.clear);
            t.Apply();
            return t;
        }

        private static Texture2D MakeVhsNoiseTex(int w, int h)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            System.Random rng = new System.Random(1998);
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                float edgeFade = Mathf.Clamp01((1f - v) * 1.45f);
                for (int x = 0; x < w; x++)
                {
                    double r = rng.NextDouble();
                    float streak = r > 0.72 ? (float)(r - 0.65) * 2.8f : (float)r * 0.14f;
                    float a = Mathf.Clamp01(streak * edgeFade);
                    t.SetPixel(x, y, new Color(0.95f, 0.96f, 1f, a));
                }
            }
            t.Apply();
            return t;
        }
    }
}
