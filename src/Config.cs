using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Poe2Overlay
{
    class Config
    {
        public string League = "";
        /// <summary>available | securable | onlineleague | online | any</summary>
        public string Status = "available";
        public string Hotkey = "Ctrl+D";
        public bool CloseOnFocusLoss = true;
        public bool RestoreClipboard = true;
        /// <summary>Copy with Ctrl+Alt+C: gives prefix/suffix, tier and roll ranges of mods.</summary>
        public bool AdvancedCopy = true;
        /// <summary>Re-run the trade search by itself after a filter is changed in the overlay.</summary>
        public bool AutoSearch = true;
        /// <summary>Delay (ms) after the last filter change before the automatic search starts.</summary>
        public int AutoSearchDelayMs = 700;
        /// <summary>Default min value for a mod filter = value * (100 - tolerance)%.</summary>
        public int ModTolerancePercent = 10;
        /// <summary>Optional: your POESESSID cookie (usually not needed).</summary>
        public string PoeSessId = "";
        /// <summary>Optional: contact (e.g. e-mail) added to User-Agent, as GGG asks of tool authors.</summary>
        public string Contact = "";
        /// <summary>Trade price filter: "" = Exalted Orb equivalent, or exalted_divine / exalted / divine / chaos.</summary>
        public string PriceCurrency = "";
        /// <summary>Trade "listed" filter: "" = any time, or 1hour / 3hours / 12hours / 1day / 3days / 1week / 2weeks / 1month / 2months.</summary>
        public string Indexed = "";

        public static string Dir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath))
                {
                    var o = J.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                    c.League = J.Str(o, "league") ?? c.League;
                    c.Status = J.Str(o, "status") ?? c.Status;
                    c.Hotkey = J.Str(o, "hotkey") ?? c.Hotkey;
                    c.PoeSessId = J.Str(o, "poesessid") ?? c.PoeSessId;
                    c.Contact = J.Str(o, "contact") ?? c.Contact;
                    c.PriceCurrency = J.Str(o, "priceCurrency") ?? c.PriceCurrency;
                    c.Indexed = J.Str(o, "listedWithin") ?? c.Indexed;
                    if (J.Get(o, "closeOnFocusLoss") is bool) c.CloseOnFocusLoss = J.Bool(o, "closeOnFocusLoss");
                    if (J.Get(o, "restoreClipboard") is bool) c.RestoreClipboard = J.Bool(o, "restoreClipboard");
                    if (J.Get(o, "advancedCopy") is bool) c.AdvancedCopy = J.Bool(o, "advancedCopy");
                    if (J.Get(o, "autoSearch") is bool) c.AutoSearch = J.Bool(o, "autoSearch");
                    var delay = J.Num(o, "autoSearchDelayMs");
                    if (delay.HasValue) c.AutoSearchDelayMs = Math.Max(200, Math.Min(5000, (int)delay.Value));
                    var tol = J.Num(o, "modTolerancePercent");
                    if (tol.HasValue) c.ModTolerancePercent = Math.Max(0, Math.Min(100, (int)tol.Value));
                }
            }
            catch { /* broken config -> defaults */ }
            c.Save();
            return c;
        }

        public void Save()
        {
            var d = new Dictionary<string, object>();
            d["league"] = League;
            d["status"] = Status;
            d["hotkey"] = Hotkey;
            d["closeOnFocusLoss"] = CloseOnFocusLoss;
            d["restoreClipboard"] = RestoreClipboard;
            d["advancedCopy"] = AdvancedCopy;
            d["autoSearch"] = AutoSearch;
            d["autoSearchDelayMs"] = AutoSearchDelayMs;
            d["modTolerancePercent"] = ModTolerancePercent;
            d["poesessid"] = PoeSessId;
            d["contact"] = Contact;
            d["priceCurrency"] = PriceCurrency;
            d["listedWithin"] = Indexed;
            try { File.WriteAllText(FilePath, PrettyJson(J.Stringify(d)), new UTF8Encoding(false)); }
            catch { }
        }

        static string PrettyJson(string json)
        {
            // Flat object only: put each property on its own line.
            var sb = new StringBuilder();
            bool inStr = false, esc = false;
            foreach (char ch in json)
            {
                if (inStr)
                {
                    sb.Append(ch);
                    if (esc) esc = false;
                    else if (ch == '\\') esc = true;
                    else if (ch == '"') inStr = false;
                    continue;
                }
                if (ch == '"') { inStr = true; sb.Append(ch); }
                else if (ch == '{') sb.Append("{\r\n  ");
                else if (ch == '}') sb.Append("\r\n}");
                else if (ch == ',') sb.Append(",\r\n  ");
                else if (ch == ':') sb.Append(": ");
                else sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
