using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Poe2Overlay
{
    /// <summary>One item property filter (item level, DPS, rarity, ...) – a clickable row in the window.</summary>
    class PropFilter
    {
        public string Key;            // rarity, ilvl, req, sockets, quality, ar, ev, es, spirit, dps, pdps, edps, crit, aps, gem, tier, corrupted
        public string Group, Id;      // trade filter group and id, e.g. type_filters / ilvl
        public bool Enabled;
        public double? Min, Max;
        public string Option;         // option filters (rarity, corrupted)
        public double Value;          // the item's own value
        public bool IsOption { get { return Key == "rarity" || Key == "corrupted"; } }
    }

    class SearchOptions
    {
        public string League;
        public string Status = "available";
        public bool UseBase = true;       // search the exact base type (false = the item category)
        public string PriceCurrency;      // trade price filter option (null = Exalted Orb equivalent)
        public string Indexed;            // trade "listed within" option (null = any time)
        public string ExchangeHave = "exalted";
        public readonly List<PropFilter> Props = new List<PropFilter>();

        /// <summary>Not a trade filter group: the id is a stat, sent with the mods.</summary>
        public const string StatGroup = "stats";

        public PropFilter Prop(string key) { return Props.FirstOrDefault(p => p.Key == key); }

        PropFilter Add(string key, string group, string id, double value)
        {
            var p = new PropFilter { Key = key, Group = group, Id = id, Value = value };
            Props.Add(p);
            return p;
        }

        /// <summary>All property filters the item can use, switched off; profiles switch them on.</summary>
        public static SearchOptions ForItem(ParsedItem it, int tolerance)
        {
            var o = new SearchOptions();
            if (it.ExchangeId != null) return o;
            if (it.IsGear || it.IsUnique)
            {
                var r = o.Add("rarity", "type_filters", "rarity", 0);
                r.Option = it.IsUnique ? "unique" : RarityOption(it.Rarity);
            }
            if (it.ItemLevel > 0 && !it.IsUnique) o.Add("ilvl", "type_filters", "ilvl", it.ItemLevel).Min = it.ItemLevel;
            if (it.ReqLevel > 0 && it.IsGear) o.Add("req", "req_filters", "lvl", it.ReqLevel).Max = it.ReqLevel;
            if (it.Sockets > 0) o.Add("sockets", "equipment_filters", "rune_sockets", it.Sockets).Min = it.Sockets;
            if (it.Quality > 0) o.Add("quality", "type_filters", "quality", it.Quality).Min = it.Quality;
            // defences and physical damage as trade counts them: at 20% quality
            double q = it.QualityFactor;
            if (it.Armour > 0) o.Add("ar", "equipment_filters", "ar", Math.Round(it.Armour * q)).Min = MinOf(it.Armour * q, tolerance);
            if (it.Evasion > 0) o.Add("ev", "equipment_filters", "ev", Math.Round(it.Evasion * q)).Min = MinOf(it.Evasion * q, tolerance);
            if (it.EnergyShield > 0) o.Add("es", "equipment_filters", "es", Math.Round(it.EnergyShield * q)).Min = MinOf(it.EnergyShield * q, tolerance);
            if (it.Spirit > 0) o.Add("spirit", "equipment_filters", "spirit", it.Spirit).Min = MinOf(it.Spirit, tolerance);
            if (it.IsWeapon)
            {
                o.Add("dps", "equipment_filters", "dps", Math.Round(it.DpsQ20, 1)).Min = MinOf(it.DpsQ20, tolerance);
                if (it.Pdps > 0) o.Add("pdps", "equipment_filters", "pdps", Math.Round(it.PdpsQ20, 1)).Min = MinOf(it.PdpsQ20, tolerance);
                if (it.Edps > 0) o.Add("edps", "equipment_filters", "edps", Math.Round(it.Edps, 1)).Min = MinOf(it.Edps, tolerance);
                if (it.Crit > 0) o.Add("crit", "equipment_filters", "crit", it.Crit).Min = it.Crit;
                if (it.Aps > 0) o.Add("aps", "equipment_filters", "aps", it.Aps).Min = it.Aps;
            }
            if (it.AffixesKnown && it.Craftable && it.IsGear)
            {
                if (it.OpenPrefixes > 0) o.Add("openp", StatGroup, "pseudo.pseudo_number_of_empty_prefix_mods", it.OpenPrefixes).Min = it.OpenPrefixes;
                if (it.OpenSuffixes > 0) o.Add("opens", StatGroup, "pseudo.pseudo_number_of_empty_suffix_mods", it.OpenSuffixes).Min = it.OpenSuffixes;
            }
            if (it.GemLevel > 0) o.Add("gem", "misc_filters", "gem_level", it.GemLevel).Min = it.GemLevel;
            if (it.WaystoneTier > 0)
            {
                var t = o.Add("tier", "map_filters", "map_tier", it.WaystoneTier);
                t.Min = t.Max = it.WaystoneTier;
            }
            o.Add("corrupted", "misc_filters", "corrupted", 0).Option = it.Corrupted ? "true" : "false";
            return o;
        }

        public static string RarityOption(string rarity)
        {
            switch (rarity)
            {
                case "Normal": return "normal";
                case "Magic": return "magic";
                case "Rare": return "rare";
                case "Unique": return "unique";
                default: return "nonunique";
            }
        }

        public static double MinOf(double v, int tolerance) { return Math.Floor(v * (100 - tolerance) / 100.0); }
    }

    /// <summary>
    /// Search profiles, like PoE Overlay II: Crafting Base (base + item level, no mods), Quick Price
    /// (only the filters that matter most), Exact Match (every mod at its value), Broad (every
    /// relevant mod at −tolerance%).
    /// </summary>
    static class Profiles
    {
        public const string Base = "base", Quick = "quick", Exact = "exact", Broad = "broad";

        public static string Label(string p, int tolerance)
        {
            switch (p)
            {
                case Base: return "Baza do craftu";
                case Quick: return "Szybka wycena";
                case Exact: return "Dokładnie";
                default: return "Szeroko (−" + tolerance + "%)";
            }
        }

        public static List<string> For(ParsedItem it)
        {
            var l = new List<string>();
            if (it.ExchangeId != null) return l;
            bool craftable = it.IsGear && !it.IsUnique;
            if (craftable && (it.Rarity == "Normal" || it.Rarity == "Magic")) l.Add(Base);
            l.Add(Quick);
            if (it.Mods.Count > 0 || it.IsWeapon) { l.Add(Exact); if (!it.IsUnique) l.Add(Broad); }
            return l;
        }

        public static string Default(ParsedItem it)
        {
            var l = For(it);
            if (l.Contains(Base) && (it.Rarity == "Normal" || it.Mods.Count(m => m.Type == "explicit") == 0)) return Base;
            if (l.Contains(Broad) && (it.Rarity == "Rare" || it.Rarity == "Magic")) return Broad;
            return l.Count > 0 ? l[0] : Quick;
        }

        /// <summary>Sets mods and property filters of the item and options for the profile.</summary>
        public static void Apply(ParsedItem it, SearchOptions o, string profile, int tolerance)
        {
            var fresh = SearchOptions.ForItem(it, profile == Exact ? 0 : profile == Quick ? Math.Max(tolerance, 20) : tolerance);
            o.Props.Clear();
            o.Props.AddRange(fresh.Props);
            ItemParser.ApplyDefaults(it, profile == Exact ? 0 : profile == Quick ? Math.Max(tolerance, 20) : tolerance);
            bool rareOrMagic = !it.IsUnique && (it.Rarity == "Rare" || it.Rarity == "Magic");
            o.UseBase = !(rareOrMagic && it.IsGear) || profile == Base;

            Action<string, bool> on = (k, v) => { var p = o.Prop(k); if (p != null) p.Enabled = v; };
            on("rarity", it.IsGear || it.IsUnique);
            on("gem", true);
            on("tier", true);
            on("corrupted", it.IsUnique || it.Rarity == "Gem" || profile == Exact);
            if (it.Rarity == "Gem") on("quality", true);

            if (it.IsWeapon && rareOrMagic && profile != Base)
            {
                // the dominant damage type
                if (it.Pdps >= it.Edps * 3) on("pdps", true);
                else if (it.Edps >= it.Pdps * 3) on("edps", true);
                else on("dps", true);
            }

            switch (profile)
            {
                case Base:
                    foreach (var m in it.Mods) m.Enabled = false;
                    on("ilvl", true);
                    if (o.Prop("ilvl") != null) o.Prop("ilvl").Min = it.ItemLevel;
                    break;
                case Quick:
                    if (it.IsUnique) { foreach (var m in it.Mods) m.Enabled = false; break; }
                    // keep the strongest: sums, and mods of tier 1–2 when tiers are known
                    bool tiers = it.Mods.Any(m => m.Tier > 0);
                    foreach (var m in it.Mods.Where(m => m.Enabled && m.Type != "pseudo"))
                        if (tiers && (m.Tier == 0 || m.Tier > 2)) m.Enabled = false;
                    break;
                case Exact:
                    foreach (var m in it.Mods)
                    {
                        if (m.Type == "pseudo" || m.Type == "implicit" || m.Type == "enchant" || m.Type == "augment") continue;
                        if (!m.Value.HasValue) continue;
                        m.Enabled = !it.Mods.Any(x => x.Type == "pseudo" && x.Enabled && (x.SumOf != null ? x.SumOf == m.SumOf : m.IsResist));
                        if (m.Value.Value < 0) { m.Min = null; m.Max = m.Value; } else { m.Min = m.Value; m.Max = null; }
                    }
                    if (it.IsUnique) on("corrupted", true);
                    break;
            }
        }
    }

    class Listing
    {
        public string ItemName;      // name + base of the listed item
        public List<string> ItemMods = new List<string>();
        public double Dps;
        public int Quality, GemLevel;
        public string Note;
        public double Amount;
        public string Currency;
        public double? InExalted;
        public string Account;
        public string Character;
        public bool Online;
        public DateTime Indexed;
        public int Ilvl;
        public bool Corrupted;
        public string Whisper;
        public long Stock;           // exchange only
        public double GetAmount;     // exchange only: items you get for Amount of Currency
    }

    class SearchResult
    {
        public bool IsExchange;
        public int Total;
        public string Url;
        public List<Listing> Listings = new List<Listing>();
        public string HaveCurrency;
        public bool FromCache;       // served from memory, no request was sent
        public DateTime Time = DateTime.UtcNow;
        public string QueryId;       // item search: id for fetching more listings
        public List<string> Hashes = new List<string>();

        public SearchResult CachedCopy()
        {
            return new SearchResult
            {
                IsExchange = IsExchange, Total = Total, Url = Url, Listings = Listings, HaveCurrency = HaveCurrency,
                FromCache = true, Time = Time, QueryId = QueryId, Hashes = Hashes
            };
        }

        public bool CanLoadMore { get { return !IsExchange && QueryId != null && Listings.Count < Hashes.Count; } }
    }

    class PriceService
    {
        readonly TradeApi api;
        readonly Dictionary<string, double> exaltedRates = new Dictionary<string, double>();
        DateTime ratesTime = DateTime.MinValue;
        readonly object ratesLock = new object();

        public PriceService(TradeApi api) { this.api = api; }

        /// <summary>Use of the trade search limit, for the overlay footer.</summary>
        public string SearchLimitStatus { get { return api.LimitStatus("search"); } }

        // ---- result cache: the same filters within a few minutes = no new request -------------

        static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(3);
        readonly Dictionary<string, SearchResult> cache = new Dictionary<string, SearchResult>();
        readonly object cacheLock = new object();

        static string SearchKey(ParsedItem it, SearchOptions o, int max)
        {
            return "s|" + o.League + "|" + max + "|" + J.Stringify(BuildQuery(it, o));
        }

        static string ExchangeKey(string league, string want, string have) { return "e|" + league + "|" + want + "|" + have; }

        string KeyFor(ParsedItem it, SearchOptions o, int max)
        {
            return it.ExchangeId != null ? ExchangeKey(o.League, it.ExchangeId, o.ExchangeHave) : SearchKey(it, o, max);
        }

        SearchResult FromCache(string key)
        {
            lock (cacheLock)
            {
                SearchResult r;
                if (!cache.TryGetValue(key, out r)) return null;
                if (DateTime.UtcNow - r.Time > CacheTtl) { cache.Remove(key); return null; }
                return r.CachedCopy();
            }
        }

        void ToCache(string key, SearchResult r)
        {
            lock (cacheLock)
            {
                if (cache.Count >= 100)
                {
                    var now = DateTime.UtcNow;
                    foreach (var k in cache.Where(kv => now - kv.Value.Time > CacheTtl).Select(kv => kv.Key).ToList()) cache.Remove(k);
                    if (cache.Count >= 100) cache.Remove(cache.OrderBy(kv => kv.Value.Time).First().Key);
                }
                cache[key] = r;
            }
        }

        /// <summary>Drops the remembered result, so the refresh button really asks trade again.</summary>
        public void Forget(ParsedItem it, SearchOptions o, int max)
        {
            lock (cacheLock) cache.Remove(KeyFor(it, o, max));
        }

        // ---- 7-day trend of exchange items (poe.ninja, no trade rate limit) -------------------

        public class Trend { public double Change; public double[] Data; }

        static readonly string[] NinjaTypes = { "Currency", "Fragments", "Runes", "Essences", "SoulCores", "Idols", "UncutGems", "Ritual",
            "Expedition", "Delirium", "Breach", "Abyss", "LineageSupportGems", "Verisium" };
        readonly Dictionary<string, Trend> trends = new Dictionary<string, Trend>(StringComparer.OrdinalIgnoreCase);
        string trendsLeague;
        DateTime trendsTime = DateTime.MinValue;
        readonly object trendLock = new object();

        /// <summary>7-day price change of an exchange item, or null. Downloads poe.ninja data at most once an hour.</summary>
        public Trend GetTrend(string league, string exchangeId)
        {
            lock (trendLock)
            {
                if (trendsLeague != league || (DateTime.UtcNow - trendsTime).TotalMinutes > 60)
                {
                    trendsLeague = league;
                    trendsTime = DateTime.UtcNow;
                    trends.Clear();
                    foreach (var type in NinjaTypes)
                    {
                        try
                        {
                            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(
                                "https://poe.ninja/poe2/api/economy/exchange/current/overview?league=" + TradeApi.Esc(league) + "&type=" + type);
                            req.UserAgent = "poe2-price-overlay/1.1";
                            req.Timeout = 8000;
                            req.AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
                            string text;
                            using (var resp = req.GetResponse())
                            using (var r = new System.IO.StreamReader(resp.GetResponseStream(), System.Text.Encoding.UTF8)) text = r.ReadToEnd();
                            foreach (var line in J.Arr(J.Get(J.Parse(text), "lines")))
                            {
                                var id = J.Str(line, "id");
                                if (id == null || trends.ContainsKey(id)) continue;
                                var data = J.Arr(J.Get(line, "sparkline", "data")).Where(x => x != null)
                                    .Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToArray();
                                trends[id] = new Trend { Change = J.Num(line, "sparkline", "totalChange") ?? 0, Data = data };
                            }
                        }
                        catch { /* poe.ninja is optional */ }
                    }
                }
                Trend t;
                return trends.TryGetValue(exchangeId, out t) ? t : null;
            }
        }

        /// <summary>True when these filters were searched recently: showing them again costs no request.</summary>
        public bool IsCached(ParsedItem it, SearchOptions o, int max) { return FromCache(KeyFor(it, o, max)) != null; }

        /// <summary>How long until the next search for this item may be sent (0 = now).</summary>
        public TimeSpan WaitFor(ParsedItem it) { return api.TimeUntilFree(it.ExchangeId != null ? "exchange" : "search"); }

        public static string Short(string currency)
        {
            switch (currency)
            {
                case "exalted": return "ex";
                case "divine": return "div";
                case "chaos": return "c";
                case "annul": return "annul";
                case "regal": return "regal";
                case "alch": return "alch";
                default: return currency ?? "?";
            }
        }

        // ---- item search ---------------------------------------------------------------------

        public static Dictionary<string, object> BuildQuery(ParsedItem it, SearchOptions o)
        {
            var query = new Dictionary<string, object>();
            query["status"] = new Dictionary<string, object> { { "option", o.Status } };

            // group -> filter id -> value
            var groups = new Dictionary<string, Dictionary<string, object>>();
            Action<string, string, object> put = (g, id, v) =>
            {
                Dictionary<string, object> d;
                if (!groups.TryGetValue(g, out d)) groups[g] = d = new Dictionary<string, object>();
                d[id] = v;
            };

            if (it.IsUnique)
            {
                if (!it.Unidentified && !string.IsNullOrEmpty(it.Name)) query["name"] = it.Name;
                query["type"] = it.BaseType;
            }
            else if (o.UseBase || it.Category == null || !it.IsGear) query["type"] = it.BaseType;
            else put("type_filters", "category", Opt(it.Category));

            bool rarityDone = false;
            var statFilters = new List<object>();
            foreach (var p in o.Props.Where(p => p.Enabled))
            {
                if (p.IsOption)
                {
                    if (string.IsNullOrEmpty(p.Option)) continue;
                    put(p.Group, p.Id, Opt(p.Option));
                    if (p.Key == "rarity") rarityDone = true;
                    continue;
                }
                if (!p.Min.HasValue && !p.Max.HasValue) continue;
                var v = new Dictionary<string, object>();
                if (p.Min.HasValue) v["min"] = p.Min.Value;
                if (p.Max.HasValue) v["max"] = p.Max.Value;
                if (p.Group == SearchOptions.StatGroup)
                {
                    statFilters.Add(new Dictionary<string, object> { { "id", p.Id }, { "value", v }, { "disabled", false } });
                    continue;
                }
                put(p.Group, p.Id, v);
            }
            if (it.IsUnique && !rarityDone) put("type_filters", "rarity", Opt("unique"));
            if (!string.IsNullOrEmpty(o.PriceCurrency)) put("trade_filters", "price", Opt(o.PriceCurrency));
            if (!string.IsNullOrEmpty(o.Indexed)) put("trade_filters", "indexed", Opt(o.Indexed));

            if (groups.Count > 0)
            {
                var filters = new Dictionary<string, object>();
                foreach (var g in groups) filters[g.Key] = Wrap(g.Value);
                query["filters"] = filters;
            }

            foreach (var m in it.Mods.Where(m => m.Enabled && m.Stat != null))
            {
                var value = new Dictionary<string, object>();
                if (m.Min.HasValue) value["min"] = m.Min.Value;
                if (m.Max.HasValue) value["max"] = m.Max.Value;
                statFilters.Add(new Dictionary<string, object> { { "id", m.Stat.Id }, { "value", value }, { "disabled", false } });
            }
            query["stats"] = new object[] { new Dictionary<string, object> { { "type", "and" }, { "filters", statFilters } } };

            return new Dictionary<string, object>
            {
                { "query", query },
                { "sort", new Dictionary<string, object> { { "price", "asc" } } }
            };
        }

        static Dictionary<string, object> Opt(string v) { return new Dictionary<string, object> { { "option", v } }; }
        static Dictionary<string, object> Min(int v) { return new Dictionary<string, object> { { "min", v } }; }
        static Dictionary<string, object> Wrap(Dictionary<string, object> f) { return new Dictionary<string, object> { { "filters", f } }; }

        public SearchResult Search(ParsedItem it, SearchOptions o, int maxListings)
        {
            return Search(it, o, maxListings, null);
        }

        /// <param name="cancelled">Checked between requests: when it returns true the search stops early (returns null).</param>
        public SearchResult Search(ParsedItem it, SearchOptions o, int maxListings, Func<bool> cancelled)
        {
            var key = SearchKey(it, o, maxListings);
            var hit = FromCache(key);
            if (hit != null) return hit;

            var league = TradeApi.Esc(o.League);
            var resp = api.Post("search", "/api/trade2/search/poe2/" + league, BuildQuery(it, o));
            var id = J.Str(resp, "id");
            if (string.IsNullOrEmpty(id)) throw new TradeException("Trade nie zwrócił wyniku wyszukiwania – spróbuj ponownie.");
            var res = new SearchResult();
            res.Total = (int)(J.Num(resp, "total") ?? 0);
            res.Url = TradeApi.Site + "/trade2/search/poe2/" + league + "/" + id;
            res.QueryId = id;
            res.Hashes = J.Arr(J.Get(resp, "result")).Select(h => Convert.ToString(h)).Take(100).ToList();

            for (int i = 0; i < Math.Min(maxListings, res.Hashes.Count); i += 10)
            {
                if (cancelled != null && cancelled()) return null;
                res.Listings.AddRange(Fetch(res.Hashes.Skip(i).Take(Math.Min(10, maxListings - i)), id));
            }
            ConvertListings(res.Listings);
            ToCache(key, res);
            return res;
        }

        /// <summary>Next (up to) 10 listings of a search: one fetch request, no new search.</summary>
        public List<Listing> FetchMore(SearchResult res)
        {
            if (!res.CanLoadMore) return new List<Listing>();
            var more = Fetch(res.Hashes.Skip(res.Listings.Count).Take(10), res.QueryId);
            ConvertListings(more);
            return more;
        }

        List<Listing> Fetch(IEnumerable<string> hashes, string queryId)
        {
            var list = new List<Listing>();
            var chunk = string.Join(",", hashes);
            if (chunk.Length == 0) return list;
            var f = api.Get("fetch", "/api/trade2/fetch/" + chunk + "?query=" + queryId);
            foreach (var r in J.Arr(J.Get(f, "result")))
            {
                if (r == null) continue;
                var l = new Listing();
                l.Amount = J.Num(r, "listing", "price", "amount") ?? 0;
                l.Currency = J.Str(r, "listing", "price", "currency");
                l.Account = J.Str(r, "listing", "account", "name");
                l.Character = J.Str(r, "listing", "account", "lastCharacterName");
                l.Online = J.Get(r, "listing", "account", "online") != null;
                l.Whisper = J.Str(r, "listing", "whisper");
                DateTime.TryParse(J.Str(r, "listing", "indexed"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out l.Indexed);
                l.Ilvl = (int)(J.Num(r, "item", "ilvl") ?? 0);
                l.Corrupted = J.Bool(r, "item", "corrupted");
                l.Note = J.Str(r, "item", "note");
                var name = J.Str(r, "item", "name");
                var type = J.Str(r, "item", "typeLine");
                l.ItemName = string.IsNullOrEmpty(name) ? type : name + ", " + type;
                l.Dps = J.Num(r, "item", "extended", "dps") ?? 0;
                foreach (var p in J.Arr(J.Get(r, "item", "properties")))
                {
                    var pn = StripMarkup(J.Str(p, "name") ?? "");
                    var vals = J.Arr(J.Get(p, "values")).FirstOrDefault();
                    var pv = vals == null ? null : Convert.ToString(J.Arr(vals).FirstOrDefault(), CultureInfo.InvariantCulture);
                    if (pv == null) continue;
                    var digits = new string(pv.Where(char.IsDigit).ToArray());
                    int n;
                    if (!int.TryParse(digits, out n)) continue;
                    if (pn == "Quality") l.Quality = n;
                    else if (pn == "Level") l.GemLevel = n;
                }
                foreach (var kind in new[] { "enchantMods", "implicitMods", "runeMods", "fracturedMods", "explicitMods", "desecratedMods", "craftedMods" })
                    foreach (var m in J.Arr(J.Get(r, "item", kind)))
                        l.ItemMods.Add(StripMarkup(Convert.ToString(m)));
                list.Add(l);
            }
            return list;
        }

        static readonly System.Text.RegularExpressions.Regex Markup =
            new System.Text.RegularExpressions.Regex(@"\[([^\]|]+)\|([^\]]+)\]|\[([^\]|]+)\]");

        public static string StripMarkup(string s)
        {
            return Markup.Replace(s ?? "", m => m.Groups[2].Success ? m.Groups[2].Value : (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value));
        }

        // ---- currency exchange -------------------------------------------------------------

        public SearchResult Exchange(string league, string wantId, string haveId)
        {
            var key = ExchangeKey(league, wantId, haveId);
            var hit = FromCache(key);
            if (hit != null) return hit;
            var leagueEsc = TradeApi.Esc(league);
            var body = new Dictionary<string, object>
            {
                { "query", new Dictionary<string, object> {
                    { "status", Opt("online") },
                    { "have", new[] { haveId } },
                    { "want", new[] { wantId } } } },
                { "sort", new Dictionary<string, object> { { "have", "asc" } } },
                { "engine", "new" }
            };
            var resp = api.Post("exchange", "/api/trade2/exchange/poe2/" + leagueEsc, body);
            var res = new SearchResult { IsExchange = true, HaveCurrency = haveId };
            res.Url = TradeApi.Site + "/trade2/exchange/poe2/" + leagueEsc + "/" + J.Str(resp, "id");
            var results = J.Obj(J.Get(resp, "result"));
            if (results != null)
            {
                foreach (var r in results.Values)
                {
                    var offer = J.Arr(J.Get(r, "listing", "offers")).FirstOrDefault();
                    if (offer == null) continue;
                    var pay = J.Num(offer, "exchange", "amount") ?? 0;
                    var get = J.Num(offer, "item", "amount") ?? 0;
                    if (pay <= 0 || get <= 0) continue;
                    var l = new Listing();
                    l.Amount = pay;
                    l.GetAmount = get;
                    l.Currency = J.Str(offer, "exchange", "currency");
                    l.Stock = (long)(J.Num(offer, "item", "stock") ?? 0);
                    l.Account = J.Str(r, "listing", "account", "name");
                    l.Character = J.Str(r, "listing", "account", "lastCharacterName");
                    l.Online = J.Get(r, "listing", "account", "online") != null;
                    DateTime.TryParse(J.Str(r, "listing", "indexed"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out l.Indexed);
                    var w = J.Str(r, "listing", "whisper");
                    var wItem = J.Str(offer, "item", "whisper");
                    var wPay = J.Str(offer, "exchange", "whisper");
                    if (w != null && wItem != null && wPay != null)
                        l.Whisper = w.Replace("{0}", wItem.Replace("{0}", Fmt(get))).Replace("{1}", wPay.Replace("{0}", Fmt(pay)));
                    res.Listings.Add(l);
                }
            }
            res.Listings = res.Listings.OrderBy(l => l.Amount / l.GetAmount).ToList();
            res.Total = res.Listings.Count;
            ToCache(key, res);
            return res;
        }

        // ---- rates (for the "≈ ex" column) ---------------------------------------------------

        public void ConvertListings(List<Listing> listings)
        {
            var rates = CachedRates();
            foreach (var l in listings)
            {
                double r;
                if (l.Currency == "exalted") l.InExalted = l.Amount;
                else if (l.Currency != null && rates.TryGetValue(l.Currency, out r)) l.InExalted = l.Amount * r;
            }
        }

        bool ratesBusy;

        /// <summary>
        /// Rates known right now; never waits and never sends a request itself. When they are old,
        /// a refresh starts in the background (used by the next search).
        /// </summary>
        public Dictionary<string, double> CachedRates()
        {
            bool refresh;
            Dictionary<string, double> copy;
            lock (ratesLock)
            {
                copy = new Dictionary<string, double>(exaltedRates);
                refresh = !ratesBusy && (DateTime.UtcNow - ratesTime).TotalMinutes >= 30;
            }
            if (refresh) System.Threading.Tasks.Task.Run(() => { try { GetRates(); } catch { } });
            return copy;
        }

        /// <summary>
        /// Exalted Orbs per 1 unit of divine / chaos (2 exchange requests), refreshed at most every 30 min.
        /// After a failure the next try is in 5 min, so errors never turn into extra requests on every search.
        /// Only one refresh runs at a time.
        /// </summary>
        public Dictionary<string, double> GetRates()
        {
            lock (ratesLock)
            {
                if (ratesBusy || (DateTime.UtcNow - ratesTime).TotalMinutes < 30) return new Dictionary<string, double>(exaltedRates);
                ratesBusy = true;
            }
            var fresh = new Dictionary<string, double>();
            try
            {
                var leagueForRates = CurrentLeague;
                if (!string.IsNullOrEmpty(leagueForRates))
                {
                    foreach (var cur in new[] { "divine", "chaos" })
                    {
                        try
                        {
                            var res = Exchange(leagueForRates, cur, "exalted");
                            var ratios = res.Listings.Take(6).Select(l => l.Amount / l.GetAmount).OrderBy(x => x).ToList();
                            if (ratios.Count > 0) fresh[cur] = ratios[ratios.Count / 2];
                        }
                        catch (RateLimitedException) { break; } // no slot now: do not try the second one
                        catch (TradeException) { }
                    }
                }
            }
            finally
            {
                lock (ratesLock)
                {
                    foreach (var kv in fresh) exaltedRates[kv.Key] = kv.Value;
                    // success: next refresh in 30 min; failure: in 5 min
                    ratesTime = fresh.Count > 0 ? DateTime.UtcNow : DateTime.UtcNow.AddMinutes(-25);
                    ratesBusy = false;
                }
            }
            lock (ratesLock) return new Dictionary<string, double>(exaltedRates);
        }

        public string CurrentLeague;

        public static string Fmt(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 1e-9) return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
            if (Math.Abs(v) >= 10) return v.ToString("0.#", CultureInfo.InvariantCulture);
            if (Math.Abs(v) >= 0.1) return v.ToString("0.##", CultureInfo.InvariantCulture);
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
