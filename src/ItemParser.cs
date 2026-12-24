using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Poe2Overlay
{
    class ParsedMod
    {
        public string Line;          // text as shown in game
        public string Type;          // explicit, implicit, enchant, augment, fractured, crafted, desecrated
        public StatEntry Stat;       // null = not recognised
        public double? Value;
        public bool Enabled;
        public double? Min;
        public double? Max;
        public bool IsResist;        // counted into the resistance sums
        public string SumOf;         // life, mana, attr: counted into that sum (or the sum itself, for pseudo)
        // from the advanced copy (Ctrl+Alt+C); empty with a plain Ctrl+C
        public string Affix;         // "P" = prefix, "S" = suffix, null = other/unknown
        public int Tier;             // 0 = unknown
        public string ModName;
        public double? RangeMin, RangeMax;
    }

    class ParsedItem
    {
        public string Raw = "";
        public string ItemClass = "";
        public string Rarity = "";
        public string Name = "";
        public string BaseType = "";
        public string Category;      // trade category id, e.g. accessory.ring
        public int ItemLevel, Quality, GemLevel, WaystoneTier, StackSize;
        public int ReqLevel, Sockets, Armour, Evasion, EnergyShield, Spirit;
        /// <summary>Properties shown blue in game (changed by quality or mods): quality, ar, ev, es, spirit, dmg, crit, aps.</summary>
        public readonly HashSet<string> Augmented = new HashSet<string>();
        public bool Corrupted, Unidentified, Mirrored, Sanctified;
        public bool QualityTyped;    // "Quality (Attack Modifiers)": it acts on mods, not on defences or damage
        public string ExchangeId;    // set when the item is traded on the currency exchange
        public List<ParsedMod> Mods = new List<ParsedMod>();
        public List<string> Unmatched = new List<string>();

        // affixes, known only with the advanced copy (Ctrl+Alt+C)
        public bool AffixesKnown;
        public int Prefixes, Suffixes, ExtraPrefixes, ExtraSuffixes;
        int AffixCap { get { return Rarity == "Rare" ? (Category == "jewel" ? 2 : 3) : Rarity == "Magic" ? 1 : 0; } }
        public int MaxPrefixes { get { return Math.Max(0, AffixCap + ExtraPrefixes); } }
        public int MaxSuffixes { get { return Math.Max(0, AffixCap + ExtraSuffixes); } }
        public int OpenPrefixes { get { return Math.Max(0, MaxPrefixes - Prefixes); } }
        public int OpenSuffixes { get { return Math.Max(0, MaxSuffixes - Suffixes); } }
        public bool Craftable { get { return !Corrupted && !Mirrored && !Sanctified; } }

        // Trade compares defences and damage at 20% quality. Quality is a separate multiplier in PoE2.
        public bool CanImproveQuality
        {
            get { return Craftable && !QualityTyped && Quality < 20 && Category != null && (Category.StartsWith("weapon") || Category.StartsWith("armour")); }
        }
        public double QualityFactor { get { return CanImproveQuality ? 120.0 / (100 + Quality) : 1; } }
        public double PdpsQ20 { get { return Pdps * QualityFactor; } }
        public double DpsQ20 { get { return Dps - Pdps + PdpsQ20; } }

        // weapon damage (averages per hit, as shown on the item: quality and local mods included)
        public double PhysAvg, EleAvg, ChaosAvg, Aps, Crit;
        public double Pdps { get { return PhysAvg * Aps; } }
        public double Edps { get { return EleAvg * Aps; } }
        public double Dps { get { return (PhysAvg + EleAvg + ChaosAvg) * Aps; } }
        public bool IsWeapon { get { return Category != null && Category.StartsWith("weapon") && Aps > 0; } }

        // resistance sums (all mod types: implicit, explicit, runes, ...)
        public double FireRes, ColdRes, LightningRes, ChaosRes;
        public double EleResTotal { get { return FireRes + ColdRes + LightningRes; } }
        public double ResTotal { get { return EleResTotal + ChaosRes; } }

        public bool IsUnique { get { return Rarity == "Unique"; } }
        public bool IsGear
        {
            get { return Category != null && (Category.StartsWith("weapon") || Category.StartsWith("armour") || Category.StartsWith("accessory") || Category == "jewel" || Category.StartsWith("flask")); }
        }
        public string DisplayName { get { return string.IsNullOrEmpty(Name) ? BaseType : Name; } }
    }

    static class ItemParser
    {
        static readonly Dictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Rings","accessory.ring"}, {"Amulets","accessory.amulet"}, {"Belts","accessory.belt"},
            {"Helmets","armour.helmet"}, {"Body Armours","armour.chest"}, {"Gloves","armour.gloves"},
            {"Boots","armour.boots"}, {"Quivers","armour.quiver"}, {"Shields","armour.shield"},
            {"Foci","armour.focus"}, {"Bucklers","armour.buckler"},
            {"Claws","weapon.claw"}, {"Daggers","weapon.dagger"}, {"One Hand Swords","weapon.onesword"},
            {"One Hand Axes","weapon.oneaxe"}, {"One Hand Maces","weapon.onemace"}, {"Spears","weapon.spear"},
            {"Flails","weapon.flail"}, {"Two Hand Swords","weapon.twosword"}, {"Two Hand Axes","weapon.twoaxe"},
            {"Two Hand Maces","weapon.twomace"}, {"Quarterstaves","weapon.warstaff"}, {"Talismans","weapon.talisman"},
            {"Bows","weapon.bow"}, {"Crossbows","weapon.crossbow"}, {"Wands","weapon.wand"},
            {"Sceptres","weapon.sceptre"}, {"Staves","weapon.staff"}, {"Fishing Rods","weapon.rod"}, {"Traps","weapon.trap"},
            {"Life Flasks","flask.life"}, {"Mana Flasks","flask.mana"}, {"Charms","flask.charm"},
            {"Jewels","jewel"}, {"Skill Gems","gem.activegem"}, {"Support Gems","gem.supportgem"}, {"Meta Gems","gem.metagem"},
            {"Waystones","map.waystone"}, {"Tablet","map.tablet"}, {"Tablets","map.tablet"}, {"Precursor Tablets","map.tablet"},
            {"Relics","sanctum.relic"}, {"Omen","currency.omen"}, {"Omens","currency.omen"},
            {"Runes","currency.rune"}, {"Soul Cores","currency.soulcore"}, {"Idols","currency.idol"},
        };

        static readonly Regex Separator = new Regex(@"\n-{4,}[ \t]*(?:\n|$)", RegexOptions.Compiled);
        static readonly Regex Property = new Regex(@"^[A-Za-z][A-Za-z' ]{0,40}: ", RegexOptions.Compiled);
        static readonly Regex Tag = new Regex(@"\s*\((implicit|enchant|rune|crafted|fractured|desecrated|augmented|unscalable value|sanctified|mutated)\)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex DamageLine = new Regex(@"^(Physical|Elemental|Fire|Cold|Lightning|Chaos) Damage: (.+)$", RegexOptions.Compiled);
        static readonly Regex DamageRange = new Regex(@"(\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)", RegexOptions.Compiled);
        static readonly Regex ResistStat = new Regex(@"^#% to (all elemental resistances|all resistances|(fire|cold|lightning|chaos)(?: and (fire|cold|lightning|chaos))? resistances?)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex LocalDamageStat = new Regex(@"^(Adds # to # \w+ Damage|#% increased Physical Damage|#% increased Attack Speed|#% increased Elemental Damage with Attacks)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static double D(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }

        static readonly Regex AdvancedRange = new Regex(@"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)", RegexOptions.Compiled);
        // { Prefix Modifier "Hale" (Tier: 3) — Life }   /   { Implicit Modifier }   /   { Desecrated Suffix Modifier ... }
        static readonly Regex AdvancedHeader = new Regex(@"^\{\s*([A-Za-z ]*?)\s*Modifier(?:\s+""([^""]*)"")?(?:\s*\((?:Tier|Rank):\s*(\d+)\))?.*\}\s*$", RegexOptions.Compiled);

        static readonly Regex AffixAllowed = new Regex(@"^([+-]\d+) (Prefix|Suffix) Modifiers? allowed", RegexOptions.Compiled);

        class Cand
        {
            public string Line, Type, Affix, ModName;
            public int Tier, Group = -1;
            public double? RangeMin, RangeMax;
        }

        static void Attach(ParsedMod mod, Cand c)
        {
            mod.Affix = c.Affix;
            mod.Tier = c.Tier;
            mod.ModName = c.ModName;
            mod.RangeMin = c.RangeMin;
            mod.RangeMax = c.RangeMax;
        }

        public static ParsedItem Parse(string text, GameData data, int tolerancePercent)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (!text.StartsWith("Item Class:") && !text.StartsWith("Rarity:")) return null;

            var sections = Separator.Split(text)
                .Select(s => s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList())
                .Where(s => s.Count > 0).ToList();
            if (sections.Count == 0) return null;

            var it = new ParsedItem { Raw = text };
            var nameLines = new List<string>();
            foreach (var l in sections[0])
            {
                if (l.StartsWith("Item Class: ")) it.ItemClass = l.Substring(12).Trim();
                else if (l.StartsWith("Rarity: ")) it.Rarity = l.Substring(8).Trim();
                else nameLines.Add(l);
            }
            string cat;
            if (Categories.TryGetValue(it.ItemClass, out cat)) it.Category = cat;

            // Flags and properties first (identification affects how names are read).
            foreach (var sec in sections.Skip(1))
                foreach (var l in sec) ReadProperty(it, l);

            ResolveNames(it, nameLines, data);

            bool preferLocal = it.Category != null && (it.Category.StartsWith("weapon") || it.Category.StartsWith("armour"));
            for (int s = 1; s < sections.Count; s++)
            {
                var lines = sections[s];
                if (lines.Any(l => l.StartsWith("Note:"))) continue;
                var cands = new List<Cand>();
                Cand header = null; // last "{ Prefix Modifier ... }" header of the advanced copy (Ctrl+Alt+C)
                foreach (var raw in lines)
                {
                    var hm = AdvancedHeader.Match(raw);
                    if (hm.Success)
                    {
                        header = new Cand { Group = cands.Count + 1000 * s };
                        var kind = hm.Groups[1].Value;
                        header.Affix = kind.Contains("Prefix") ? "P" : kind.Contains("Suffix") ? "S" : null;
                        if (header.Affix != null)
                        {
                            it.AffixesKnown = true;
                            if (header.Affix == "P") it.Prefixes++; else it.Suffixes++;
                        }
                        header.ModName = hm.Groups[2].Success ? hm.Groups[2].Value : null;
                        // The advanced copy marks the kind only in the header ("{ Implicit Modifier — Mana }"),
                        // the lines below it carry no "(implicit)" tag.
                        header.Type = kind.Contains("Implicit") ? "implicit"
                                    : kind.Contains("Enchant") ? "enchant"
                                    : kind.Contains("Rune") || kind.Contains("Augment") ? "augment"
                                    : kind.Contains("Fractured") ? "fractured"
                                    : kind.Contains("Desecrated") ? "desecrated"
                                    : kind.Contains("Crafted") ? "crafted"
                                    : null;
                        int tier;
                        if (hm.Groups[3].Success && int.TryParse(hm.Groups[3].Value, out tier)) header.Tier = tier;
                        continue;
                    }
                    if (IsNotAMod(raw)) continue;
                    var am = AffixAllowed.Match(raw);
                    if (am.Success)
                    {
                        int n = int.Parse(am.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                        if (am.Groups[2].Value == "Prefix") it.ExtraPrefixes += n; else it.ExtraSuffixes += n;
                    }
                    var c = new Cand { Type = "explicit", Line = raw };
                    if (header != null)
                    {
                        c.Affix = header.Affix; c.ModName = header.ModName; c.Tier = header.Tier; c.Group = header.Group;
                        if (header.Type != null) c.Type = header.Type;
                    }
                    Match m;
                    while ((m = Tag.Match(c.Line)).Success)
                    {
                        var t = m.Groups[1].Value.ToLowerInvariant();
                        if (t == "implicit" || t == "enchant" || t == "crafted" || t == "fractured" || t == "desecrated") c.Type = t;
                        else if (t == "rune") c.Type = "augment";
                        c.Line = c.Line.Substring(0, m.Index);
                    }
                    // "+50(40-60) to maximum Life": keep the roll range, drop it from the text.
                    var ranges = AdvancedRange.Matches(c.Line).Cast<Match>().ToList();
                    if (ranges.Count > 0)
                    {
                        c.RangeMin = ranges.Average(r => D(r.Groups[1].Value));
                        c.RangeMax = ranges.Average(r => D(r.Groups[2].Value));
                    }
                    c.Line = AdvancedRange.Replace(c.Line, "").Trim();
                    if (c.Line.Length > 0) cands.Add(c);
                }
                int i = 0;
                while (i < cands.Count)
                {
                    ParsedMod mod = null;
                    if (i + 1 < cands.Count && cands[i].Type == cands[i + 1].Type && cands[i].Group == cands[i + 1].Group)
                        mod = MatchMod(data, cands[i].Line + "\n" + cands[i + 1].Line, cands[i].Type, preferLocal);
                    if (mod != null) { Attach(mod, cands[i]); it.Mods.Add(mod); i += 2; continue; }
                    mod = MatchMod(data, cands[i].Line, cands[i].Type, preferLocal);
                    if (mod != null) { Attach(mod, cands[i]); it.Mods.Add(mod); }
                    else if (Regex.IsMatch(cands[i].Line, @"\d")) it.Unmatched.Add(cands[i].Line);
                    i++;
                }
            }

            AddResistanceSums(it, data);
            AddSum(it, data, "attr", "pseudo.pseudo_total_attributes", "Suma atrybutów", AttributeStat);
            AddSum(it, data, "mana", "pseudo.pseudo_total_mana", "Suma many", ManaStat);
            AddSum(it, data, "life", "pseudo.pseudo_total_life", "Suma życia", LifeStat);
            ApplyDefaults(it, tolerancePercent);
            ResolveExchange(it, data);
            return it;
        }

        static bool IsNotAMod(string l)
        {
            if (l.StartsWith("{") || l.StartsWith("(") || l.StartsWith("\"")) return true; // advanced headers, reminder & flavour text
            if (l.EndsWith(":")) return true;
            if (Property.IsMatch(l)) return true;
            switch (l)
            {
                case "Corrupted": case "Unidentified": case "Mirrored": case "Sanctified": case "Split":
                case "Unmodifiable": case "Fractured Item": case "Twice Corrupted":
                    return true;
            }
            return l.StartsWith("Place into") || l.StartsWith("Right click") || l.StartsWith("Can be used")
                || l.StartsWith("Travel to") || l.StartsWith("Shift click") || l.StartsWith("Stack Size");
        }

        static void ReadProperty(ParsedItem it, string l)
        {
            Match m;
            bool aug = l.EndsWith("(augmented)");
            if ((m = DamageLine.Match(l)).Success)
            {
                if (aug) it.Augmented.Add("dmg");
                double sum = 0;
                foreach (Match r in DamageRange.Matches(m.Groups[2].Value))
                    sum += (D(r.Groups[1].Value) + D(r.Groups[2].Value)) / 2;
                switch (m.Groups[1].Value)
                {
                    case "Physical": it.PhysAvg += sum; break;
                    case "Chaos": it.ChaosAvg += sum; break;
                    default: it.EleAvg += sum; break;
                }
            }
            else if ((m = Regex.Match(l, @"^Attacks per Second: (\d+(?:\.\d+)?)")).Success) { it.Aps = D(m.Groups[1].Value); if (aug) it.Augmented.Add("aps"); }
            else if ((m = Regex.Match(l, @"^Critical (?:Hit|Strike) Chance: (\d+(?:\.\d+)?)%")).Success) { it.Crit = D(m.Groups[1].Value); if (aug) it.Augmented.Add("crit"); }
            else if ((m = Regex.Match(l, @"^Item Level: (\d+)")).Success) it.ItemLevel = int.Parse(m.Groups[1].Value);
            else if ((m = Regex.Match(l, @"^Quality(?: \([^)]*\))?: \+?(\d+)%")).Success) { it.Quality = int.Parse(m.Groups[1].Value); it.QualityTyped = l.StartsWith("Quality ("); if (aug) it.Augmented.Add("quality"); }
            else if ((m = Regex.Match(l, @"^Requires:? Level (\d+)")).Success) it.ReqLevel = int.Parse(m.Groups[1].Value);
            else if ((m = Regex.Match(l, @"^Sockets: ([A-Za-z \-]+)$")).Success) it.Sockets = m.Groups[1].Value.Count(char.IsLetter);
            else if ((m = Regex.Match(l, @"^Armour: (\d+)")).Success) { it.Armour = int.Parse(m.Groups[1].Value); if (aug) it.Augmented.Add("ar"); }
            else if ((m = Regex.Match(l, @"^Evasion Rating: (\d+)")).Success) { it.Evasion = int.Parse(m.Groups[1].Value); if (aug) it.Augmented.Add("ev"); }
            else if ((m = Regex.Match(l, @"^Energy Shield: (\d+)")).Success) { it.EnergyShield = int.Parse(m.Groups[1].Value); if (aug) it.Augmented.Add("es"); }
            else if ((m = Regex.Match(l, @"^Spirit: (\d+)")).Success) { it.Spirit = int.Parse(m.Groups[1].Value); if (aug) it.Augmented.Add("spirit"); }
            else if ((m = Regex.Match(l, @"^Level: (\d+)")).Success) it.GemLevel = int.Parse(m.Groups[1].Value);
            else if ((m = Regex.Match(l, @"^Waystone Tier: (\d+)")).Success) it.WaystoneTier = int.Parse(m.Groups[1].Value);
            else if ((m = Regex.Match(l, @"^Stack Size: ([\d,\. \u00a0]+)/")).Success)
            {
                int n;
                if (int.TryParse(Regex.Replace(m.Groups[1].Value, @"\D", ""), out n)) it.StackSize = n;
            }
            else if (l == "Corrupted" || l == "Twice Corrupted") it.Corrupted = true;
            else if (l == "Unidentified") it.Unidentified = true;
            else if (l == "Mirrored") it.Mirrored = true;
            else if (l == "Sanctified") it.Sanctified = true;
        }

        static void ResolveNames(ParsedItem it, List<string> names, GameData data)
        {
            if (names.Count == 0) return;
            if ((it.Rarity == "Rare" || it.Rarity == "Unique") && names.Count >= 2)
            {
                it.Name = names[0];
                it.BaseType = names[1];
            }
            else if (it.Rarity == "Magic")
            {
                var line = names[0];
                it.BaseType = data == null ? line : (data.BaseTypesByLength.FirstOrDefault(b => line.Contains(b)) ?? line);
            }
            else
            {
                var line = names[0];
                if (line.StartsWith("Superior ") && data != null && !data.BaseTypes.Contains(line)) line = line.Substring(9);
                it.BaseType = line;
            }
            // Rarity "Unique" with one line = unidentified unique: we only know the base.
        }

        static ParsedMod MatchMod(GameData data, string line, string type, bool preferLocal)
        {
            if (data == null) return null;
            var order = new List<string> { type };
            if (type == "fractured" || type == "desecrated" || type == "crafted") order.Add("explicit");
            foreach (var t in order)
            {
                double? value;
                var stat = data.FindStat(t, line, preferLocal, out value);
                if (stat != null)
                    return new ParsedMod { Line = line.Replace("\n", " "), Type = type, Stat = stat, Value = value };
            }
            return null;
        }

        /// <summary>Sums fire/cold/lightning/chaos resistance from every mod and adds trade "pseudo" filters for it.</summary>
        static void AddResistanceSums(ParsedItem it, GameData data)
        {
            foreach (var m in it.Mods)
            {
                if (m.Stat == null || !m.Value.HasValue) continue;
                var text = m.Stat.Text.EndsWith(" (Local)") ? m.Stat.Text.Substring(0, m.Stat.Text.Length - 8) : m.Stat.Text;
                var r = ResistStat.Match(text);
                if (!r.Success) continue;
                var v = m.Value.Value;
                var what = r.Groups[1].Value.ToLowerInvariant();
                m.IsResist = true;
                if (what == "all elemental resistances") { it.FireRes += v; it.ColdRes += v; it.LightningRes += v; continue; }
                if (what == "all resistances") { it.FireRes += v; it.ColdRes += v; it.LightningRes += v; it.ChaosRes += v; continue; }
                foreach (var g in new[] { r.Groups[2], r.Groups[3] })
                {
                    if (!g.Success) continue;
                    switch (g.Value.ToLowerInvariant())
                    {
                        case "fire": it.FireRes += v; break;
                        case "cold": it.ColdRes += v; break;
                        case "lightning": it.LightningRes += v; break;
                        case "chaos": it.ChaosRes += v; break;
                    }
                }
            }
            if (data == null) return;
            var sums = new List<ParsedMod>();
            StatEntry st;
            if (it.EleResTotal != 0 && data.PseudoById.TryGetValue("pseudo.pseudo_total_elemental_resistance", out st))
                sums.Add(new ParsedMod { Line = "Suma odporności na żywioły: " + Signed(it.EleResTotal) + "%", Type = "pseudo", Stat = st, Value = it.EleResTotal });
            if (it.ChaosRes != 0 && it.EleResTotal != 0 && data.PseudoById.TryGetValue("pseudo.pseudo_total_resistance", out st))
                sums.Add(new ParsedMod { Line = "Suma wszystkich odporności (z chaosem): " + Signed(it.ResTotal) + "%", Type = "pseudo", Stat = st, Value = it.ResTotal });
            it.Mods.InsertRange(0, sums);
        }

        static readonly Regex LifeStat = new Regex(@"^# to maximum Life$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex ManaStat = new Regex(@"^# to maximum Mana$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex AttributeStat = new Regex(@"^# to (all Attributes|(?:Strength|Dexterity|Intelligence)(?: and (?:Strength|Dexterity|Intelligence))?)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Adds a trade "pseudo" sum when at least two lines add up (e.g. implicit + explicit life): then the total is what
        /// buyers compare. A single line stays a normal mod filter.
        /// </summary>
        static void AddSum(ParsedItem it, GameData data, string kind, string pseudoId, string label, Regex stat)
        {
            StatEntry st;
            if (data == null || it.IsUnique || !it.IsGear || !data.PseudoById.TryGetValue(pseudoId, out st)) return;
            var parts = it.Mods.Where(m => m.Type != "pseudo" && m.Stat != null && m.Value.HasValue
                                           && stat.IsMatch(m.Stat.Text.Replace(" (Local)", "").TrimStart('+'))).ToList();
            if (parts.Count < 2) return;
            double sum = 0;
            foreach (var m in parts)
            {
                m.SumOf = kind;
                var text = m.Stat.Text.ToLowerInvariant();
                sum += m.Value.Value * (kind != "attr" ? 1 : text.Contains("all attributes") ? 3 : text.Contains(" and ") ? 2 : 1);
            }
            if (sum <= 0) return;
            it.Mods.Insert(0, new ParsedMod { Line = label + ": " + Signed(sum), Type = "pseudo", Stat = st, Value = sum, SumOf = kind });
        }

        static string Signed(double v)
        {
            return (v > 0 ? "+" : "") + v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Like Exiled Exchange 2: a positive roll gets only a min (value − tolerance%), a negative roll only a max
        /// (value + tolerance%). With the advanced copy the bound is clamped to the mod tier's roll range.
        /// </summary>
        public static void SetDefaultBounds(ParsedMod m, int tolerance)
        {
            m.Min = m.Max = null;
            if (!m.Value.HasValue) return;
            var v = m.Value.Value;
            bool integral = Math.Abs(v - Math.Round(v)) < 1e-9 || Math.Abs(v) >= 10;
            var delta = Math.Abs(v) * tolerance / 100.0;
            if (v > 0)
            {
                var min = integral ? Math.Floor(v - delta) : Math.Round(v - delta, 1);
                if (m.RangeMin.HasValue && m.RangeMin.Value > 0) min = Math.Max(min, Math.Floor(m.RangeMin.Value));
                m.Min = Math.Max(integral ? 1 : 0.1, min);
            }
            else if (v < 0)
            {
                var max = integral ? Math.Ceiling(v + delta) : Math.Round(v + delta, 1);
                if (m.RangeMax.HasValue && m.RangeMax.Value < 0) max = Math.Min(max, Math.Ceiling(m.RangeMax.Value));
                m.Max = Math.Min(integral ? -1 : -0.1, max);
            }
        }

        public static void ApplyDefaults(ParsedItem it, int tolerance)
        {
            bool searchByMods = !it.IsUnique && (it.Rarity == "Rare" || it.Rarity == "Magic");
            // On weapons the price comes from DPS; resistances there are left off by default.
            bool useEleSum = searchByMods && it.EleResTotal > 0 && !it.IsWeapon;
            bool useDps = searchByMods && it.IsWeapon && it.Dps > 0;
            foreach (var m in it.Mods)
            {
                SetDefaultBounds(m, tolerance);
                // Rares/magic: search by explicit-type mods. Uniques: name is enough.
                // Negative values ("10% reduced ...") are left off: on trade a lower value is better there.
                m.Enabled = searchByMods
                            && m.Type != "implicit" && m.Type != "enchant" && m.Type != "augment"
                            && !(m.Value.HasValue && m.Value.Value < 0);

                if (m.Type == "pseudo")
                    // The elemental sum replaces the single resistances; the sum with chaos is optional.
                    m.Enabled = searchByMods && (m.SumOf != null ? m.SumOf != "attr" : useEleSum && m.Stat.Id == "pseudo.pseudo_total_elemental_resistance");
                else if (searchByMods && (m.SumOf == "life" || m.SumOf == "mana"))
                    m.Enabled = false; // the sum replaces the single lines
                else if (useEleSum && m.IsResist && !IsChaosOnly(m))
                    m.Enabled = false;
                else if (it.IsWeapon && m.IsResist)
                    m.Enabled = false;

                // A DPS filter already covers local damage / attack speed mods.
                if (useDps && m.Type != "pseudo" && LocalDamageStat.IsMatch(m.Stat.Text.Replace(" (Local)", "")))
                    m.Enabled = false;
            }
        }

        static bool IsChaosOnly(ParsedMod m)
        {
            var t = m.Stat.Text.ToLowerInvariant();
            return t.StartsWith("#% to chaos resistance");
        }

        static void ResolveExchange(ParsedItem it, GameData data)
        {
            if (data == null) return;
            if (it.Rarity == "Rare" || it.Rarity == "Unique" || it.Rarity == "Magic") return;
            var cands = new List<string> { it.BaseType };
            if (it.GemLevel > 0) cands.Add(it.BaseType + " (Level " + it.GemLevel + ")");
            if (it.WaystoneTier > 0) cands.Add("Waystone (Tier " + it.WaystoneTier + ")");
            foreach (var c in cands)
            {
                string id;
                if (!string.IsNullOrEmpty(c) && data.ExchangeIdByName.TryGetValue(c, out id)) { it.ExchangeId = id; return; }
            }
        }
    }
}
