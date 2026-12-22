using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Poe2Overlay
{
    /// <summary>Double-buffered control painted by hand.</summary>
    class PaintBox : Control
    {
        public PaintBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.WindowBg;
            ForeColor = Theme.Text;
        }
    }

    // ---- dark menus ---------------------------------------------------------------------------------

    class DarkColors : ProfessionalColorTable
    {
        static readonly Color Bg = Color.FromArgb(28, 28, 28), Sel = Color.FromArgb(56, 52, 46), Line = Color.FromArgb(70, 66, 58);
        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color MenuBorder { get { return Line; } }
        public override Color MenuItemBorder { get { return Sel; } }
        public override Color MenuItemSelected { get { return Sel; } }
        public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
        public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
        public override Color SeparatorDark { get { return Line; } }
        public override Color SeparatorLight { get { return Bg; } }
        public override Color CheckBackground { get { return Color.FromArgb(70, 62, 46); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(90, 80, 58); } }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Faint;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using (var p = new Pen(Theme.Gold, 1.6f))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(p, new[] { new PointF(r.X + 3, r.Y + r.Height / 2f), new PointF(r.X + r.Width / 2f - 1, r.Bottom - 4), new PointF(r.Right - 3, r.Y + 4) });
            }
        }
    }

    static class DarkMenu
    {
        public static ContextMenuStrip Create()
        {
            return new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = true, Font = Theme.Ui(12f), BackColor = Color.FromArgb(28, 28, 28), ForeColor = Theme.Text };
        }
    }

    // ---- drop-down button (currency / offer type / listed) ----------------------------------------

    class DropButton : PaintBox
    {
        public class Choice { public string Id, Text, Icon; }
        public readonly List<Choice> Choices = new List<Choice>();
        public string Selected;
        public event Action Changed;
        public bool Small;
        bool hover;

        public DropButton() { Cursor = Cursors.Hand; }

        public void Add(string id, string text, string icon = null) { Choices.Add(new Choice { Id = id, Text = text, Icon = icon }); }

        Choice Current { get { return Choices.FirstOrDefault(c => c.Id == Selected) ?? Choices.FirstOrDefault(); } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var m = DarkMenu.Create();
            foreach (var c in Choices)
            {
                var choice = c;
                var mi = new ToolStripMenuItem(c.Text) { Checked = c.Id == Selected };
                var img = Icons.Get(c.Icon);
                if (img != null) mi.Image = img;
                mi.Click += (s, a) =>
                {
                    if (Selected == choice.Id) return;
                    Selected = choice.Id;
                    Invalidate();
                    var h = Changed;
                    if (h != null) h();
                };
                m.Items.Add(mi);
            }
            m.Closed += (s, a) => BeginInvoke(new Action(m.Dispose));
            m.Show(this, new Point(0, Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.WindowBg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, r, 3, hover ? Color.FromArgb(36, 35, 33) : Color.FromArgb(27, 26, 25), hover ? Theme.BorderLight : Theme.Border);
            var c = Current;
            float x = 8;
            if (c != null)
            {
                var img = Icons.Get(c.Icon);
                if (img != null) { g.DrawImage(img, x, (Height - 18) / 2f, 18, 18); x += 24; }
                var text = c.Text;
                var f = Theme.Ui(Small ? 11.5f : 12.5f);
                var max = Width - x - 22;
                while (text.Length > 3 && g.MeasureString(text, f).Width > max) text = text.Substring(0, text.Length - 2);
                if (text != c.Text) text = text.TrimEnd('.', ' ') + "…";
                TextRenderer.DrawText(g, text, f, new Rectangle((int)x, 0, (int)max + 4, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            }
            Theme.IconChevron(g, Width - 12, Height / 2f, Theme.Dim, false);
        }
    }

    // ---- listings table ------------------------------------------------------------------------------

    class ListingTable : PaintBox
    {
        public class Column
        {
            public string Title; public int Width; public bool Right;
            public Func<Listing, string> Text;
            public Column(string title, int width, bool right, Func<Listing, string> text) { Title = title; Width = width; Right = right; Text = text; }
        }

        public readonly List<Column> Columns = new List<Column>();
        public List<Listing> Rows = new List<Listing>();
        public bool ShowEye = true;
        public bool PriceColumn = true;          // first data column draws "amount × icon"
        public Func<Listing, double> PriceAmount = l => l.Amount;
        public Func<Listing, string> PriceCurrency = l => l.Currency;
        public string Empty = "";
        public bool Loading;
        public event Action<Listing> RowActivated;   // double click
        public event Action<Listing, Point> RowMenu;  // right click
        public event Action NeedMore;                 // scrolled to the bottom

        const int HeadH = 24, RowH = 22, EyeW = 26;
        int scroll, hover = -1;
        bool hoverEye;
        readonly ToolTip tip = new ToolTip { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 30000, UseAnimation = false, UseFading = false };
        Listing tipFor;

        public ListingTable() { BackColor = Theme.WindowBg; }

        public void SetRows(List<Listing> rows)
        {
            Rows = rows ?? new List<Listing>();
            scroll = 0;
            hover = -1;
            Loading = false;
            Invalidate();
        }

        public void Append(List<Listing> more)
        {
            Loading = false;
            Invalidate();
        }

        int VisibleRows { get { return Math.Max(1, (Height - HeadH) / RowH); } }
        int MaxScroll { get { return Math.Max(0, Rows.Count + (Loading ? 1 : 0) - VisibleRows); } }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int old = scroll;
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll - Math.Sign(e.Delta) * 3));
            if (scroll != old) { HideTip(); Invalidate(); }
            if (scroll >= MaxScroll && e.Delta < 0) { var h = NeedMore; if (h != null) h(); }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

        int RowAt(Point p)
        {
            if (p.Y < HeadH) return -1;
            int i = scroll + (p.Y - HeadH) / RowH;
            return i < Rows.Count ? i : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            bool eye = ShowEye && i >= 0 && e.X < EyeW + 4;
            if (i != hover || eye != hoverEye) { hover = i; hoverEye = eye; Invalidate(); }
            if (eye) ShowTip(Rows[i]); else HideTip();
            Cursor = eye ? Cursors.Help : (i >= 0 ? Cursors.Hand : Cursors.Default);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; HideTip(); Invalidate(); base.OnMouseLeave(e); }

        void ShowTip(Listing l)
        {
            if (tipFor == l) return;
            tipFor = l;
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(l.ItemName)) lines.Add(l.ItemName);
            if (l.Ilvl > 0) lines.Add("Poziom przedmiotu: " + l.Ilvl + (l.Corrupted ? "   ·   Skażony" : ""));
            if (l.ItemMods.Count > 0) { lines.Add("――――――――――"); lines.AddRange(l.ItemMods); }
            if (!string.IsNullOrEmpty(l.Note)) { lines.Add("――――――――――"); lines.Add("Notatka: " + l.Note); }
            var p = PointToClient(Cursor.Position);
            tip.Show(string.Join("\n", lines), this, p.X + 18, p.Y + 10);
        }

        void HideTip()
        {
            if (tipFor == null) return;
            tipFor = null;
            tip.Hide(this);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            if (i >= 0) { var h = RowActivated; if (h != null) h(Rows[i]); }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            if (e.Button == MouseButtons.Right && i >= 0) { var h = RowMenu; if (h != null) h(Rows[i], e.Location); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Theme.WindowBg);
            var f = Theme.Ui(12f);
            var fh = Theme.Ui(11.5f, FontStyle.Bold);

            // header
            Theme.FillRound(g, new RectangleF(0, 0, Width - 1, HeadH), 3, Color.FromArgb(36, 35, 33));
            int x = ShowEye ? EyeW : 4;
            var flex = Width - x - Columns.Sum(c => c.Width) - 8;
            for (int c = 0; c < Columns.Count; c++)
            {
                var col = Columns[c];
                int w = col.Width + (col.Width == 0 ? flex : 0);
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | (col.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
                if (c == 0 && PriceColumn)
                {
                    // "↑ Price": sorted cheapest first
                    TextRenderer.DrawText(g, "↑", f, new Rectangle(x, 0, 18, HeadH), Theme.Dim, TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, col.Title, fh, new Rectangle(x, 0, w - 6, HeadH), Theme.Text, flags);
                }
                else TextRenderer.DrawText(g, col.Title, fh, new Rectangle(x, 0, w - 6, HeadH), Theme.Text, flags);
                x += w;
            }

            if (Rows.Count == 0)
            {
                TextRenderer.DrawText(g, Loading ? "Ładuję…" : Empty, f, new Rectangle(0, HeadH + 6, Width, RowH * 2), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
                return;
            }

            int y = HeadH + 2;
            for (int i = scroll; i < Rows.Count && y < Height; i++, y += RowH)
            {
                var l = Rows[i];
                if (i == hover) Theme.FillRound(g, new RectangleF(1, y, Width - 3, RowH - 1), 3, Color.FromArgb(40, 39, 37));
                else if (i % 2 == 1) using (var zebra = new SolidBrush(Color.FromArgb(20, 20, 20))) g.FillRectangle(zebra, 1, y, Width - 3, RowH - 1);
                x = 4;
                if (ShowEye)
                {
                    Theme.IconEye(g, 13, y + RowH / 2f, i == hover && hoverEye ? Theme.Text : Theme.Dim);
                    x = EyeW;
                }
                var color = l.Corrupted ? Color.FromArgb(214, 100, 100) : Theme.Text;
                for (int c = 0; c < Columns.Count; c++)
                {
                    var col = Columns[c];
                    int w = col.Width + (col.Width == 0 ? flex : 0);
                    var cell = new Rectangle(x, y, w - 6, RowH);
                    if (c == 0 && PriceColumn)
                    {
                        var cur = PriceCurrency(l);
                        if (cur == null) TextRenderer.DrawText(g, "—", f, cell, Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                        else
                        {
                            var img = Icons.Get(cur);
                            int iconW = 20;
                            var amount = PriceService.Fmt(PriceAmount(l)) + " ×" + (img == null ? " " + PriceService.Short(cur) : "");
                            var tr = new Rectangle(cell.X, cell.Y, cell.Width - (img != null ? iconW : 0), cell.Height);
                            TextRenderer.DrawText(g, amount, f, tr, color, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                            if (img != null) g.DrawImage(img, cell.Right - iconW + 2, y + 2, 18, 18);
                        }
                    }
                    else
                    {
                        var t = col.Text(l) ?? "";
                        var cc = c == Columns.Count - 1 || (col.Width == 0) ? Theme.Dim : color;
                        if (col.Width == 0) cc = l.Online ? Theme.Text : Theme.Dim;
                        TextRenderer.DrawText(g, t, f, cell, cc, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                            | (col.Right ? TextFormatFlags.Right : TextFormatFlags.Left));
                    }
                    x += w;
                }
            }
            if (Loading && y < Height)
                TextRenderer.DrawText(g, "Ładuję kolejne oferty…", f, new Rectangle(0, y, Width, RowH), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            // thin scroll bar
            int total = Rows.Count + (Loading ? 1 : 0);
            if (total > VisibleRows)
            {
                float trackH = Height - HeadH - 4;
                float thumbH = Math.Max(20, trackH * VisibleRows / total);
                float thumbY = HeadH + 2 + (trackH - thumbH) * scroll / Math.Max(1, MaxScroll);
                Theme.FillRound(g, new RectangleF(Width - 5, thumbY, 4, thumbH), 2, Color.FromArgb(80, 78, 74));
            }
        }

        public static string Ago(DateTime utc)
        {
            if (utc == DateTime.MinValue) return "";
            var d = DateTime.UtcNow - utc.ToUniversalTime();
            if (d.TotalMinutes < 1) return "teraz";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min temu";
            if (d.TotalHours < 24) return (int)d.TotalHours + " godz. temu";
            if (d.TotalDays < 30) return (int)d.TotalDays + " d temu";
            return (int)(d.TotalDays / 30) + " mies. temu";
        }
    }
}
