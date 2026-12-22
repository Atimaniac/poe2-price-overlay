using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Poe2Overlay
{
    /// <summary>Colours, fonts and drawing helpers of the "Evaluate" window (game-like item card).</summary>
    static class Theme
    {
        public static readonly Color WindowBg = Color.FromArgb(17, 17, 17);
        public static readonly Color TitleBg = Color.FromArgb(24, 24, 24);
        public static readonly Color CardBg = Color.FromArgb(10, 10, 10);
        public static readonly Color BoxBg = Color.FromArgb(21, 20, 19);
        public static readonly Color Border = Color.FromArgb(58, 54, 48);
        public static readonly Color BorderLight = Color.FromArgb(84, 78, 68);
        public static readonly Color Text = Color.FromArgb(222, 220, 214);
        public static readonly Color Dim = Color.FromArgb(127, 127, 127);
        public static readonly Color Faint = Color.FromArgb(88, 88, 88);
        public static readonly Color Gold = Color.FromArgb(200, 168, 104);
        public static readonly Color GoldDark = Color.FromArgb(110, 88, 52);
        public static readonly Color Augmented = Color.FromArgb(136, 136, 255);
        public static readonly Color Highlight = Color.FromArgb(68, 68, 68);
        public static readonly Color Green = Color.FromArgb(70, 200, 90);
        public static readonly Color Red = Color.FromArgb(230, 72, 72);
        public static readonly Color Orange = Color.FromArgb(232, 140, 50);
        public static readonly Color Purple = Color.FromArgb(110, 92, 170);
        public static readonly Color InputBg = Color.FromArgb(34, 34, 34);

        static string serif;

        /// <summary>The game uses Fontin SmallCaps; with it missing a classic serif is used (small caps are emulated).</summary>
        public static string SerifName
        {
            get
            {
                if (serif != null) return serif;
                var names = new InstalledFontCollection().Families.Select(f => f.Name).ToList();
                serif = new[] { "Fontin SmallCaps", "Fontin", "Palatino Linotype", "Georgia" }.FirstOrDefault(names.Contains) ?? "Times New Roman";
                return serif;
            }
        }

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        public static Font Serif(float size, FontStyle style = FontStyle.Regular) { return Get(SerifName, size, style); }
        public static Font Ui(float size, FontStyle style = FontStyle.Regular) { return Get("Segoe UI", size, style); }

        static Font Get(string name, float size, FontStyle style)
        {
            var key = name + size + style;
            Font f;
            if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(name, size, style, GraphicsUnit.Pixel);
            return f;
        }

        public static Color RarityColor(string r)
        {
            switch (r)
            {
                case "Unique": return Color.FromArgb(175, 96, 37);
                case "Rare": return Color.FromArgb(255, 255, 119);
                case "Magic": return Color.FromArgb(136, 136, 255);
                case "Gem": return Color.FromArgb(27, 162, 155);
                case "Currency": return Color.FromArgb(170, 158, 130);
                default: return Color.FromArgb(200, 200, 200);
            }
        }

        /// <summary>Frame colour of the name plate.</summary>
        public static Color FrameColor(string r)
        {
            switch (r)
            {
                case "Unique": return Color.FromArgb(175, 110, 50);
                case "Rare": return Color.FromArgb(190, 160, 90);
                case "Magic": return Color.FromArgb(96, 96, 190);
                case "Gem": return Color.FromArgb(27, 140, 135);
                case "Currency": return Color.FromArgb(150, 138, 110);
                default: return Color.FromArgb(140, 140, 140);
            }
        }

        public static Color ModColor(string type)
        {
            switch (type)
            {
                case "fractured": return Color.FromArgb(162, 145, 98);
                case "desecrated": return Color.FromArgb(214, 100, 100);
                case "crafted": case "enchant": return Color.FromArgb(184, 218, 242);
                case "augment": return Color.FromArgb(150, 150, 160);
                case "pseudo": return Color.FromArgb(230, 190, 100);
                default: return Augmented;
            }
        }

        public static string RarityPl(string r)
        {
            switch (r)
            {
                case "Normal": return "Normalny";
                case "Magic": return "Magiczny";
                case "Rare": return "Rzadki";
                case "Unique": return "Unikatowy";
                case "Gem": return "Klejnot umiejętności";
                case "Currency": return "Waluta";
                default: return r;
            }
        }

        public static void HighQuality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        // ---- small caps (like the game tooltips) ---------------------------------------------------

        static readonly StringFormat Typo = MakeTypo();
        static StringFormat MakeTypo()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        /// <summary>Splits text into runs: capitals / digits / symbols at full size, lower case letters as smaller capitals.</summary>
        static IEnumerable<KeyValuePair<string, bool>> Runs(string text)
        {
            int i = 0;
            // 0 = space, 1 = lower case (drawn as small capitals), 2 = anything else
            Func<char, int> kind = ch => char.IsWhiteSpace(ch) ? 0 : char.IsLower(ch) ? 1 : 2;
            while (i < text.Length)
            {
                int k = kind(text[i]);
                bool small = k == 1;
                int j = i;
                while (j < text.Length && kind(text[j]) == k) j++;
                yield return new KeyValuePair<string, bool>(small ? text.Substring(i, j - i).ToUpperInvariant() : text.Substring(i, j - i), small);
                i = j;
            }
        }

        static float SpaceW(float size) { return size * 0.3f; }

        public static float MeasureCaps(Graphics g, string text, float size)
        {
            if (SerifName.StartsWith("Fontin SmallCaps")) return g.MeasureString(text, Serif(size), PointF.Empty, Typo).Width;
            float w = 0;
            foreach (var r in Runs(text)) w += r.Key.Trim().Length == 0 ? SpaceW(size) * r.Key.Length : g.MeasureString(r.Key, Serif(r.Value ? size * 0.8f : size), PointF.Empty, Typo).Width;
            return w;
        }

        /// <summary>Draws text in small caps with its baseline at y + size.</summary>
        public static void DrawCaps(Graphics g, string text, float x, float y, float size, Color color)
        {
            using (var b = new SolidBrush(color))
            {
                if (SerifName.StartsWith("Fontin SmallCaps")) { g.DrawString(text, Serif(size), b, x, y, Typo); return; }
                foreach (var r in Runs(text))
                {
                    if (r.Key.Trim().Length == 0) { x += SpaceW(size) * r.Key.Length; continue; }
                    var f = Serif(r.Value ? size * 0.8f : size);
                    float dy = r.Value ? size * 0.2f * 0.9f : 0; // align baselines
                    g.DrawString(r.Key, f, b, x, y + dy, Typo);
                    x += g.MeasureString(r.Key, f, PointF.Empty, Typo).Width;
                }
            }
        }

        public static void DrawCapsCentered(Graphics g, string text, RectangleF r, float size, Color color)
        {
            var w = MeasureCaps(g, text, size);
            DrawCaps(g, text, r.X + (r.Width - w) / 2, r.Y + (r.Height - size * 1.25f) / 2, size, color);
        }

        public static string Ellipsis(Graphics g, string text, float size, float maxW)
        {
            if (MeasureCaps(g, text, size) <= maxW) return text;
            while (text.Length > 3 && MeasureCaps(g, text + "…", size) > maxW) text = text.Substring(0, text.Length - 1);
            return text.TrimEnd() + "…";
        }

        // ---- shapes -------------------------------------------------------------------------------------

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Color fill, Color? border = null)
        {
            using (var p = Round(r, rad))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border.HasValue) using (var pen = new Pen(border.Value)) g.DrawPath(pen, p);
            }
        }

        /// <summary>The item name plate: dark bar with a double frame and curled ornaments, like the game.</summary>
        public static void DrawNamePlate(Graphics g, RectangleF r, string rarity)
        {
            var frame = FrameColor(rarity);
            var dark = Color.FromArgb(frame.R / 3, frame.G / 3, frame.B / 3);
            using (var b = new LinearGradientBrush(r, Color.FromArgb(46, 40, 30), Color.FromArgb(20, 18, 14), LinearGradientMode.Vertical))
                g.FillRectangle(b, r);
            using (var p = new Pen(frame, 1.4f)) g.DrawRectangle(p, r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var p = new Pen(Color.FromArgb(150, dark), 1f)) g.DrawRectangle(p, r.X + 3, r.Y + 3, r.Width - 6, r.Height - 6);
            using (var p = new Pen(frame, 1.2f))
            using (var b = new SolidBrush(frame))
            {
                foreach (var left in new[] { true, false })
                {
                    float cy = r.Y + r.Height / 2;
                    float cx = left ? r.X + 12 : r.Right - 12;
                    float s = left ? 1 : -1;
                    // ornament: a curl (circle with a tail) and a small diamond
                    g.DrawEllipse(p, cx - 5, cy - 5, 10, 10);
                    g.FillEllipse(b, cx - 1.8f, cy - 1.8f, 3.6f, 3.6f);
                    g.DrawArc(p, left ? cx - 5 : cx - 1, cy - 9, 6, 8, left ? 180 : 270, 90);
                    float dx = cx + 10 * s;
                    g.FillPolygon(b, new[] { new PointF(dx, cy - 3), new PointF(dx + 3 * s, cy), new PointF(dx, cy + 3), new PointF(dx - 3 * s, cy) });
                    using (var thin = new Pen(Color.FromArgb(120, frame), 1f))
                        g.DrawLine(thin, dx + 4 * s, cy, dx + 16 * s, cy);
                }
            }
        }

        public static void Separator(Graphics g, float x1, float x2, float y)
        {
            using (var b = new LinearGradientBrush(new PointF(x1, y), new PointF(x2, y), Color.Transparent, Color.Transparent))
            {
                var blend = new ColorBlend { Colors = new[] { Color.FromArgb(0, 120, 110, 90), Color.FromArgb(150, 120, 110, 90), Color.FromArgb(0, 120, 110, 90) }, Positions = new[] { 0f, 0.5f, 1f } };
                b.InterpolationColors = blend;
                using (var p = new Pen(b, 1)) g.DrawLine(p, x1, y, x2, y);
            }
        }

        // ---- icons drawn with lines (no image files) ---------------------------------------------

        public static void IconScales(Graphics g, float x, float y, Color c)
        {
            using (var p = new Pen(c, 1.3f))
            {
                g.DrawLine(p, x + 7, y + 1, x + 7, y + 13);
                g.DrawLine(p, x + 1, y + 3, x + 13, y + 3);
                g.DrawLine(p, x + 4, y + 13, x + 10, y + 13);
                g.DrawArc(p, x - 0.5f, y + 4, 5, 5, 0, 180);
                g.DrawArc(p, x + 9.5f, y + 4, 5, 5, 0, 180);
                g.DrawLine(p, x + 1, y + 3, x - 0.5f, y + 6.5f); g.DrawLine(p, x + 1, y + 3, x + 4.5f, y + 6.5f);
                g.DrawLine(p, x + 13, y + 3, x + 9.5f, y + 6.5f); g.DrawLine(p, x + 13, y + 3, x + 14.5f, y + 6.5f);
            }
        }

        public static void IconGear(Graphics g, float cx, float cy, Color c)
        {
            using (var b = new SolidBrush(c))
            using (var path = new GraphicsPath())
            {
                const int teeth = 8;
                for (int i = 0; i < teeth * 2; i++)
                {
                    double a = Math.PI * i / teeth;
                    double a2 = Math.PI * (i + 1) / teeth;
                    float rad = i % 2 == 0 ? 7.5f : 5.6f;
                    path.AddLine(cx + (float)(rad * Math.Cos(a)), cy + (float)(rad * Math.Sin(a)), cx + (float)(rad * Math.Cos(a2)), cy + (float)(rad * Math.Sin(a2)));
                }
                path.CloseFigure();
                path.AddEllipse(cx - 2.6f, cy - 2.6f, 5.2f, 5.2f);
                path.FillMode = FillMode.Alternate;
                g.FillPath(b, path);
            }
        }

        public static void IconClose(Graphics g, float cx, float cy, Color c)
        {
            using (var p = new Pen(c, 1.3f)) { g.DrawLine(p, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(p, cx - 5, cy + 5, cx + 5, cy - 5); }
        }

        public static void IconRefresh(Graphics g, float cx, float cy, Color c)
        {
            using (var p = new Pen(c, 1.4f))
            {
                g.DrawArc(p, cx - 5, cy - 5, 10, 10, -60, 300);
                var tip = new PointF(cx + 2.5f, cy - 4.3f);
                g.DrawLine(p, tip.X, tip.Y, tip.X + 3.2f, tip.Y - 1.4f);
                g.DrawLine(p, tip.X, tip.Y, tip.X + 1.2f, tip.Y + 3.2f);
            }
        }

        public static void IconEye(Graphics g, float cx, float cy, Color c)
        {
            using (var p = new Pen(c, 1.2f))
            using (var b = new SolidBrush(c))
            {
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(cx - 7, cy, cx - 3, cy - 5, cx + 3, cy - 5, cx + 7, cy);
                    path.AddBezier(cx + 7, cy, cx + 3, cy + 5, cx - 3, cy + 5, cx - 7, cy);
                    g.DrawPath(p, path);
                }
                g.FillEllipse(b, cx - 2.2f, cy - 2.2f, 4.4f, 4.4f);
            }
        }

        public static void IconLock(Graphics g, float x, float y, Color c, bool open)
        {
            using (var p = new Pen(c, 1.2f))
            {
                g.DrawRectangle(p, x, y + 5, 8, 6);
                if (open) g.DrawArc(p, x + 3.5f, y - 0.5f, 6, 8, 180, 180);
                else g.DrawArc(p, x + 1, y, 6, 8, 180, 180);
            }
        }

        public static void IconChevron(Graphics g, float cx, float cy, Color c, bool up)
        {
            using (var p = new Pen(c, 1.3f))
            {
                float d = up ? -2 : 2;
                g.DrawLines(p, new[] { new PointF(cx - 4, cy - d), new PointF(cx, cy + d), new PointF(cx + 4, cy - d) });
            }
        }

        public static void IconExchange(Graphics g, float cx, float cy, Color c)
        {
            using (var p = new Pen(c, 1.2f))
            {
                g.DrawLine(p, cx - 6, cy - 2, cx + 6, cy - 2); g.DrawLine(p, cx + 6, cy - 2, cx + 3, cy - 5);
                g.DrawLine(p, cx + 6, cy + 2, cx - 6, cy + 2); g.DrawLine(p, cx - 6, cy + 2, cx - 3, cy + 5);
            }
        }

        /// <summary>Diamond radio button (◇ / ◆) of the profile row.</summary>
        public static void Diamond(Graphics g, float cx, float cy, Color c, bool on)
        {
            var pts = new[] { new PointF(cx, cy - 5), new PointF(cx + 5, cy), new PointF(cx, cy + 5), new PointF(cx - 5, cy) };
            using (var p = new Pen(c, 1.1f)) g.DrawPolygon(p, pts);
            if (on)
            {
                var inner = new[] { new PointF(cx, cy - 2.6f), new PointF(cx + 2.6f, cy), new PointF(cx, cy + 2.6f), new PointF(cx - 2.6f, cy) };
                using (var b = new SolidBrush(c)) g.FillPolygon(b, inner);
            }
        }
    }

    /// <summary>Currency icons from the trade site's CDN, cached in bin\cache\icons.</summary>
    static class Icons
    {
        public static GameData Data;
        public static event Action Loaded;
        static readonly Dictionary<string, Image> images = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Control ui;

        public static void Init(Control uiThread) { ui = uiThread; }

        /// <summary>The icon, or null while it downloads (Loaded fires when it arrives).</summary>
        public static Image Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (images)
            {
                Image img;
                if (images.TryGetValue(id, out img)) return img;
                if (pending.Contains(id)) return null;
                pending.Add(id);
            }
            Task.Run(() => Load(id));
            return null;
        }

        static void Load(string id)
        {
            Image img = null;
            try
            {
                var dir = Path.Combine(GameData.CacheDir, "icons");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, string.Concat(id.Split(Path.GetInvalidFileNameChars())) + ".png");
                string url;
                if (!File.Exists(file) && Data != null && Data.ExchangeImageById.TryGetValue(id, out url))
                {
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "poe2-price-overlay/1.1";
                        wc.DownloadFile(url, file + ".tmp");
                    }
                    if (File.Exists(file)) File.Delete(file);
                    File.Move(file + ".tmp", file);
                }
                if (File.Exists(file))
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var src = Image.FromStream(fs))
                        img = new Bitmap(src);
            }
            catch { }
            lock (images) { images[id] = img; pending.Remove(id); }
            var ev = Loaded;
            if (img != null && ev != null && ui != null && ui.IsHandleCreated)
                try { ui.BeginInvoke(ev); } catch { }
        }
    }
}
