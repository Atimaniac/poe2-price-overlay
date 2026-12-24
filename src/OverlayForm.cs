using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Poe2Overlay
{
    enum RowKind { Prop, Sep, ColHeader, Mod, Unmatched, HiddenToggle, Tag, Profiles, Message, Banner }

    /// <summary>One line of the item card.</summary>
    class CardRow
    {
        public RowKind Kind;
        public string Label, Value;
        public Color ValueColor = Theme.Text;
        public PropFilter Prop;
        public ParsedMod Mod;
        public string Left, Right;
        public Color LeftColor = Theme.Dim;
        public bool Hidden;
        public int Y, H;
        public RectangleF TextRect;
        public string Tooltip;
        public string MarkKey;       // right click sets the user's mark on this mod
        public Mark Mark;
        public bool Clickable { get { return Prop != null || Mod != null || Kind == RowKind.HiddenToggle || Kind == RowKind.Tag || Kind == RowKind.Profiles; } }
    }

    /// <summary>
    /// The price check window, modelled on PoE Overlay II "Evaluate": a game-like item card whose
    /// properties and mods are clicked on and off as filters (min / max in the side panel), search
    /// profiles, an estimate from the listings, the trade results with currency / offer type / listed
    /// drop-downs, and for exchange items the rate with a 7-day trend.
    /// </summary>
    class OverlayForm : Form
    {
        const int W = 430, SideW = 108, Pad = 8, TitleH = 28;

        readonly Config cfg;
        readonly PriceService svc;
        public Func<IList<string>> Leagues;
        public Action<string> LeagueChanged;

        ParsedItem item;
        SearchOptions opts;
        string profile;
        List<string> profiles = new List<string>();
        readonly HashSet<object> hiddenAtStart = new HashSet<object>();
        bool showHidden;
        string messageTitle, messageText;

        SearchResult last;
        string lastKey;
        int searchToken;
        bool searchRunning, searchPending, building, loadingMore;
        string status;
        Color statusColor = Theme.Dim;
        readonly Timer autoTimer = new Timer();

        // estimate (items) and rate (exchange)
        double? estValue, estLow, estHigh;
        string reliability;
        PriceService.Trend trend;

        readonly PaintBox title = new PaintBox();
        readonly CardView card;
        readonly Panel side = new Panel();
        readonly PaintBox est = new PaintBox();
        readonly PaintBox strip = new PaintBox();
        readonly DropButton ddCurrency = new DropButton(), ddStatus = new DropButton(), ddTime = new DropButton(), ddHave = new DropButton();
        readonly ListingTable table = new ListingTable();
        readonly ToolTip tip = new ToolTip { InitialDelay = 300 };
        List<CardRow> rows = new List<CardRow>();

        Rectangle rLeague, rGear, rClose, rLink, rRefresh, rAuto, rSuggested, rEstToggle;
        bool estOpen = true;

        public OverlayForm(Config cfg, PriceService svc)
        {
            this.cfg = cfg;
            this.svc = svc;
            Text = "PoE2 Price Overlay";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.WindowBg;
            ForeColor = Theme.Text;
            Font = Theme.Ui(12f);
            KeyPreview = true;
            DoubleBuffered = true;
            Size = new Size(W, 400);
            card = new CardView(this);
            autoTimer.Interval = cfg.AutoSearchDelayMs;
            autoTimer.Tick += (s, e) => { autoTimer.Stop(); RunSearch(false); };
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Hide();
                else if (e.KeyCode == Keys.Enter && !(ActiveControl is TextBox && ((TextBox)ActiveControl).Multiline)) { e.SuppressKeyPress = true; RunSearch(false); }
            };
            Deactivate += (s, e) => { if (cfg.CloseOnFocusLoss && Visible && !MenuOpen) Hide(); };
            // A closed window must not search any more: cancel the countdown and pending searches.
            VisibleChanged += (s, e) =>
            {
                if (Visible) return;
                autoTimer.Stop();
                searchPending = false;
                searchToken++;
            };
            Icons.Init(this);
            Icons.Loaded += () => { est.Invalidate(); table.Invalidate(); foreach (Control c in Controls) c.Invalidate(); };
            BuildChrome();
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        int menusOpen;
        bool MenuOpen { get { return menusOpen > 0; } }

        void TrackMenu(ContextMenuStrip m)
        {
            menusOpen++;
            m.Closed += (s, e) => { menusOpen--; BeginInvoke(new Action(m.Dispose)); };
        }

        // ---- chrome: title bar, estimate box, results strip, drop-downs, table ---------------------------

        void BuildChrome()
        {
            title.Paint += PaintTitle;
            title.MouseDown += TitleMouseDown;
            title.MouseMove += (s, e) =>
            {
                bool hand = rLeague.Contains(e.Location) || rGear.Contains(e.Location) || rClose.Contains(e.Location);
                title.Cursor = hand ? Cursors.Hand : Cursors.Default;
            };

            side.BackColor = Color.FromArgb(22, 22, 22);
            side.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, side.Width - 1, side.Height - 1); };

            est.Paint += PaintEstimate;
            est.MouseUp += EstimateClick;
            est.MouseMove += (s, e) =>
            {
                bool hand = rAuto.Contains(e.Location) || rSuggested.Contains(e.Location) || rEstToggle.Contains(e.Location);
                est.Cursor = hand ? Cursors.Hand : Cursors.Default;
            };

            strip.Paint += PaintStrip;
            strip.MouseUp += StripClick;
            strip.MouseMove += (s, e) =>
            {
                bool hand = rLink.Contains(e.Location) || rRefresh.Contains(e.Location);
                strip.Cursor = hand ? Cursors.Hand : Cursors.Default;
                var t = rRefresh.Contains(e.Location) ? "Szukaj ponownie (pomija pamięć wyników).\nLimit wyszukiwań: " + (svc.SearchLimitStatus ?? "–")
                      : rLink.Contains(e.Location) ? "Otwórz to wyszukiwanie na stronie trade" : "";
                if (tip.GetToolTip(strip) != t) tip.SetToolTip(strip, t);
            };

            ddCurrency.Add("", "Ekwiwalent ex", "exalted");
            ddCurrency.Add("exalted_divine", "Exalted lub Divine", "divine");
            ddCurrency.Add("exalted", "Exalted Orb", "exalted");
            ddCurrency.Add("divine", "Divine Orb", "divine");
            ddCurrency.Add("chaos", "Chaos Orb", "chaos");
            ddCurrency.Selected = cfg.PriceCurrency ?? "";
            ddCurrency.Changed += () => { cfg.PriceCurrency = ddCurrency.Selected; cfg.Save(); ScheduleSearch(true); };
            tip.SetToolTip(ddCurrency, "Waluta ceny ofert");

            ddStatus.Add("securable", "Natychmiastowy wykup");
            ddStatus.Add("available", "Wykup + osobiście");
            ddStatus.Add("onlineleague", "Osobiście (online w lidze)");
            ddStatus.Add("online", "Osobiście (online)");
            ddStatus.Add("any", "Wszystkie oferty");
            ddStatus.Selected = cfg.Status;
            ddStatus.Changed += () => { cfg.Status = ddStatus.Selected; cfg.Save(); ScheduleSearch(true); };
            tip.SetToolTip(ddStatus, "Rodzaj ofert");

            ddTime.Add("", "Dowolny czas");
            ddTime.Add("1hour", "Do godziny temu");
            ddTime.Add("3hours", "Do 3 godzin temu");
            ddTime.Add("12hours", "Do 12 godzin temu");
            ddTime.Add("1day", "Do dnia temu");
            ddTime.Add("3days", "Do 3 dni temu");
            ddTime.Add("1week", "Do tygodnia temu");
            ddTime.Add("2weeks", "Do 2 tygodni temu");
            ddTime.Add("1month", "Do miesiąca temu");
            ddTime.Add("2months", "Do 2 miesięcy temu");
            ddTime.Selected = cfg.Indexed ?? "";
            ddTime.Changed += () => { cfg.Indexed = ddTime.Selected; cfg.Save(); ScheduleSearch(true); };
            tip.SetToolTip(ddTime, "Jak dawno wystawiono ofertę");

            foreach (var d in new[] { ddCurrency, ddStatus, ddTime }) d.Small = true;
            ddHave.Changed += () => RunSearch(false);
            tip.SetToolTip(ddHave, "Waluta, którą płacisz");

            table.RowActivated += CopyWhisper;
            table.RowMenu += (l, p) =>
            {
                var m = DarkMenu.Create();
                var whisper = m.Items.Add("Kopiuj wiadomość do sprzedawcy", null, (s, e) => CopyWhisper(l));
                whisper.Enabled = !string.IsNullOrEmpty(l.Whisper);
                m.Items.Add("Otwórz wyszukiwanie na stronie trade", null, (s, e) => OpenWeb());
                TrackMenu(m);
                m.Show(table, p);
            };
            table.NeedMore += LoadMore;

            Controls.AddRange(new Control[] { title, card, side, est, strip, ddCurrency, ddStatus, ddTime, ddHave, table });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, W - 1, Height - 1);
        }

        void PaintTitle(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Theme.TitleBg);
            Theme.IconScales(g, 9, 7, Theme.Dim);
            var f = Theme.Ui(12.5f);
            var fu = Theme.Ui(12.5f, FontStyle.Underline);
            var head = "PoE2 Price Overlay - Wycena ";
            var league = string.IsNullOrEmpty(cfg.League) ? "wybierz ligę" : cfg.League;
            var w1 = TextRenderer.MeasureText(g, head, f, Size.Empty, TextFormatFlags.NoPadding).Width;
            var w2 = TextRenderer.MeasureText(g, "(" + league + ")", fu, Size.Empty, TextFormatFlags.NoPadding).Width;
            int x = Math.Max(30, (W - 60 - w1 - w2) / 2 + 10);
            TextRenderer.DrawText(g, head, f, new Point(x, 6), Theme.Text, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "(" + league + ")", fu, new Point(x + w1, 6), Theme.Text, TextFormatFlags.NoPadding);
            rLeague = new Rectangle(x + w1, 3, w2, 22);
            rGear = new Rectangle(W - 58, 2, 24, 24);
            rClose = new Rectangle(W - 28, 2, 24, 24);
            Theme.IconGear(g, rGear.X + 12, rGear.Y + 12, Theme.Dim);
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, W - 31, 7, W - 31, 21);
            Theme.IconClose(g, rClose.X + 12, rClose.Y + 12, Theme.Dim);
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, TitleH - 1, W, TitleH - 1);
        }

        void TitleMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (rClose.Contains(e.Location)) { Hide(); return; }
            if (rGear.Contains(e.Location)) { ShowGearMenu(); return; }
            if (rLeague.Contains(e.Location)) { ShowLeagueMenu(); return; }
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        }

        void ShowLeagueMenu()
        {
            var m = DarkMenu.Create();
            var list = Leagues != null ? Leagues() : null;
            if (list == null || list.Count == 0) m.Items.Add(new ToolStripMenuItem("(ładowanie…)") { Enabled = false });
            else
                foreach (var l in list)
                {
                    var league = l;
                    var mi = new ToolStripMenuItem(league) { Checked = league == cfg.League };
                    mi.Click += (s, e) =>
                    {
                        if (league == cfg.League) return;
                        var h = LeagueChanged;
                        if (h != null) h(league);
                        title.Invalidate();
                        ScheduleSearch(true);
                    };
                    m.Items.Add(mi);
                }
            TrackMenu(m);
            m.Show(title, new Point(rLeague.X, TitleH));
        }

        void ShowGearMenu()
        {
            var m = DarkMenu.Create();
            var auto = new ToolStripMenuItem("Szukaj od razu po zmianie filtrów") { Checked = cfg.AutoSearch };
            auto.Click += (s, e) => SetAuto(!cfg.AutoSearch);
            var close = new ToolStripMenuItem("Zamykaj okno po kliknięciu poza nim") { Checked = cfg.CloseOnFocusLoss };
            close.Click += (s, e) => { cfg.CloseOnFocusLoss = !cfg.CloseOnFocusLoss; cfg.Save(); };
            var adv = new ToolStripMenuItem("Kopiowanie zaawansowane (prefiksy, sufiksy, tiery)") { Checked = cfg.AdvancedCopy };
            adv.Click += (s, e) => { cfg.AdvancedCopy = !cfg.AdvancedCopy; cfg.Save(); };
            m.Items.AddRange(new ToolStripItem[] { auto, close, adv, new ToolStripSeparator() });
            m.Items.Add("Otwórz wyszukiwanie na stronie trade", null, (s, e) => OpenWeb()).Enabled = last != null && last.Url != null;
            m.Items.Add("Otwórz folder programu (config.json)", null, (s, e) => { try { Process.Start(Config.Dir); } catch { } });
            TrackMenu(m);
            m.Show(title, new Point(rGear.X - 200, TitleH));
        }

        void SetAuto(bool on)
        {
            cfg.AutoSearch = on;
            cfg.Save();
            est.Invalidate();
            if (on && item != null && CurrentKey() != lastKey) ScheduleSearch(false);
        }

        void OpenWeb()
        {
            if (last == null || last.Url == null) return;
            try { Process.Start(last.Url); } catch { }
        }

        // ---- public entry points -----------------------------------------------------------------

        public void ShowMessage(string titleText, string message)
        {
            item = null;
            last = null;
            lastKey = null;
            searchToken++;
            autoTimer.Stop();
            messageTitle = titleText;
            messageText = message;
            status = null;
            BuildRows();
            LayoutAll();
            Present();
        }

        public void ShowItem(ParsedItem it)
        {
            item = it;
            last = null;
            lastKey = null;
            messageTitle = messageText = null;
            autoTimer.Stop();
            estValue = estLow = estHigh = null;
            reliability = null;
            trend = null;
            status = null;
            showHidden = false;
            profiles = Profiles.For(it);
            profile = Profiles.Default(it);
            opts = SearchOptions.ForItem(it, cfg.ModTolerancePercent);
            if (it.ExchangeId == null) Profiles.Apply(it, opts, profile, cfg.ModTolerancePercent);
            RememberHidden();

            if (it.ExchangeId != null)
            {
                ddHave.Choices.Clear();
                foreach (var c in new[] { "exalted", "divine", "chaos" })
                    if (c != it.ExchangeId) ddHave.Add(c, svcName(c), c);
                ddHave.Selected = ddHave.Choices[0].Id;
                var league = cfg.League;
                var id = it.ExchangeId;
                Task.Run(() => svc.GetTrend(league, id)).ContinueWith(t =>
                {
                    if (t.IsFaulted || item == null || item.ExchangeId != id) return;
                    trend = t.Result;
                    est.Invalidate();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            ConfigureTable();
            table.SetRows(null);
            BuildRows();
            LayoutAll();
            Present();
            RunSearch(false);
        }

        static string svcName(string id)
        {
            switch (id) { case "exalted": return "Exalted Orb"; case "divine": return "Divine Orb"; case "chaos": return "Chaos Orb"; default: return id; }
        }

        void RememberHidden()
        {
            hiddenAtStart.Clear();
            if (item == null) return;
            foreach (var m in item.Mods) if (!m.Enabled) hiddenAtStart.Add(m);
            foreach (var u in item.Unmatched) hiddenAtStart.Add(u);
        }

        void Present()
        {
            var cur = Cursor.Position;
            var screen = Screen.FromPoint(cur).WorkingArea;
            int total = Width;
            int x = cur.X + 24;
            if (x + total > screen.Right) x = cur.X - total - 24;
            if (x < screen.Left) x = screen.Left;
            int y = Math.Max(screen.Top, Math.Min(cur.Y - 160, screen.Bottom - Height));
            Location = new Point(x, y);
            if (!Visible) Show();
            TopMost = true;
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        // ---- item card rows --------------------------------------------------------------------------

        void BuildRows()
        {
            rows = new List<CardRow>();
            if (item == null)
            {
                if (messageText != null) rows.Add(new CardRow { Kind = RowKind.Message, Value = messageText });
                return;
            }
            var it = item;
            if (it.ExchangeId != null)
            {
                rows.Add(new CardRow { Kind = RowKind.Prop, Label = "Stos", Value = Math.Max(1, it.StackSize).ToString() });
                return;
            }
            Func<string, PropFilter> P = k => opts.Prop(k);
            var groups = new List<List<CardRow>>();
            Mark worst;
            var summary = ModMarks.Summary(it, out worst);
            if (summary != null) rows.Add(new CardRow { Kind = RowKind.Banner, Value = summary, Mark = worst });

            var g1 = new List<CardRow>();
            if (P("rarity") != null) g1.Add(PropRow("Rzadkość", Theme.RarityPl(it.Rarity), P("rarity"), Theme.Text));
            else if (!string.IsNullOrEmpty(it.Rarity)) g1.Add(new CardRow { Kind = RowKind.Prop, Label = "Rzadkość", Value = Theme.RarityPl(it.Rarity) });
            if (P("ilvl") != null) g1.Add(PropRow("Poziom przedmiotu", it.ItemLevel.ToString(), P("ilvl"), Theme.Text));
            if (P("req") != null) g1.Add(PropRow("Wymagany poziom", it.ReqLevel.ToString(), P("req"), Theme.Text));
            groups.Add(g1);

            var g2 = new List<CardRow>();
            if (P("sockets") != null) g2.Add(PropRow("Gniazda run", it.Sockets.ToString(), P("sockets"), Theme.Text));
            groups.Add(g2);

            var g3 = new List<CardRow>();
            Func<string, Color> aug = k => it.Augmented.Contains(k) ? Theme.Augmented : Theme.Text;
            if (P("gem") != null) g3.Add(PropRow("Poziom", it.GemLevel.ToString(), P("gem"), Theme.Text));
            if (P("tier") != null) g3.Add(PropRow("Tier waystone'a", it.WaystoneTier.ToString(), P("tier"), Theme.Text));
            if (P("quality") != null) g3.Add(PropRow("Jakość", "+" + it.Quality + "%", P("quality"), aug("quality")));
            if (P("ar") != null) g3.Add(PropRow("Pancerz", Q20(it.Armour, it), P("ar"), aug("ar")));
            if (P("ev") != null) g3.Add(PropRow("Unik", Q20(it.Evasion, it), P("ev"), aug("ev")));
            if (P("es") != null) g3.Add(PropRow("Tarcza energii", Q20(it.EnergyShield, it), P("es"), aug("es")));
            if (P("spirit") != null) g3.Add(PropRow("Duch", it.Spirit.ToString(), P("spirit"), aug("spirit")));
            if (P("dps") != null) g3.Add(PropRow("DPS", F2(it.Dps) + (it.CanImproveQuality && it.Pdps > 0 ? "  (Q20: " + F2(it.DpsQ20) + ")" : ""), P("dps"), aug("dmg")));
            if (P("pdps") != null) g3.Add(PropRow("Fizyczny DPS", F2(it.Pdps) + (it.CanImproveQuality ? "  (Q20: " + F2(it.PdpsQ20) + ")" : ""), P("pdps"), aug("dmg")));
            if (P("edps") != null) g3.Add(PropRow("Żywiołowy DPS", F2(it.Edps), P("edps"), aug("dmg")));
            if (P("crit") != null) g3.Add(PropRow("Szansa na trafienie krytyczne", it.Crit.ToString("0.00", CultureInfo.InvariantCulture) + "%", P("crit"), aug("crit")));
            if (P("aps") != null) g3.Add(PropRow("Ataki na sekundę", it.Aps.ToString("0.00", CultureInfo.InvariantCulture), P("aps"), aug("aps")));
            groups.Add(g3);

            var g4 = new List<CardRow>();
            if (P("openp") != null) g4.Add(PropRow("Wolne prefiksy", it.OpenPrefixes + " z " + it.MaxPrefixes, P("openp"), Color.FromArgb(120, 170, 255)));
            if (P("opens") != null) g4.Add(PropRow("Wolne sufiksy", it.OpenSuffixes + " z " + it.MaxSuffixes, P("opens"), Color.FromArgb(120, 210, 140)));
            groups.Add(g4);

            var mods = new List<CardRow>();
            int hiddenCount = 0;
            foreach (var m in it.Mods)
            {
                bool hidden = hiddenAtStart.Contains(m);
                if (hidden) hiddenCount++;
                // a mod the user marked is always shown
                if (hidden && !showHidden && (m.Type == "pseudo" || ModMarks.Get(ModMarks.Key(it, m.Line)) == Mark.None)) continue;
                mods.Add(ModRow(m, hidden));
            }
            foreach (var u in it.Unmatched)
            {
                hiddenCount++;
                var uk = ModMarks.Key(it, u);
                if (!showHidden && ModMarks.Get(uk) == Mark.None) continue;
                mods.Add(new CardRow { Kind = RowKind.Unmatched, Value = u, ValueColor = Theme.Faint, Hidden = true, MarkKey = uk, Mark = ModMarks.Get(uk), Tooltip = "Tego moda nie ma w filtrach trade – nie bierze udziału w wyszukiwaniu.\nPrawy przycisk: oznacz mod." });
            }

            foreach (var gr in groups.Where(x => x.Count > 0))
            {
                if (rows.Count > 0) rows.Add(new CardRow { Kind = RowKind.Sep });
                rows.AddRange(gr);
            }
            if (mods.Count > 0 || hiddenCount > 0)
            {
                if (rows.Count > 0) rows.Add(new CardRow { Kind = RowKind.Sep });
                if (it.Mods.Count > 0) rows.Add(new CardRow { Kind = RowKind.ColHeader });
                rows.AddRange(mods);
            }
            if (hiddenCount > 0)
                rows.Add(new CardRow { Kind = RowKind.HiddenToggle, Value = showHidden ? "Ukryj " + hiddenCount + " " + ModWord(hiddenCount) : "Pokaż " + hiddenCount + " " + Ukrytych(hiddenCount) });

            var corrupted = P("corrupted");
            rows.Add(new CardRow
            {
                Kind = RowKind.Tag, Prop = corrupted,
                Value = it.Corrupted ? "Skażony" : it.Mirrored ? "Lustrzany" : "Modyfikowalny",
                Tooltip = "Kliknij: szukaj tylko " + (it.Corrupted ? "skażonych" : "nieskażonych") + " przedmiotów (włącz / wyłącz)"
            });
            if (profiles.Count > 0) rows.Add(new CardRow { Kind = RowKind.Profiles });
        }

        static string ModWord(int n) { return n == 1 ? "mod" : (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? "mody" : "modów"; }
        static string Ukrytych(int n) { return n == 1 ? "ukryty mod" : (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? "ukryte mody" : "ukrytych modów"; }

        static string Q20(int v, ParsedItem it) { return v + (it.CanImproveQuality ? "  (Q20: " + Math.Round(v * it.QualityFactor) + ")" : ""); }

        static string F2(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }

        CardRow PropRow(string label, string value, PropFilter p, Color color)
        {
            return new CardRow { Kind = RowKind.Prop, Label = label, Value = value, Prop = p, ValueColor = color };
        }

        CardRow ModRow(ParsedMod m, bool hidden)
        {
            var left = m.Type == "pseudo" ? "Σ" : (m.Affix ?? (m.Type == "implicit" ? "I" : m.Type == "augment" ? "R" : m.Type == "enchant" ? "E" : m.Type == "fractured" ? "F" : m.Type == "desecrated" ? "D" : ""))
                       + (m.Tier > 0 ? m.Tier.ToString() : "");
            string right = null;
            if (m.Value.HasValue && m.RangeMin.HasValue && m.RangeMax.HasValue && Math.Abs(m.RangeMax.Value - m.RangeMin.Value) > 1e-9)
            {
                var pct = (m.Value.Value - m.RangeMin.Value) / (m.RangeMax.Value - m.RangeMin.Value) * 100;
                right = Math.Max(0, Math.Min(100, Math.Round(pct))) + "%";
            }
            var info = new List<string>();
            info.Add(m.Affix == "P" ? "Prefiks" : m.Affix == "S" ? "Sufiks" : m.Type == "pseudo" ? "Suma (pseudo)" : m.Type);
            if (m.ModName != null) info.Add("„" + m.ModName + "”");
            if (m.Tier > 0) info.Add("tier " + m.Tier);
            if (m.RangeMin.HasValue) info.Add("zakres " + PriceService.Fmt(m.RangeMin.Value) + "–" + PriceService.Fmt(m.RangeMax.Value));
            var markKey = m.Type == "pseudo" ? null : ModMarks.Key(item, m.Line);
            return new CardRow
            {
                MarkKey = markKey, Mark = ModMarks.Get(markKey),
                Kind = RowKind.Mod, Mod = m, Value = m.Line, ValueColor = Theme.ModColor(m.Type), Hidden = hidden, Left = left, Right = right,
                LeftColor = m.Affix == "P" ? Color.FromArgb(120, 170, 255) : m.Affix == "S" ? Color.FromArgb(120, 210, 140) : Theme.Dim,
                Tooltip = string.Join(" · ", info) + "\n" + m.Stat.Text.Replace("\n", " ") + "\n" + m.Stat.Id + "\nKliknij, aby włączyć / wyłączyć filtr." + (markKey != null ? "\nPrawy przycisk: oznacz mod (dobry, niebezpieczny, zły)." : "")
            };
        }

        public bool RowEnabled(CardRow r)
        {
            if (r.Mod != null) return r.Mod.Enabled;
            if (r.Prop != null) return r.Prop.Enabled;
            return false;
        }

        public List<CardRow> Rows { get { return rows; } }
        public ParsedItem Item { get { return item; } }
        public string MessageTitle { get { return messageTitle; } }
        public string Profile { get { return profile; } }
        public List<string> ProfileList { get { return profiles; } }
        public int Tolerance { get { return cfg.ModTolerancePercent; } }

        /// <summary>Right click on a mod: the user's own mark, remembered for every next item.</summary>
        public void RowMarkMenu(CardRow r, Point p)
        {
            if (item == null || r.MarkKey == null) return;
            bool map = ModMarks.IsMap(item);
            var m = DarkMenu.Create();
            Action<Mark, string> add = (mark, text) =>
            {
                var mi = new ToolStripMenuItem(text) { Checked = r.Mark == mark };
                mi.Click += (s, e) => { ModMarks.Set(r.MarkKey, mark); BuildRows(); LayoutAll(); };
                m.Items.Add(mi);
            };
            add(Mark.Good, "★ Dobry mod");
            add(Mark.Danger, map ? "⚠ Niebezpieczny" : "⚠ Słaby");
            add(Mark.Brick, map ? "✖ Nie wchodzę z tym modem" : "✖ Zły mod");
            add(Mark.None, "Bez oznaczenia");
            TrackMenu(m);
            m.Show(card, p);
        }

        /// <summary>Click on a card row: switch the filter, show / hide mods, change the profile.</summary>
        public void RowClicked(CardRow r, string profileHit)
        {
            if (r.Kind == RowKind.HiddenToggle)
            {
                showHidden = !showHidden;
                BuildRows();
                LayoutAll();
                return;
            }
            if (r.Kind == RowKind.Profiles)
            {
                if (profileHit == null || profileHit == profile) return;
                profile = profileHit;
                Profiles.Apply(item, opts, profile, cfg.ModTolerancePercent);
                RememberHidden();
                BuildRows();
                LayoutAll();
                ScheduleSearch(false);
                return;
            }
            if (r.Mod != null) r.Mod.Enabled = !r.Mod.Enabled;
            else if (r.Prop != null) r.Prop.Enabled = !r.Prop.Enabled;
            else return;
            card.Invalidate();
            SyncSide();
            ScheduleSearch(false);
        }

        // ---- layout ------------------------------------------------------------------------------------

        void LayoutAll()
        {
            SuspendLayout();
            var screen = Screen.FromPoint(Visible ? Location : Cursor.Position).WorkingArea;
            title.SetBounds(0, 0, W, TitleH);
            int y = TitleH + 6;
            int cw = W - Pad * 2;
            card.SetBounds(Pad, y, cw, card.Measure(cw));
            y = card.Bottom + 8;

            bool isItem = item != null;
            bool exchange = isItem && item.ExchangeId != null;
            BuildSide();

            est.Visible = strip.Visible = table.Visible = isItem;
            ddCurrency.Visible = ddStatus.Visible = ddTime.Visible = isItem && !exchange;
            ddHave.Visible = exchange;
            if (isItem)
            {
                int estH = exchange ? 64 : (estOpen ? 104 : 30);
                est.SetBounds(Pad, y, cw, estH);
                y = est.Bottom + 6;
                strip.SetBounds(Pad, y, cw, 22);
                y = strip.Bottom + 4;
                if (exchange)
                {
                    ddHave.SetBounds(Pad, y, cw, 28);
                    y = ddHave.Bottom + 6;
                }
                else
                {
                    int w3 = (cw - 8) / 3;
                    ddCurrency.SetBounds(Pad, y, w3, 28);
                    ddStatus.SetBounds(Pad + w3 + 4, y, w3, 28);
                    ddTime.SetBounds(Pad + 2 * (w3 + 4), y, cw - 2 * (w3 + 4), 28);
                    y = ddCurrency.Bottom + 6;
                }
                int maxH = screen.Height - 16;
                int tableH = Math.Max(120, Math.Min(24 + 22 * 12 + 4, maxH - y - Pad));
                table.SetBounds(Pad, y, cw, tableH);
                y = table.Bottom + Pad;
            }
            int h = y;
            Size = new Size(W + (sideOn ? SideW : 0), h);
            var region = new Region(new Rectangle(0, 0, W, h));
            if (sideOn) region.Union(new Rectangle(W, side.Top, SideW, side.Height));
            var old = Region;
            Region = region;
            if (old != null) old.Dispose();
            ResumeLayout();
            Invalidate(true);
        }

        // ---- side panel: min / max of the filter rows ------------------------------------------------------

        bool sideOn;

        void BuildSide()
        {
            side.SuspendLayout();
            foreach (Control c in side.Controls.Cast<Control>().ToList()) { side.Controls.Remove(c); c.Dispose(); }
            var filterRows = rows.Where(r => (r.Prop != null && r.Kind == RowKind.Prop) || r.Mod != null).ToList();
            sideOn = filterRows.Count > 0;
            side.Visible = sideOn;
            if (!sideOn) { side.ResumeLayout(); return; }
            int top = filterRows.Min(r => r.Y) - 4;
            int bottom = filterRows.Max(r => r.Y + r.H) + 4;
            side.SetBounds(W - 1, card.Top + top, SideW + 1, bottom - top);
            building = true;
            foreach (var r in filterRows)
            {
                int cy = r.Y - top + (r.H - 17) / 2;
                if (r.Prop != null && r.Prop.Key == "rarity")
                {
                    var dd = new DropButton { Small = true };
                    if (item.IsUnique) dd.Add("unique", "Unikatowy");
                    else
                    {
                        dd.Add("normal", "Normalny"); dd.Add("magic", "Magiczny"); dd.Add("rare", "Rzadki"); dd.Add("nonunique", "Nieunikatowy");
                    }
                    dd.Selected = r.Prop.Option;
                    var prop = r.Prop;
                    dd.Changed += () => { prop.Option = dd.Selected; prop.Enabled = true; card.Invalidate(); ScheduleSearch(false); };
                    dd.SetBounds(6, cy - 2, SideW - 12, 21);
                    side.Controls.Add(dd);
                    continue;
                }
                if (r.Prop != null && r.Prop.IsOption) continue;
                double? min = r.Mod != null ? r.Mod.Min : r.Prop.Min;
                double? max = r.Mod != null ? r.Mod.Max : r.Prop.Max;
                var row = r;
                side.Controls.Add(Box(6, cy, min, "min", v => { if (row.Mod != null) row.Mod.Min = v; else row.Prop.Min = v; }, row));
                side.Controls.Add(Box(6 + 49, cy, max, "max", v => { if (row.Mod != null) row.Mod.Max = v; else row.Prop.Max = v; }, row));
            }
            building = false;
            side.ResumeLayout();
        }

        TextBox Box(int x, int y, double? value, string cue, Action<double?> set, CardRow row)
        {
            var host = new TextBox
            {
                Left = x, Top = y, Width = 45, Height = 17, BorderStyle = BorderStyle.None,
                BackColor = Theme.InputBg, ForeColor = Theme.Text, Font = Theme.Ui(12f),
                TextAlign = HorizontalAlignment.Center,
                Text = value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : ""
            };
            host.HandleCreated += (s, e) => Native.SendMessage(host.Handle, 0x1501, (IntPtr)1, cue); // EM_SETCUEBANNER
            host.TextChanged += (s, e) =>
            {
                if (building) return;
                double v;
                var t = host.Text.Trim().Replace(',', '.');
                set(double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? (double?)v : null);
                // typing a value switches the filter on
                if (t.Length > 0)
                {
                    if (row.Mod != null) row.Mod.Enabled = true;
                    else if (row.Prop != null) row.Prop.Enabled = true;
                }
                card.Invalidate();
                ScheduleSearch(false);
            };
            tip.SetToolTip(host, cue == "min" ? "Minimum (puste = bez dolnej granicy)" : "Maksimum (puste = bez górnej granicy)");
            return host;
        }

        /// <summary>After a click on the card: grey out the boxes of filters that are off.</summary>
        void SyncSide() { side.Invalidate(true); }

        // ---- estimate / exchange box ---------------------------------------------------------------------

        void PaintEstimate(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Theme.WindowBg);
            var r = new RectangleF(0.5f, 0.5f, est.Width - 1.5f, est.Height - 1.5f);
            Theme.FillRound(g, r, 4, Theme.BoxBg, Theme.Border);
            rAuto = rSuggested = rEstToggle = Rectangle.Empty;
            if (item == null) return;
            if (item.ExchangeId != null) { PaintExchange(g); return; }

            var fTitle = Theme.Ui(12.5f, FontStyle.Bold);
            var titleText = "Szacowana wartość";
            var tw = TextRenderer.MeasureText(g, titleText, fTitle).Width;
            int tx = (est.Width - tw - 14) / 2;
            TextRenderer.DrawText(g, titleText, fTitle, new Point(tx, 5), Theme.Text);
            Theme.IconChevron(g, tx + tw + 6, 13, Theme.Dim, estOpen);
            rEstToggle = new Rectangle(tx - 4, 2, tw + 24, 22);
            if (!estOpen) return;

            int y = 26;
            if (status != null && (estValue == null || searchRunning || statusColor != Theme.Dim))
            {
                TextRenderer.DrawText(g, status, Theme.Ui(12f), new Rectangle(10, y, est.Width - 20, 46), statusColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
            else if (estValue.HasValue)
            {
                double div;
                var rates = svc.CachedRates();
                bool inDiv = rates.TryGetValue("divine", out div) && div > 0 && estValue.Value >= div;
                Func<double, string> fmt = v => inDiv ? PriceService.Fmt(Math.Round(v / div, v / div >= 10 ? 1 : 2)) : PriceService.Fmt(Math.Round(v, v >= 10 ? 0 : 1));
                var big = "≈ " + fmt(estValue.Value);
                var fBig = Theme.Ui(19f, FontStyle.Bold);
                var bw = TextRenderer.MeasureText(g, big, fBig).Width;
                var icon = Icons.Get(inDiv ? "divine" : "exalted");
                int bx = (est.Width - bw - (icon != null ? 24 : 0)) / 2;
                TextRenderer.DrawText(g, big, fBig, new Point(bx, y - 2), Theme.Text);
                if (icon != null) g.DrawImage(icon, bx + bw, y + 1, 22, 22);
                else TextRenderer.DrawText(g, inDiv ? "div" : "ex", Theme.Ui(12f), new Point(bx + bw, y + 6), Theme.Dim);
                y += 28;
                var small = Theme.Ui(11f);
                var range = "Zakres: " + fmt(estLow.Value) + " – " + fmt(estHigh.Value) + (inDiv ? " div" : " ex") + "   Pewność: ";
                var rw = TextRenderer.MeasureText(g, range, small, Size.Empty, TextFormatFlags.NoPadding).Width;
                var relW = TextRenderer.MeasureText(g, reliability, small, Size.Empty, TextFormatFlags.NoPadding).Width;
                int rx = (est.Width - rw - relW) / 2;
                TextRenderer.DrawText(g, range, small, new Point(rx, y), Theme.Dim, TextFormatFlags.NoPadding);
                var relColor = reliability == "Wysoka" ? Theme.Green : reliability == "Średnia" ? Theme.Gold : Theme.Orange;
                TextRenderer.DrawText(g, reliability, small, new Point(rx + rw, y), relColor, TextFormatFlags.NoPadding);
                if (status != null)
                    TextRenderer.DrawText(g, status, small, new Rectangle(8, y + 16, est.Width - 16, 16), statusColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // bottom buttons: Auto-search (lock) and restore the suggested filters
            var fb = Theme.Ui(11.5f);
            int by = est.Height - 26;
            var sugText = "Przywróć sugerowane filtry";
            var sw = TextRenderer.MeasureText(g, sugText, fb).Width + 12;
            rSuggested = new Rectangle(est.Width - sw - 8, by, sw, 21);
            var autoText = "Auto-szukanie";
            var aw = TextRenderer.MeasureText(g, autoText, fb).Width + 26;
            rAuto = new Rectangle(rSuggested.X - aw - 6, by, aw, 21);
            Theme.FillRound(g, rAuto, 3, cfg.AutoSearch ? Color.FromArgb(40, 38, 34) : Theme.BoxBg, cfg.AutoSearch ? Theme.BorderLight : Theme.Border);
            TextRenderer.DrawText(g, autoText, fb, new Rectangle(rAuto.X + 4, rAuto.Y, aw - 20, 21), cfg.AutoSearch ? Theme.Text : Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            Theme.IconLock(g, rAuto.Right - 15, rAuto.Y + 4, cfg.AutoSearch ? Theme.Text : Theme.Dim, !cfg.AutoSearch);
            Theme.FillRound(g, rSuggested, 3, Theme.BoxBg, Theme.Border);
            TextRenderer.DrawText(g, sugText, fb, rSuggested, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }

        void PaintExchange(Graphics g)
        {
            var have = ddHave.Selected ?? "exalted";
            int n = Math.Max(1, item.StackSize);
            if (status != null && (estValue == null || statusColor != Theme.Dim))
            {
                TextRenderer.DrawText(g, status, Theme.Ui(12f), new Rectangle(10, 8, est.Width - 20, est.Height - 12), statusColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            if (!estValue.HasValue) return;
            float half = trend != null ? est.Width * 0.5f : est.Width;
            var rate = estValue.Value;
            var fBig = Theme.Ui(17f, FontStyle.Bold);
            var a = n.ToString();
            var b = PriceService.Fmt(Math.Round(rate * n, rate * n >= 10 ? 0 : 2));
            var wa = TextRenderer.MeasureText(g, a, fBig).Width;
            var wb = TextRenderer.MeasureText(g, b, fBig).Width;
            var icon = Icons.Get(have);
            float total = wa + 20 + wb + (icon != null ? 24 : 0);
            float x = (half - total) / 2;
            TextRenderer.DrawText(g, a, fBig, new Point((int)x, 8), Theme.Text);
            Theme.IconExchange(g, x + wa + 8, 21, Theme.Dim);
            TextRenderer.DrawText(g, b, fBig, new Point((int)(x + wa + 18), 8), Theme.Text);
            if (icon != null) g.DrawImage(icon, x + wa + 18 + wb, 9, 22, 22);
            var sub = n + "  ×  " + PriceService.Fmt(Math.Round(rate, rate >= 10 ? 1 : 3));
            TextRenderer.DrawText(g, sub, Theme.Ui(11.5f), new Rectangle(0, 36, (int)half, 18), Theme.Dim, TextFormatFlags.HorizontalCenter);
            if (trend != null && trend.Data != null && trend.Data.Length > 1)
            {
                // sparkline + change over 7 days (poe.ninja)
                var area = new RectangleF(half + 6, 12, est.Width * 0.27f, 16);
                double lo = trend.Data.Min(), hi = trend.Data.Max();
                if (hi - lo < 1e-9) hi = lo + 1;
                var pts = trend.Data.Select((v, i) => new PointF(area.X + area.Width * i / (trend.Data.Length - 1), (float)(area.Bottom - (v - lo) / (hi - lo) * area.Height))).ToArray();
                using (var p = new Pen(Color.FromArgb(190, 190, 190), 1.3f)) g.DrawLines(p, pts);
                var ch = (trend.Change >= 0 ? "+" : "") + trend.Change.ToString("0.##", CultureInfo.InvariantCulture) + "%";
                TextRenderer.DrawText(g, ch, Theme.Ui(12f), new Point((int)area.Right + 6, 10), trend.Change >= 0 ? Theme.Green : Theme.Red);
                TextRenderer.DrawText(g, "ostatnie 7 dni", Theme.Ui(11.5f), new Rectangle((int)half, 36, (int)half, 18), Theme.Dim, TextFormatFlags.HorizontalCenter);
            }
        }

        void EstimateClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || item == null) return;
            if (rEstToggle.Contains(e.Location)) { estOpen = !estOpen; LayoutAll(); return; }
            if (rAuto.Contains(e.Location)) { SetAuto(!cfg.AutoSearch); return; }
            if (rSuggested.Contains(e.Location))
            {
                Profiles.Apply(item, opts, profile, cfg.ModTolerancePercent);
                RememberHidden();
                BuildRows();
                LayoutAll();
                ScheduleSearch(false);
            }
        }

        // ---- results strip -----------------------------------------------------------------------------

        void PaintStrip(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Theme.WindowBg);
            var f = Theme.Ui(11.5f);
            var counter = last == null ? "–" : last.IsExchange ? last.Listings.Count + "/" + last.Total : last.Listings.Count + "/" + last.Total;
            TextRenderer.DrawText(g, counter, f, new Point(6, 4), Theme.Dim);
            var a = "Wyniki z ";
            var b = "pathofexile.com/trade";
            var fu = Theme.Ui(11.5f, FontStyle.Underline);
            var wa = TextRenderer.MeasureText(g, a, f, Size.Empty, TextFormatFlags.NoPadding).Width;
            var wb = TextRenderer.MeasureText(g, b, fu, Size.Empty, TextFormatFlags.NoPadding).Width;
            int x = (strip.Width - wa - wb) / 2;
            TextRenderer.DrawText(g, a, f, new Point(x, 4), Theme.Dim, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, b, fu, new Point(x + wa, 4), Theme.Text, TextFormatFlags.NoPadding);
            rLink = new Rectangle(x + wa, 2, wb, 18);
            rRefresh = new Rectangle(strip.Width - 24, 0, 22, 22);
            Theme.IconRefresh(g, rRefresh.X + 11, 11, searchRunning ? Theme.Faint : Theme.Dim);
            if (last != null && last.FromCache)
                TextRenderer.DrawText(g, "z pamięci", Theme.Ui(10.5f), new Point(rRefresh.X - 54, 5), Theme.Faint);
        }

        void StripClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || item == null) return;
            if (rLink.Contains(e.Location)) OpenWeb();
            else if (rRefresh.Contains(e.Location))
            {
                // Same filters as the shown result: forget it and really ask trade again.
                if (last != null && CurrentKey() == lastKey) svc.Forget(item, CollectOptions(), MaxListings);
                RunSearch(false);
            }
        }

        // ---- table -----------------------------------------------------------------------------------------

        void ConfigureTable()
        {
            table.Columns.Clear();
            if (item.ExchangeId != null)
            {
                table.ShowEye = false;
                table.PriceAmount = l => l.Amount / Math.Max(1e-9, l.GetAmount);
                table.PriceCurrency = l => l.Currency;
                table.Columns.Add(new ListingTable.Column("Cena / szt.", 112, true, null));
                table.Columns.Add(new ListingTable.Column("Zapas", 60, true, l => l.Stock.ToString("N0", CultureInfo.GetCultureInfo("pl-PL"))));
                table.Columns.Add(new ListingTable.Column("Konto", 0, false, l => l.Character ?? l.Account));
                table.Columns.Add(new ListingTable.Column("Dodano", 84, true, l => ListingTable.Ago(l.Indexed)));
                table.Empty = "Brak ofert za tę walutę.";
            }
            else
            {
                table.ShowEye = true;
                table.PriceAmount = l => l.Amount;
                table.PriceCurrency = l => l.Currency;
                table.Columns.Add(new ListingTable.Column("Cena", 92, true, null));
                table.Columns.Add(new ListingTable.Column("iLvl", 40, true, l => l.Ilvl > 0 ? l.Ilvl.ToString() : ""));
                if (item.IsWeapon) table.Columns.Add(new ListingTable.Column("DPS", 50, true, l => l.Dps > 0 ? Math.Round(l.Dps).ToString(CultureInfo.InvariantCulture) : ""));
                else if (item.GemLevel > 0) table.Columns.Add(new ListingTable.Column("Poz.", 44, true, l => l.GemLevel > 0 ? l.GemLevel.ToString() : ""));
                else table.Columns.Add(new ListingTable.Column("Q%", 44, true, l => l.Quality > 0 ? l.Quality + "%" : ""));
                table.Columns.Add(new ListingTable.Column("Konto", 0, false, l => l.Character ?? l.Account));
                table.Columns.Add(new ListingTable.Column("Dodano", 84, true, l => ListingTable.Ago(l.Indexed)));
                table.Empty = "Brak ofert – wyłącz część filtrów (kliknij mod lub właściwość) albo obniż wartości.";
            }
        }

        // ---- search ------------------------------------------------------------------------------------

        const int MaxListings = 10;

        SearchOptions CollectOptions()
        {
            opts.League = cfg.League;
            opts.Status = cfg.Status;
            opts.PriceCurrency = string.IsNullOrEmpty(cfg.PriceCurrency) ? null : cfg.PriceCurrency;
            opts.Indexed = string.IsNullOrEmpty(cfg.Indexed) ? null : cfg.Indexed;
            opts.ExchangeHave = ddHave.Selected ?? "exalted";
            return opts;
        }

        string CurrentKey()
        {
            if (item == null) return null;
            var o = CollectOptions();
            return item.ExchangeId != null ? "e|" + o.League + "|" + o.ExchangeHave : o.League + "|" + J.Stringify(PriceService.BuildQuery(item, o));
        }

        void SetStatus(string text, Color color)
        {
            status = text;
            statusColor = color;
            est.Invalidate();
            strip.Invalidate();
        }

        /// <summary>Called on every filter change: starts (or restarts) the countdown to an automatic search.</summary>
        void ScheduleSearch(bool always)
        {
            if (building || item == null) return;
            if (item.ExchangeId != null && !always) return;
            searchToken++; // results of a search that is still running are now out of date
            if (!cfg.AutoSearch)
            {
                SetStatus("Filtry zmienione – kliknij ⟳ (albo Enter), aby wyszukać.", Theme.Gold);
                return;
            }
            SetStatus("Filtry zmienione – szukam ponownie…", Theme.Dim);
            autoTimer.Stop();
            autoTimer.Interval = cfg.AutoSearchDelayMs;
            autoTimer.Start();
        }

        /// <summary>
        /// Runs the search with the current filters. Rules that keep the number of requests low:
        /// filters searched in the last 3 min come from memory (no request); only one request at a
        /// time; when the rate limit has no free slot the window counts down and searches by itself
        /// when one frees up – it never sends a request the server would refuse.
        /// </summary>
        async void RunSearch(bool unused)
        {
            if (item == null || !Visible) return;
            if (string.IsNullOrEmpty(cfg.League))
            {
                SetStatus("Wybierz ligę – kliknij jej nazwę na górze okna.", Theme.Gold);
                return;
            }
            autoTimer.Stop();
            var o = CollectOptions();
            var it = item;
            var key = CurrentKey();

            bool cached;
            try { cached = svc.IsCached(it, o, MaxListings); }
            catch { cached = false; }
            if (!cached)
            {
                if (searchRunning)
                {
                    searchPending = true;
                    SetStatus("Szukam… (nowe filtry zostaną sprawdzone zaraz potem)", Theme.Dim);
                    return;
                }
                var wait = svc.WaitFor(it);
                if (wait.TotalMilliseconds > 300)
                {
                    int sec = (int)Math.Ceiling(wait.TotalSeconds);
                    SetStatus(sec > 60
                        ? "Trade wstrzymany przez limit zapytań. Wyszukam sam za " + FormatWait(sec) + " (albo zamknij okno)."
                        : "Czekam na wolne miejsce w limicie trade: " + sec + " s…", Theme.Gold);
                    autoTimer.Interval = (int)Math.Max(200, Math.Min(1000, wait.TotalMilliseconds + 50));
                    autoTimer.Start(); // ticks back into RunSearch: countdown, then the search
                    return;
                }
            }

            int token = ++searchToken;
            Func<bool> stale = () => token != searchToken;
            SetStatus(cached ? "Wczytuję z pamięci…" : "Szukam na trade…", Theme.Dim);
            searchRunning = !cached;
            strip.Invalidate();
            try
            {
                SearchResult res = it.ExchangeId != null
                    ? await Task.Run(() => stale() ? null : svc.Exchange(o.League, it.ExchangeId, o.ExchangeHave))
                    : await Task.Run(() => stale() ? null : svc.Search(it, o, MaxListings, stale));
                if (token != searchToken || res == null) return;
                last = res;
                lastKey = key;
                status = null;
                ShowResult(res);
            }
            catch (RateLimitedException ex)
            {
                if (token != searchToken) return;
                // nothing was sent; try again by itself when the limit allows
                SetStatus("Limit zapytań trade – wyszukam sam za " + FormatWait(ex.Seconds) + ".", Theme.Gold);
                autoTimer.Interval = 1000;
                autoTimer.Start();
            }
            catch (Exception ex)
            {
                if (token != searchToken) return;
                if (!(ex is TradeException)) Program.Log(ex);
                SetStatus(ex is TradeException ? ex.Message : "Nieoczekiwany błąd: " + ex.Message, Theme.Red);
            }
            finally
            {
                if (!cached) searchRunning = false;
                strip.Invalidate();
                est.Invalidate();
                if (searchPending && !searchRunning)
                {
                    searchPending = false;
                    autoTimer.Interval = 200;
                    autoTimer.Start();
                }
            }
        }

        static string FormatWait(int sec)
        {
            return sec >= 120 ? (sec / 60) + " min " + (sec % 60) + " s" : sec + " s";
        }

        void ShowResult(SearchResult res)
        {
            if (res.IsExchange)
            {
                table.SetRows(res.Listings.Take(40).ToList());
                var top = res.Listings.Take(6).Select(l => l.Amount / l.GetAmount).OrderBy(x => x).ToList();
                estValue = top.Count > 0 ? (double?)top[top.Count / 2] : null;
                if (estValue == null) SetStatus("Brak ofert za " + svcName(res.HaveCurrency) + ". Zmień walutę poniżej.", Theme.Gold);
            }
            else
            {
                table.SetRows(res.Listings);
                ComputeEstimate(res);
                if (res.Total == 0) SetStatus("Brak ofert z tymi filtrami. Kliknij mod lub właściwość, aby go wyłączyć, albo obniż wartości.", Theme.Gold);
                else if (estValue == null) SetStatus("Oferty nie mają ceny w znanej walucie.", Theme.Dim);
            }
            strip.Invalidate();
            est.Invalidate();
        }

        /// <summary>
        /// Estimate from the listings: one (the cheapest) offer per seller, median of the cheapest
        /// six, range of the cheapest ten. Reliability grows with the number of sellers and falls
        /// with the spread of prices.
        /// </summary>
        void ComputeEstimate(SearchResult res)
        {
            estValue = estLow = estHigh = null;
            var perSeller = res.Listings.Where(l => l.InExalted.HasValue)
                .GroupBy(l => l.Account ?? l.Character ?? "?").Select(g => g.Min(l => l.InExalted.Value)).OrderBy(v => v).ToList();
            if (perSeller.Count == 0) { reliability = null; return; }
            var cheap = perSeller.Take(6).ToList();
            estValue = cheap[cheap.Count / 2];
            estLow = perSeller[0];
            estHigh = perSeller[Math.Min(perSeller.Count, 10) - 1];
            double spread = estLow.Value > 0 ? estHigh.Value / estLow.Value : 99;
            reliability = perSeller.Count >= 8 && spread <= 3 ? "Wysoka" : perSeller.Count >= 4 && spread <= 8 ? "Średnia" : "Niska";
        }

        /// <summary>Next 10 listings when the table is scrolled to the end: one fetch, no new search.</summary>
        async void LoadMore()
        {
            var res = last;
            if (res == null || !res.CanLoadMore || loadingMore || searchRunning) return;
            loadingMore = true;
            table.Loading = true;
            table.Invalidate();
            int token = searchToken;
            try
            {
                var more = await Task.Run(() => svc.FetchMore(res));
                if (token != searchToken || res != last) return;
                res.Listings.AddRange(more);
                table.Append(more);
                ComputeEstimate(res);
            }
            catch (TradeException ex) { SetStatus(ex.Message, Theme.Gold); }
            catch (Exception ex) { Program.Log(ex); }
            finally
            {
                loadingMore = false;
                table.Loading = false;
                table.Invalidate();
                strip.Invalidate();
                est.Invalidate();
            }
        }

        void CopyWhisper(Listing l)
        {
            if (l == null) return;
            if (string.IsNullOrEmpty(l.Whisper))
            {
                SetStatus("To oferta natychmiastowego wykupu – kup ją na stronie trade (link nad tabelą) albo w Rynku w grze.", Theme.Gold);
                return;
            }
            ClipboardCapture.SetText(l.Whisper);
            SetStatus("Skopiowano wiadomość do schowka – wklej ją w czacie gry (Enter, Ctrl+V).", Theme.Green);
        }
    }

    /// <summary>The painted item card: name plate, property rows, mods, hidden-mods toggle, tag and profiles.</summary>
    class CardView : PaintBox
    {
        readonly OverlayForm owner;
        readonly ToolTip tip = new ToolTip { InitialDelay = 400, AutoPopDelay = 20000 };
        CardRow hover;
        string hoverProfile;
        readonly List<KeyValuePair<RectangleF, string>> profileHits = new List<KeyValuePair<RectangleF, string>>();
        int plateH;
        const float TextSize = 13.5f;

        public CardView(OverlayForm owner)
        {
            this.owner = owner;
            BackColor = Theme.CardBg;
        }

        public int Measure(int width)
        {
            var it = owner.Item;
            bool twoLines = it != null && (it.Rarity == "Rare" || it.Rarity == "Unique") && !string.IsNullOrEmpty(it.Name) && it.Name != it.BaseType;
            plateH = twoLines ? 50 : 34;
            int y = plateH + 6;
            foreach (var r in owner.Rows)
            {
                switch (r.Kind)
                {
                    case RowKind.Sep: r.H = 9; break;
                    case RowKind.ColHeader: r.H = 12; break;
                    case RowKind.Tag: r.H = 26; break;
                    case RowKind.Banner: r.H = 26; break;
                    case RowKind.Profiles: r.H = 24; break;
                    case RowKind.HiddenToggle: r.H = 18; break;
                    case RowKind.Message:
                        r.H = TextRenderer.MeasureText(r.Value, Theme.Ui(12.5f), new Size(width - 24, 1000), TextFormatFlags.WordBreak).Height + 12;
                        break;
                    default: r.H = 19; break;
                }
                r.Y = y;
                y += r.H;
            }
            return y + 6;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HighQuality(g);
            g.Clear(Theme.CardBg);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            var it = owner.Item;

            // name plate
            var plate = new RectangleF(2, 2, Width - 4, plateH);
            var rarity = it != null ? it.Rarity : "Currency";
            if (it != null && it.ExchangeId != null) rarity = "Currency";
            Theme.DrawNamePlate(g, plate, rarity);
            var nameColor = Theme.RarityColor(rarity);
            if (it == null)
                Theme.DrawCapsCentered(g, Theme.Ellipsis(g, owner.MessageTitle ?? "", 17, Width - 70), plate, 17, Theme.Gold);
            else if (plateH > 40)
            {
                Theme.DrawCapsCentered(g, Theme.Ellipsis(g, it.Name, 17, Width - 70), new RectangleF(plate.X, plate.Y + 4, plate.Width, 22), 17, nameColor);
                Theme.DrawCapsCentered(g, Theme.Ellipsis(g, it.BaseType, 17, Width - 70), new RectangleF(plate.X, plate.Y + 24, plate.Width, 22), 17, nameColor);
            }
            else Theme.DrawCapsCentered(g, Theme.Ellipsis(g, it.DisplayName, 17, Width - 70), plate, 17, nameColor);

            profileHits.Clear();
            foreach (var r in owner.Rows) PaintRow(g, r);
        }

        void PaintRow(Graphics g, CardRow r)
        {
            bool on = owner.RowEnabled(r);
            switch (r.Kind)
            {
                case RowKind.Sep:
                    Theme.Separator(g, Width * 0.18f, Width * 0.82f, r.Y + r.H / 2f);
                    return;
                case RowKind.ColHeader:
                    TextRenderer.DrawText(g, "TIER", Theme.Ui(9.5f), new Point(8, r.Y), Theme.Faint);
                    TextRenderer.DrawText(g, "ROLL", Theme.Ui(9.5f), new Rectangle(0, r.Y, Width - 8, 12), Theme.Faint, TextFormatFlags.Right);
                    return;
                case RowKind.Banner:
                {
                    var c = MarkColor(r.Mark);
                    var rect = new RectangleF(8, r.Y, Width - 16, 21);
                    Theme.FillRound(g, rect, 3, Color.FromArgb(60, c), c);
                    TextRenderer.DrawText(g, r.Value, Theme.Ui(12f, FontStyle.Bold), Rectangle.Round(rect), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    return;
                }
                case RowKind.Message:
                    TextRenderer.DrawText(g, r.Value, Theme.Ui(12.5f), new Rectangle(12, r.Y + 4, Width - 24, r.H), Theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter);
                    return;
                case RowKind.HiddenToggle:
                {
                    var f = Theme.Ui(11.5f);
                    var t = r.Value;
                    var w = TextRenderer.MeasureText(g, t, f).Width;
                    int x = (Width - w) / 2 + 6;
                    var c = hover == r ? Theme.Text : Theme.Dim;
                    Theme.IconChevron(g, x - 6, r.Y + 7, c, true);
                    Theme.IconChevron(g, x - 6, r.Y + 12, c, false);
                    TextRenderer.DrawText(g, t, f, new Point(x, r.Y + 1), c);
                    r.TextRect = new RectangleF(x - 14, r.Y, w + 16, r.H);
                    return;
                }
                case RowKind.Tag:
                {
                    var f = Theme.Ui(12f, FontStyle.Bold);
                    var w = TextRenderer.MeasureText(g, r.Value, f).Width + 14;
                    var rect = new RectangleF((Width - w) / 2f, r.Y + 3, w, 19);
                    var it = owner.Item;
                    var baseColor = it.Corrupted ? Color.FromArgb(150, 40, 40) : Theme.Purple;
                    Theme.FillRound(g, rect, 2, on ? baseColor : Color.FromArgb(70, baseColor), on ? Color.FromArgb(220, 200, 255) : (hover == r ? Theme.BorderLight : (Color?)null));
                    TextRenderer.DrawText(g, r.Value, f, Rectangle.Round(rect), on ? Color.White : Color.FromArgb(200, 200, 210), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    r.TextRect = rect;
                    return;
                }
                case RowKind.Profiles:
                {
                    var f = Theme.Ui(12f);
                    var list = owner.ProfileList;
                    var labels = list.Select(p => Profiles.Label(p, owner.Tolerance)).ToList();
                    var widths = labels.Select(l => TextRenderer.MeasureText(g, l, f).Width + 18).ToList();
                    float total = widths.Sum() + (list.Count - 1) * 10;
                    float x = (Width - total) / 2;
                    for (int i = 0; i < list.Count; i++)
                    {
                        bool sel = list[i] == owner.Profile;
                        var c = sel ? Theme.Text : (hoverProfile == list[i] ? Color.FromArgb(190, 190, 190) : Theme.Dim);
                        Theme.Diamond(g, x + 6, r.Y + r.H / 2f, c, sel);
                        TextRenderer.DrawText(g, labels[i], f, new Point((int)x + 13, r.Y + 4), c);
                        profileHits.Add(new KeyValuePair<RectangleF, string>(new RectangleF(x, r.Y, widths[i], r.H), list[i]));
                        x += widths[i] + 10;
                    }
                    return;
                }
            }

            // property / mod / unmatched row: centred small caps, grey box behind an active filter
            float maxW = Width - 76;
            string label = r.Label != null ? r.Label + ": " : "";
            var value = r.Value ?? "";
            float lw = label.Length > 0 ? Theme.MeasureCaps(g, label, TextSize) : 0;
            value = Theme.Ellipsis(g, value, TextSize, maxW - lw);
            float vw = Theme.MeasureCaps(g, value, TextSize);
            float x0 = (Width - lw - vw) / 2;
            var box = new RectangleF(x0 - 5, r.Y + 1, lw + vw + 10, r.H - 2);
            r.TextRect = box;
            if (on) Theme.FillRound(g, box, 2, Theme.Highlight);
            else if (hover == r && r.Clickable) using (var hp = Theme.Round(box, 2)) using (var pen = new Pen(Color.FromArgb(70, 70, 70))) g.DrawPath(pen, hp);
            float ty = r.Y + (r.H - TextSize * 1.25f) / 2 + 1;
            var vc = r.Mark != Mark.None ? MarkColor(r.Mark) : r.ValueColor;
            if (r.Mark != Mark.None) TextRenderer.DrawText(g, ModMarks.Sign(r.Mark), Theme.Ui(12f), new Point((int)Math.Max(28, x0 - 24), r.Y + 1), vc);
            else if (r.Hidden && !on) vc = Color.FromArgb(120, vc);
            if (label.Length > 0) Theme.DrawCaps(g, label, x0, ty, TextSize, on ? Color.FromArgb(170, 170, 170) : Theme.Dim);
            Theme.DrawCaps(g, value, x0 + lw, ty, TextSize, vc);
            if (r.Left != null) TextRenderer.DrawText(g, r.Left, Theme.Ui(11.5f, FontStyle.Bold), new Point(8, r.Y + 2), r.LeftColor);
            if (r.Right != null) TextRenderer.DrawText(g, r.Right, Theme.Ui(11.5f), new Rectangle(0, r.Y + 2, Width - 8, r.H), Theme.Dim, TextFormatFlags.Right);
        }

        static Color MarkColor(Mark m) { return m == Mark.Brick ? Color.FromArgb(255, 105, 97) : m == Mark.Danger ? Theme.Orange : Theme.Green; }

        CardRow RowAt(Point p)
        {
            foreach (var r in owner.Rows)
                if (p.Y >= r.Y && p.Y < r.Y + r.H && r.Clickable)
                {
                    if (r.Kind == RowKind.Profiles) return r;
                    // whole row width for filters, so the small text is easy to hit
                    return r;
                }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var r = RowAt(e.Location);
            string prof = null;
            if (r != null && r.Kind == RowKind.Profiles)
                foreach (var h in profileHits) if (h.Key.Contains(e.Location)) prof = h.Value;
            if (r != hover || prof != hoverProfile)
            {
                hover = r;
                hoverProfile = prof;
                Cursor = r != null && (r.Kind != RowKind.Profiles || prof != null) ? Cursors.Hand : Cursors.Default;
                var t = r != null ? (r.Tooltip ?? "") : "";
                if (r != null && r.Prop != null && r.Kind == RowKind.Prop) t = "Kliknij, aby włączyć / wyłączyć ten filtr.";
                if (tip.GetToolTip(this) != t) tip.SetToolTip(this, t);
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = null; hoverProfile = null; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                var mr = owner.Rows.FirstOrDefault(x => x.MarkKey != null && e.Y >= x.Y && e.Y < x.Y + x.H);
                if (mr != null) owner.RowMarkMenu(mr, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            var r = RowAt(e.Location);
            if (r == null) return;
            string prof = null;
            if (r.Kind == RowKind.Profiles)
            {
                foreach (var h in profileHits) if (h.Key.Contains(e.Location)) prof = h.Value;
                if (prof == null) return;
            }
            owner.RowClicked(r, prof);
        }
    }
}
