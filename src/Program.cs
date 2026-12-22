using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Poe2Overlay
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "Poe2PriceOverlay_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("PoE2 Price Overlay już działa (ikona w zasobniku).", "PoE2 Price Overlay");
                    return;
                }
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                // An unexpected error must never close the overlay with a .NET error dialog:
                // it is written to errors.log and the program keeps running.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
                TaskScheduler.UnobservedTaskException += (s, e) => { Log(e.Exception); e.SetObserved(); };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayContext());
            }
        }

        public static void Log(Exception ex)
        {
            if (ex == null) return;
            try
            {
                var path = System.IO.Path.Combine(Config.Dir, "errors.log");
                var info = new System.IO.FileInfo(path);
                if (info.Exists && info.Length > 512 * 1024) info.Delete(); // keep the log small
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }

    class TrayContext : ApplicationContext
    {
        const int HotkeyId = 1;

        readonly Config cfg;
        readonly TradeApi api;
        readonly PriceService svc;
        readonly NotifyIcon tray;
        readonly HotkeyWindow hotkeys = new HotkeyWindow();
        readonly OverlayForm overlay;
        readonly ToolStripMenuItem leagueMenu = new ToolStripMenuItem("Liga");
        readonly ToolStripMenuItem statusMenu = new ToolStripMenuItem("Oferty");
        GameData data;
        string loadError;

        static readonly string[][] Statuses =
        {
            new[] { "available", "Natychmiastowy wykup + online" },
            new[] { "securable", "Tylko natychmiastowy wykup" },
            new[] { "onlineleague", "Online w lidze" },
            new[] { "online", "Online" },
            new[] { "any", "Wszystkie" },
        };

        public TrayContext()
        {
            cfg = Config.Load();
            api = new TradeApi(cfg);
            svc = new PriceService(api) { CurrentLeague = cfg.League };
            overlay = new OverlayForm(cfg, svc);
            overlay.Leagues = () => data != null ? data.Leagues : null;
            overlay.LeagueChanged = SetLeague;
            overlay.CreateControl();
            var h = overlay.Handle; // create the handle on the UI thread now

            tray = new NotifyIcon { Icon = MakeIcon(), Text = "PoE2 Price Overlay – ładowanie danych…", Visible = true };
            tray.ContextMenuStrip = BuildMenu();
            tray.MouseDoubleClick += (s, e) => CheckFromClipboard();

            hotkeys.Pressed += id => { if (id == HotkeyId) OnHotkey(); };
            RegisterHotkey();
            LoadDataAsync(false);
        }

        void RegisterHotkey()
        {
            Native.UnregisterHotKey(hotkeys.Handle, HotkeyId);
            uint mods, vk;
            if (!Native.ParseHotkey(cfg.Hotkey, out mods, out vk) || !Native.RegisterHotKey(hotkeys.Handle, HotkeyId, mods, vk))
            {
                tray.ShowBalloonTip(5000, "PoE2 Price Overlay",
                    "Nie udało się zarejestrować skrótu „" + cfg.Hotkey + "”. Zmień „hotkey” w config.json i uruchom ponownie.", ToolTipIcon.Warning);
            }
        }

        async void LoadDataAsync(bool force)
        {
            tray.Text = "PoE2 Price Overlay – ładowanie danych…";
            try
            {
                data = await Task.Run(() => GameData.Load(api, force));
                Icons.Data = data;
                loadError = null;
                if (string.IsNullOrEmpty(cfg.League) || !data.Leagues.Contains(cfg.League))
                {
                    cfg.League = data.Leagues.FirstOrDefault(l => l != "Standard" && l != "Hardcore" && !l.StartsWith("HC ") && !l.Contains("Hardcore"))
                                 ?? data.Leagues.FirstOrDefault() ?? "Standard";
                    cfg.Save();
                }
                svc.CurrentLeague = cfg.League;
                RebuildLeagueMenu();
                tray.Text = Trim63("PoE2 Price Overlay – " + cfg.Hotkey + " · " + cfg.League);
                tray.ShowBalloonTip(4000, "PoE2 Price Overlay działa",
                    "Najedź na przedmiot w grze i naciśnij " + cfg.Hotkey + ". Liga: " + cfg.League, ToolTipIcon.Info);
                var _ = Task.Run(() => svc.GetRates()); // warm up currency rates
                if (Environment.GetCommandLineArgs().Contains("--check-clipboard")) CheckFromClipboard();
            }
            catch (Exception ex)
            {
                loadError = ex.Message;
                tray.Text = "PoE2 Price Overlay – błąd ładowania danych";
                tray.ShowBalloonTip(6000, "PoE2 Price Overlay", "Nie udało się pobrać danych trade: " + ex.Message, ToolTipIcon.Error);
            }
        }

        static string Trim63(string s) { return s.Length > 63 ? s.Substring(0, 63) : s; }

        DateTime lastHotkey = DateTime.MinValue;

        void OnHotkey()
        {
            // Ignore key repeat / double presses: one press = one copy = at most one search.
            if ((DateTime.UtcNow - lastHotkey).TotalMilliseconds < 400) return;
            lastHotkey = DateTime.UtcNow;
            var text = ClipboardCapture.CaptureItem(cfg.RestoreClipboard, cfg.AdvancedCopy);
            ShowFor(text);
        }

        void CheckFromClipboard() { ShowFor(ClipboardCapture.GetText()); }

        void ShowFor(string text)
        {
            if (data == null)
            {
                overlay.ShowMessage("Dane trade jeszcze się ładują",
                    loadError != null ? "Błąd: " + loadError + "\nSpróbuj „Odśwież dane” w menu ikony." : "Spróbuj ponownie za kilka sekund.");
                return;
            }
            ParsedItem item;
            try { item = ItemParser.Parse(text, data, cfg.ModTolerancePercent); }
            catch (Exception ex)
            {
                Program.Log(ex);
                overlay.ShowMessage("Nie udało się odczytać przedmiotu",
                    "Ten przedmiot ma nietypowy opis. Szczegóły zapisano w errors.log w folderze programu.");
                return;
            }
            if (item == null)
            {
                overlay.ShowMessage("Nie rozpoznano przedmiotu",
                    "Najedź kursorem na przedmiot w grze i naciśnij " + cfg.Hotkey + ".\nGra musi działać w trybie okna lub okna bez ramki.");
                return;
            }
            overlay.ShowItem(item);
        }

        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Sprawdź cenę przedmiotu ze schowka", null, (s, e) => CheckFromClipboard());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(leagueMenu);
            foreach (var st in Statuses)
            {
                var id = st[0];
                var mi = new ToolStripMenuItem(st[1]) { Checked = cfg.Status == id, Tag = id };
                mi.Click += (s, e) =>
                {
                    cfg.Status = id; cfg.Save();
                    foreach (ToolStripMenuItem x in statusMenu.DropDownItems) x.Checked = (string)x.Tag == id;
                };
                statusMenu.DropDownItems.Add(mi);
            }
            m.Items.Add(statusMenu);
            var close = new ToolStripMenuItem("Zamykaj okno po kliknięciu poza nim") { Checked = cfg.CloseOnFocusLoss };
            close.Click += (s, e) => { cfg.CloseOnFocusLoss = !cfg.CloseOnFocusLoss; close.Checked = cfg.CloseOnFocusLoss; cfg.Save(); };
            m.Items.Add(close);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Odśwież dane trade (staty, bazy, ligi)", null, (s, e) => LoadDataAsync(true));
            m.Items.Add("Otwórz folder programu (config.json)", null, (s, e) => { try { Process.Start(Config.Dir); } catch { } });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Zamknij", null, (s, e) => ExitThread());
            RebuildLeagueMenu();
            return m;
        }

        void RebuildLeagueMenu()
        {
            leagueMenu.DropDownItems.Clear();
            leagueMenu.Text = "Liga: " + (string.IsNullOrEmpty(cfg.League) ? "?" : cfg.League);
            if (data == null) { leagueMenu.DropDownItems.Add(new ToolStripMenuItem("(ładowanie…)") { Enabled = false }); return; }
            foreach (var l in data.Leagues)
            {
                var league = l;
                var mi = new ToolStripMenuItem(league) { Checked = league == cfg.League };
                mi.Click += (s, e) => SetLeague(league);
                leagueMenu.DropDownItems.Add(mi);
            }
        }

        void SetLeague(string league)
        {
            cfg.League = league; cfg.Save();
            svc.CurrentLeague = league;
            RebuildLeagueMenu();
            tray.Text = Trim63("PoE2 Price Overlay – " + cfg.Hotkey + " · " + cfg.League);
        }

        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var b = new SolidBrush(Color.FromArgb(40, 34, 26))) g.FillEllipse(b, 1, 1, 30, 30);
                    using (var p = new Pen(Color.FromArgb(200, 160, 80), 2)) g.DrawEllipse(p, 2, 2, 28, 28);
                    using (var f = new Font("Georgia", 15f, FontStyle.Bold))
                    using (var b = new SolidBrush(Color.FromArgb(230, 190, 100)))
                    {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString("P", f, b, new RectangleF(0, 1, 32, 32), sf);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        protected override void ExitThreadCore()
        {
            Native.UnregisterHotKey(hotkeys.Handle, HotkeyId);
            hotkeys.Dispose();
            tray.Visible = false;
            tray.Dispose();
            overlay.Dispose();
            base.ExitThreadCore();
        }
    }
}
