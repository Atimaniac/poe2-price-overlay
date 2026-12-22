using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Poe2Overlay
{
    class StatEntry
    {
        public string Id;
        public string Text;
        public string Type;
        public bool IsLocal;
        /// <summary>For each number slot in the text: NaN = "#" placeholder, otherwise the literal number.</summary>
        public double[] Slots;
    }

    /// <summary>Trade data (stats, base types, uniques, exchange items, leagues), cached on disk.</summary>
    class GameData
    {
        public List<string> Leagues = new List<string>();
        public readonly Dictionary<string, List<StatEntry>> StatIndex = new Dictionary<string, List<StatEntry>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, StatEntry> PseudoById = new Dictionary<string, StatEntry>();
        public readonly HashSet<string> BaseTypes =new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> BaseTypesByLength = new List<string>();
        public readonly HashSet<string> UniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> ExchangeIdByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> ExchangeNameById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> ExchangeImageById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static readonly Regex NumOrHash = new Regex(@"[+-]?(#|\d+(?:\.\d+)?)", RegexOptions.Compiled);
        static readonly Regex Num = new Regex(@"[+-]?\d+(?:\.\d+)?", RegexOptions.Compiled);
        static readonly Regex Markup = new Regex(@"\[([^\]|]+)\|([^\]]+)\]|\[([^\]|]+)\]", RegexOptions.Compiled);
        static readonly Regex Spaces = new Regex(@"[ \t]+", RegexOptions.Compiled);

        public static string CacheDir { get { return Path.Combine(Config.Dir, "cache"); } }

        public static GameData Load(TradeApi api, bool forceRefresh)
        {
            Directory.CreateDirectory(CacheDir);
            var d = new GameData();
            d.LoadLeagues(Fetch(api, "leagues", forceRefresh));
            d.LoadStats(Fetch(api, "stats", forceRefresh));
            d.LoadItems(Fetch(api, "items", forceRefresh));
            d.LoadStatic(Fetch(api, "static", forceRefresh));
            return d;
        }

        /// <summary>Uses the cached file if younger than 24h; falls back to an old cache when offline.</summary>
        static object Fetch(TradeApi api, string name, bool force)
        {
            var file = Path.Combine(CacheDir, name + ".json");
            bool fresh = File.Exists(file) && (DateTime.Now - File.GetLastWriteTime(file)).TotalHours < 24;
            if (fresh && !force) return J.Parse(File.ReadAllText(file, Encoding.UTF8));
            try
            {
                var text = api.Request("data", "GET", TradeApi.Site + "/api/trade2/data/" + name, null);
                var parsed = J.Parse(text);
                File.WriteAllText(file, text, new UTF8Encoding(false));
                return parsed;
            }
            catch
            {
                if (File.Exists(file)) return J.Parse(File.ReadAllText(file, Encoding.UTF8));
                throw;
            }
        }

        void LoadLeagues(object o)
        {
            foreach (var l in J.Arr(J.Get(o, "result")))
            {
                var realm = J.Str(l, "realm");
                if (realm != null && realm != "poe2") continue;
                var id = J.Str(l, "id");
                if (id != null) Leagues.Add(id);
            }
        }

        void LoadStats(object o)
        {
            foreach (var group in J.Arr(J.Get(o, "result")))
            {
                foreach (var e in J.Arr(J.Get(group, "entries")))
                {
                    var id = J.Str(e, "id");
                    var text = J.Str(e, "text");
                    var type = J.Str(e, "type");
                    if (id == null || text == null || type == null) continue;
                    var entry = new StatEntry { Id = id, Text = text, Type = type };
                    if (type == "pseudo")
                    {
                        entry.Slots = new double[0];
                        PseudoById[id] = entry;
                        continue;
                    }
                    entry.IsLocal = text.EndsWith(" (Local)");
                    var clean = entry.IsLocal ? text.Substring(0, text.Length - 8) : text;
                    double[] slots;
                    var key = type + "|" + NormalizeStat(clean, out slots);
                    entry.Slots = slots;
                    List<StatEntry> list;
                    if (!StatIndex.TryGetValue(key, out list)) StatIndex[key] = list = new List<StatEntry>();
                    list.Add(entry);
                }
            }
        }

        void LoadItems(object o)
        {
            foreach (var group in J.Arr(J.Get(o, "result")))
            {
                foreach (var e in J.Arr(J.Get(group, "entries")))
                {
                    var type = J.Str(e, "type");
                    if (type != null) BaseTypes.Add(type);
                    var name = J.Str(e, "name");
                    if (name != null && J.Bool(e, "flags", "unique")) UniqueNames.Add(name);
                }
            }
            BaseTypesByLength = BaseTypes.OrderByDescending(b => b.Length).ToList();
        }

        void LoadStatic(object o)
        {
            foreach (var group in J.Arr(J.Get(o, "result")))
            {
                foreach (var e in J.Arr(J.Get(group, "entries")))
                {
                    var id = J.Str(e, "id");
                    var text = J.Str(e, "text");
                    if (id == null || text == null || id == "sep") continue;
                    if (!ExchangeIdByName.ContainsKey(text)) ExchangeIdByName[text] = id;
                    if (!ExchangeNameById.ContainsKey(id)) ExchangeNameById[id] = text;
                    var img = J.Str(e, "image");
                    if (img != null && !ExchangeImageById.ContainsKey(id)) ExchangeImageById[id] = img.StartsWith("http") ? img : "https://web.poecdn.com" + img;
                }
            }
        }

        // ---- text normalization ------------------------------------------------------------

        static string Clean(string s)
        {
            s = Markup.Replace(s, m => m.Groups[2].Success ? m.Groups[2].Value : (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value));
            s = s.Replace("\r", "");
            s = string.Join("\n", s.Split('\n').Select(l => Spaces.Replace(l.Trim(), " ")));
            return s;
        }

        /// <summary>Trade stat text -> key with every number / "#" replaced by "#".</summary>
        public static string NormalizeStat(string text, out double[] slots)
        {
            var list = new List<double>();
            var key = NumOrHash.Replace(Clean(text), m =>
            {
                var v = m.Groups[1].Value;
                list.Add(v == "#" ? double.NaN : Math.Abs(double.Parse(v, CultureInfo.InvariantCulture)));
                return "#";
            });
            slots = list.ToArray();
            return key.ToLowerInvariant();
        }

        /// <summary>Item mod line -> key, plus the numbers found in it (signed).</summary>
        public static string NormalizeLine(string line, out List<double> nums)
        {
            var list = new List<double>();
            var key = Num.Replace(Clean(line), m =>
            {
                list.Add(double.Parse(m.Value, CultureInfo.InvariantCulture));
                return "#";
            });
            nums = list;
            return key.ToLowerInvariant();
        }

        /// <summary>Finds the trade stat for a mod line of the given type (explicit, implicit, ...).</summary>
        public StatEntry FindStat(string type, string line, bool preferLocal, out double? value)
        {
            value = null;
            List<double> nums;
            var key = NormalizeLine(line, out nums);
            var e = FindByKey(type, key, nums, preferLocal, out value);
            if (e != null) return e;

            // "10% reduced X" is listed on trade as "#% increased X" with a negative value.
            var swapped = Regex.Replace(key, @"\b(increased|reduced|more|less)\b", m =>
            {
                switch (m.Value)
                {
                    case "increased": return "reduced";
                    case "reduced": return "increased";
                    case "more": return "less";
                    default: return "more";
                }
            });
            if (swapped != key)
            {
                var neg = nums.Select(n => -n).ToList();
                e = FindByKey(type, swapped, neg, preferLocal, out value);
            }
            return e;
        }

        StatEntry FindByKey(string type, string key, List<double> nums, bool preferLocal, out double? value)
        {
            value = null;
            List<StatEntry> list;
            if (!StatIndex.TryGetValue(type + "|" + key, out list)) return null;
            var candidates = list.Where(s => LiteralsMatch(s, nums)).ToList();
            if (candidates.Count == 0) return null;
            var best = candidates.FirstOrDefault(s => s.IsLocal == preferLocal) ?? candidates[0];
            var vals = new List<double>();
            for (int i = 0; i < best.Slots.Length && i < nums.Count; i++)
                if (double.IsNaN(best.Slots[i])) vals.Add(nums[i]);
            if (vals.Count > 0) value = vals.Average();
            return best;
        }

        static bool LiteralsMatch(StatEntry s, List<double> nums)
        {
            if (s.Slots.Length != nums.Count) return false;
            for (int i = 0; i < s.Slots.Length; i++)
                if (!double.IsNaN(s.Slots[i]) && Math.Abs(Math.Abs(nums[i]) - s.Slots[i]) > 1e-9) return false;
            return true;
        }
    }
}
