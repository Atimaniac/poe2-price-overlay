using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Poe2Overlay
{
    enum Mark { None, Good, Danger, Brick }

    /// <summary>
    /// The user's own marks on mods: good, dangerous, deadly. Kept by mod text without numbers, separately for
    /// maps (waystones, tablets) and gear, in bin\marks.json. Right click on a mod sets the mark.
    /// </summary>
    static class ModMarks
    {
        static Dictionary<string, Mark> marks;
        static readonly object gate = new object();
        public static string FilePath { get { return Path.Combine(Config.Dir, "marks.json"); } }

        public static bool IsMap(ParsedItem it) { return it.Category != null && it.Category.StartsWith("map"); }

        public static string Key(ParsedItem it, string line)
        {
            List<double> nums;
            return (IsMap(it) ? "map|" : "gear|") + GameData.NormalizeLine(line, out nums).Replace("\n", " ");
        }

        static Dictionary<string, Mark> All()
        {
            if (marks != null) return marks;
            marks = new Dictionary<string, Mark>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var kv in J.Obj(J.Parse(File.ReadAllText(FilePath, Encoding.UTF8))))
                    {
                        Mark m;
                        if (Enum.TryParse(Convert.ToString(kv.Value), true, out m) && m != Mark.None) marks[kv.Key] = m;
                    }
            }
            catch { /* a broken file must not stop the price check */ }
            return marks;
        }

        public static Mark Get(string key)
        {
            Mark m;
            lock (gate) return key != null && All().TryGetValue(key, out m) ? m : Mark.None;
        }

        public static void Set(string key, Mark m)
        {
            lock (gate)
            {
                if (m == Mark.None) All().Remove(key); else All()[key] = m;
                var o = new Dictionary<string, object>();
                foreach (var kv in marks.OrderBy(kv => kv.Key)) o[kv.Key] = kv.Value.ToString().ToLowerInvariant();
                try { File.WriteAllText(FilePath, J.Stringify(o), new UTF8Encoding(false)); } catch { }
            }
        }

        public static void Reload() { lock (gate) marks = null; }

        public static string Sign(Mark m) { return m == Mark.Good ? "★" : m == Mark.Danger ? "⚠" : m == Mark.Brick ? "✖" : ""; }

        /// <summary>One line for the top of the card, or null when nothing is marked. The worst mark decides.</summary>
        public static string Summary(ParsedItem it, out Mark worst)
        {
            var found = it.Mods.Where(m => m.Type != "pseudo").Select(m => m.Line).Concat(it.Unmatched).Select(l => Get(Key(it, l))).ToList();
            int good = found.Count(m => m == Mark.Good), danger = found.Count(m => m == Mark.Danger), brick = found.Count(m => m == Mark.Brick);
            worst = brick > 0 ? Mark.Brick : danger > 0 ? Mark.Danger : good > 0 ? Mark.Good : Mark.None;
            if (worst == Mark.None) return null;
            var parts = new List<string>();
            if (brick > 0) parts.Add((IsMap(it) ? "Nie wchodź na tę mapę" : "Złe mody") + " (✖ " + brick + ")");
            if (danger > 0) parts.Add((IsMap(it) ? "niebezpieczne" : "słabe") + " ⚠ " + danger);
            if (good > 0) parts.Add("dobre ★ " + good);
            var s = string.Join("  ·  ", parts);
            return char.ToUpper(s[0]) + s.Substring(1);
        }
    }
}
