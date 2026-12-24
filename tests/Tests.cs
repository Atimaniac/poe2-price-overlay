using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Poe2Overlay
{
    /// <summary>Console test: parses sample items (and optionally runs live searches with --live).</summary>
    static class Tests
    {
        static readonly string[] Samples =
        {
@"Item Class: Rings
Rarity: Rare
Doom Spiral
Ruby Ring
--------
Requires: Level 44
--------
Item Level: 79
--------
+29% to Fire Resistance (implicit)
--------
+70 to maximum Life
+35% to Cold Resistance
+31% to Lightning Resistance
+15 to Strength
12% increased Rarity of Items found",

@"Item Class: Rings
Rarity: Unique
Andvarius
Gold Ring
--------
Requires: Level 40
--------
Item Level: 80
--------
10% increased Rarity of Items found (implicit)
--------
58% increased Rarity of Items found
+10 to Dexterity
-20% to all Elemental Resistances
--------
Danger is the price of wealth.",

@"Item Class: Stackable Currency
Rarity: Currency
Divine Orb
--------
Stack Size: 3/20
--------
Randomises the numeric values of the random modifiers on an item
--------
Right click this item then left click on an item to apply it.",

@"Item Class: Body Armours
Rarity: Rare
Grim Shell
Expert Hexer's Robe
--------
Energy Shield: 412 (augmented)
--------
Requires: Level 80, 121 Int
--------
Sockets: S S
--------
Item Level: 82
--------
+20 to Spirit (rune)
--------
+68 to maximum Energy Shield
89% increased Energy Shield
+80 to maximum Life
+30% to Chaos Resistance
10% reduced Attribute Requirements",

@"Item Class: Gloves
Rarity: Magic
Hale Vaal Gloves of the Lynx
--------
Armour: 120
--------
Item Level: 70
--------
+45 to maximum Life
+20 to Dexterity",

@"Item Class: Bows
Rarity: Rare
Storm Thirst
Expert Dualstring Bow
--------
Bow
Physical Damage: 120-210 (augmented)
Critical Hit Chance: 5.00%
Attacks per Second: 1.10
--------
Item Level: 81
--------
Bow Attacks fire an additional Arrow (implicit)
--------
{ Prefix Modifier ""Tempered"" (Tier: 2) — Damage, Physical, Attack }
120(110-134)% increased Physical Damage
{ Prefix Modifier ""Cruel"" (Tier: 3) }
Adds 20(18-24) to 35(30-40) Physical Damage
{ Suffix Modifier ""of Infamy"" (Tier: 1) }
+3 to Level of all Projectile Skills
--------
Corrupted",

@"Item Class: Waystones
Rarity: Normal
Waystone (Tier 15)
--------
Waystone Tier: 15
--------
Item Level: 79",

@"Item Class: Boots
Rarity: Rare
Havoc Stride
Expert Shrouded Boots
--------
Evasion Rating: 210 (augmented)
Energy Shield: 70 (augmented)
--------
Item Level: 80
--------
+12% to all Elemental Resistances (rune)
--------
30% increased Movement Speed
+22% to Fire and Cold Resistances
+18% to Lightning Resistance
+25% to Chaos Resistance
+60 to maximum Life",

@"Item Class: Quarterstaves
Rarity: Rare
Gale Song
Striking Quarterstaff
--------
Quarterstaff
Physical Damage: 40-80
Fire Damage: 30-60 (augmented)
Lightning Damage: 5-120 (augmented)
Critical Hit Chance: 10.00%
Attacks per Second: 1.40 (augmented)
--------
Item Level: 78
--------
Adds 30 to 60 Fire Damage
Adds 5 to 120 Lightning Damage
12% increased Attack Speed
+120 to Accuracy Rating",

@"Item Class: Rings
Rarity: Rare
Kraken Coil
Sapphire Ring
--------
Requires: Level 52
--------
Item Level: 81
--------
{ Implicit Modifier — Elemental, Cold, Resistance }
+25(20-30)% to Cold Resistance (implicit)
--------
{ Prefix Modifier ""Virile"" (Tier: 3) — Life }
+62(55-69) to maximum Life
{ Prefix Modifier ""Glinting"" (Tier: 5) — Damage, Physical, Attack }
Adds 3(2-4) to 7(6-8) Physical Damage to Attacks
{ Suffix Modifier ""of the Lynx"" (Tier: 2) — Attribute }
+24(21-24) to Dexterity
{ Suffix Modifier ""of the Penguin"" (Tier: 4) — Elemental, Cold, Resistance }
+28(26-30)% to Cold Resistance
{ Suffix Modifier ""of Excitement"" (Tier: 6) — Mana }
24(20-29)% increased Mana Regeneration Rate",

@"Item Class: Skill Gems
Rarity: Gem
Lightning Arrow
--------
Bow, Projectile, Lightning
Level: 20 (Max)
Quality: +20% (augmented)
--------
Requires: Level 90",
        };

        static int Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  ok   " : "  BŁĄD ") + what);
            return ok ? 0 : 1;
        }

        /// <summary>Offline tests of the rate limiter (no network).</summary>
        static int LimiterTests()
        {
            Console.WriteLine("Limiter:");
            int f = 0;
            var dir = Path.Combine(Path.GetTempPath(), "poe2ov-limiter-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "ratelimit-search.json");

                // 1) margin: rule 5 per 10 s -> at most 4 requests, the 5th is refused without waiting
                var a = new Limiter(file, 5, 10);
                int sent = 0;
                try { for (int i = 0; i < 10; i++) { a.WaitTurn(0); sent++; } } catch (RateLimitedException) { }
                f += Check(sent == 4, "zapas: 5/10 s pozwala na 4 zapytania (wysłano " + sent + ")");

                // 2) state survives a restart / is shared with another process
                var b = new Limiter(file, 5, 10);
                f += Check(b.TimeUntilFree().TotalSeconds > 5, "nowy proces widzi zapytania poprzedniego (czeka " + b.TimeUntilFree().TotalSeconds.ToString("0") + " s)");

                // 3) server headers: requests made elsewhere count only for their own rule
                var file2 = Path.Combine(dir, "ratelimit-other.json");
                var c = new Limiter(file2, 5, 10);
                var h = new System.Net.WebHeaderCollection();
                h["X-Rate-Limit-Rules"] = "Ip";
                h["X-Rate-Limit-Ip"] = "5:10:60,15:60:300,30:300:1800,600:21600:3600";
                h["X-Rate-Limit-Ip-State"] = "1:10:0,2:60:0,2:300:0,33:21600:0";
                c.Update(h);
                f += Check(c.TimeUntilFree() == TimeSpan.Zero, "33/600 na 6 h nie blokuje limitu 30 na 5 min");
                h["X-Rate-Limit-Ip-State"] = "1:10:0,2:60:0,24:300:0,33:21600:0";
                c.Update(h);
                f += Check(c.TimeUntilFree().TotalSeconds > 60, "24/30 na 5 min (zapas 80%) wstrzymuje wyszukiwanie");

                // 4) a penalty reported by the server blocks everything
                var d = new Limiter(Path.Combine(dir, "ratelimit-pen.json"), 5, 10);
                h["X-Rate-Limit-Ip-State"] = "0:10:0,0:60:0,0:300:120,0:21600:0";
                d.Update(h);
                bool refused = false;
                try { d.WaitTurn(5); } catch (RateLimitedException ex) { refused = ex.Seconds >= 100; }
                f += Check(refused, "kara serwera (120 s) blokuje wysyłanie bez czekania w nieskończoność");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
            return f;
        }

        static object StatFilter(Dictionary<string, object> q, string id)
        {
            return J.Arr(J.Get(J.Arr(J.Get(J.Parse(J.Stringify(q)), "query", "stats"))[0], "filters")).FirstOrDefault(f => J.Str(f, "id") == id);
        }

        /// <summary>Quality 20%, free affixes, sums and the user's marks (no network).</summary>
        static int FeatureTests(GameData data)
        {
            Console.WriteLine("Jakość, wolne miejsca, sumy, oznaczenia:");
            int f = 0;
            Func<string, ParsedItem> parse = s => ItemParser.Parse(s, data, 10);

            // quality is its own multiplier: 412 at 0% is 494.4 at 20%, at 10% it is 449.5
            const string robe = "Item Class: Body Armours\nRarity: Rare\nGrim Shell\nExpert Hexer's Robe\n--------\n{0}Energy Shield: 412 (augmented)\n--------\nItem Level: 82\n--------\n+80 to maximum Life{1}";
            var a = parse(string.Format(robe, "", ""));
            f += Check(SearchOptions.ForItem(a, 10).Prop("es").Min == 444, "ES 412 bez jakości: filtr od 444 (494 przy Q20, −10%)");
            a = parse(string.Format(robe, "Quality: +10% (augmented)\n", ""));
            f += Check(SearchOptions.ForItem(a, 0).Prop("es").Min == 449, "ES 412 przy jakości 10%: 449 przy Q20");
            a = parse(string.Format(robe, "Quality: +20% (augmented)\n", ""));
            f += Check(SearchOptions.ForItem(a, 0).Prop("es").Min == 412, "jakość 20%: bez zmian");
            a = parse(string.Format(robe, "", "\n--------\nCorrupted"));
            f += Check(SearchOptions.ForItem(a, 0).Prop("es").Min == 412, "skażony: bez przeliczania, bo jakości nie da się podnieść");
            a = parse("Item Class: Quarterstaves\nRarity: Rare\nGale Song\nStriking Quarterstaff\n--------\nPhysical Damage: 40-80\nFire Damage: 30-60\nAttacks per Second: 1.50\n--------\nItem Level: 78\n--------\n+120 to Accuracy Rating");
            f += Check(Math.Abs(a.PdpsQ20 - 108) < 0.01 && Math.Abs(a.DpsQ20 - 175.5) < 0.01, "broń: jakość podnosi tylko obrażenia fizyczne (90 → 108, razem 157.5 → 175.5)");

            // free affixes, only from the advanced copy
            const string ring = "Item Class: Rings\nRarity: Rare\nKraken Coil\nSapphire Ring\n--------\nItem Level: 81\n--------\n{ Implicit Modifier — Life }\n+25(20-30) to maximum Life (implicit)\n--------\n{ Prefix Modifier \"Virile\" (Tier: 3) — Life }\n+62(55-69) to maximum Life\n{ Suffix Modifier \"of the Lynx\" (Tier: 2) — Attribute }\n+24(21-24) to Dexterity\n{ Suffix Modifier \"of the Penguin\" (Tier: 4) }\n+28(26-30)% to Cold Resistance";
            a = parse(ring);
            f += Check(a.OpenPrefixes == 2 && a.OpenSuffixes == 1, "wolne: 2 prefiksy i 1 sufiks");
            var o = SearchOptions.ForItem(a, 10);
            Profiles.Apply(a, o, Profiles.Broad, 10);
            const string openId = "pseudo.pseudo_number_of_empty_prefix_mods";
            f += Check(StatFilter(PriceService.BuildQuery(a, o), openId) == null, "wolne miejsca domyślnie nie filtrują");
            o.Prop("openp").Enabled = true;
            f += Check(J.Num(StatFilter(PriceService.BuildQuery(a, o), openId), "value", "min") == 2, "po włączeniu: filtr trade na 2 wolne prefiksy");
            f += Check(SearchOptions.ForItem(parse(ring + "\n--------\nCorrupted"), 10).Prop("openp") == null, "skażony: bez wolnych miejsc");
            f += Check(SearchOptions.ForItem(parse(string.Format(robe, "", "")), 10).Prop("openp") == null, "zwykłe Ctrl+C: nie zgaduje wolnych miejsc");

            // life sum
            var life = a.Mods.FirstOrDefault(m => m.Type == "pseudo" && m.SumOf == "life");
            f += Check(life != null && life.Value == 87 && life.Enabled, "suma życia 25 + 62 = 87, włączona");
            f += Check(a.Mods.Count(m => m.Enabled && m.SumOf == "life") == 1, "suma zastępuje pojedyncze mody życia");
            f += Check(!parse(string.Format(robe, "", "")).Mods.Any(m => m.SumOf == "life"), "jeden mod życia: bez sumy");

            // marks
            ModMarks.Reload();
            var backup = File.Exists(ModMarks.FilePath) ? File.ReadAllText(ModMarks.FilePath) : null;
            try
            {
                var map = parse("Item Class: Waystones\nRarity: Rare\nDire Route\nWaystone (Tier 15)\n--------\nWaystone Tier: 15\n--------\nItem Level: 79\n--------\nMonsters deal 35% of Damage as Extra Cold\nPlayers are periodically Cursed with Enfeeble");
                Mark worst;
                f += Check(ModMarks.Summary(map, out worst) == null, "mapa bez oznaczeń: bez paska");
                ModMarks.Set(ModMarks.Key(map, "Monsters deal 20% of Damage as Extra Cold"), Mark.Brick);
                ModMarks.Reload();
                var text = ModMarks.Summary(map, out worst);
                f += Check(worst == Mark.Brick && text != null, "oznaczenie działa dla innej wartości i po ponownym starcie: " + text);
                f += Check(ModMarks.Get(ModMarks.Key(a, "Monsters deal 35% of Damage as Extra Cold")) == Mark.None, "oznaczenia map nie dotyczą ekwipunku");
            }
            finally
            {
                try { if (backup != null) File.WriteAllText(ModMarks.FilePath, backup); else File.Delete(ModMarks.FilePath); } catch { }
                ModMarks.Reload();
            }
            return f;
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            bool live = args.Contains("--live");
            var files = args.Where(a => !a.StartsWith("--")).ToList();
            var cfg = Config.Load();
            int limiterFails = LimiterTests();
            var api = new TradeApi(cfg);
            api.MaxWaitSeconds = 900; // tests wait for a free slot instead of failing (never exceed the limit)
            var data = GameData.Load(api, false);
            Console.WriteLine("Ligi: " + string.Join(", ", data.Leagues) + "  | wybrana: " + cfg.League);
            Console.WriteLine("Staty: " + data.StatIndex.Count + "  bazy: " + data.BaseTypes.Count + "  unikaty: " + data.UniqueNames.Count + "  giełda: " + data.ExchangeIdByName.Count);
            var league = string.IsNullOrEmpty(cfg.League) ? data.Leagues.First() : cfg.League;
            var svc = new PriceService(api) { CurrentLeague = league };

            var samples = files.Count > 0 ? files.Select(f => File.ReadAllText(f)).ToArray() : Samples;
            int fails = limiterFails + FeatureTests(data);
            foreach (var s in samples)
            {
                var it = ItemParser.Parse(s, data, cfg.ModTolerancePercent);
                Console.WriteLine();
                Console.WriteLine(new string('=', 70));
                if (it == null) { Console.WriteLine("NIE ROZPOZNANO"); fails++; continue; }
                Console.WriteLine(it.Rarity + " | " + it.DisplayName + " | base=" + it.BaseType + " | class=" + it.ItemClass + " | cat=" + it.Category
                    + " | ilvl=" + it.ItemLevel + " gem=" + it.GemLevel + " tier=" + it.WaystoneTier + " stack=" + it.StackSize
                    + (it.Corrupted ? " CORRUPTED" : "") + (it.ExchangeId != null ? " | exchange=" + it.ExchangeId : ""));
                foreach (var m in it.Mods)
                    Console.WriteLine(string.Format("  [{0}] {7,-3} {1,-10} {2,-45} -> {3} ({4}) val={5} min={6} max={8}{9}",
                        m.Enabled ? "x" : " ", m.Type, m.Line, m.Stat.Id, m.Stat.Text.Replace("\n", " "), m.Value, m.Min,
                        (m.Affix ?? "") + (m.Tier > 0 ? m.Tier.ToString() : ""), m.Max,
                        m.RangeMin.HasValue ? " zakres=" + m.RangeMin + ".." + m.RangeMax : ""));
                foreach (var u in it.Unmatched) { Console.WriteLine("  NIEDOPASOWANY: " + u); fails++; }
                if (it.IsWeapon)
                    Console.WriteLine(string.Format("  DPS={0:0.#} pDPS={1:0.#} eDPS={2:0.#} APS={3} crit={4}", it.Dps, it.Pdps, it.Edps, it.Aps, it.Crit));
                if (it.ResTotal != 0)
                    Console.WriteLine(string.Format("  odporności: ogień={0} zimno={1} błysk.={2} chaos={3} | żywioły={4} razem={5}", it.FireRes, it.ColdRes, it.LightningRes, it.ChaosRes, it.EleResTotal, it.ResTotal));

                Console.WriteLine(string.Format("  wł.: req={0} gniazda={1} ar={2} ev={3} es={4} spirit={5} q={6} wzmocnione=[{7}]",
                    it.ReqLevel, it.Sockets, it.Armour, it.Evasion, it.EnergyShield, it.Spirit, it.Quality, string.Join(",", it.Augmented)));
                var opts = SearchOptions.ForItem(it, cfg.ModTolerancePercent);
                opts.League = league; opts.Status = cfg.Status;
                if (it.ExchangeId == null)
                {
                    var prof = Profiles.Default(it);
                    Profiles.Apply(it, opts, prof, cfg.ModTolerancePercent);
                    Console.WriteLine("  profile: " + string.Join(", ", Profiles.For(it).Select(p => p == prof ? "[" + p + "]" : p))
                        + " | filtry: " + string.Join(", ", opts.Props.Where(p => p.Enabled).Select(p => p.Key + (p.Option != null ? "=" + p.Option : "") + (p.Min.HasValue ? " ≥" + p.Min : "") + (p.Max.HasValue ? " ≤" + p.Max : "")))
                        + " | mody: " + it.Mods.Count(m => m.Enabled) + "/" + it.Mods.Count);
                    Console.WriteLine("  query: " + J.Stringify(PriceService.BuildQuery(it, opts)));
                    foreach (var p in Profiles.For(it)) Profiles.Apply(it, opts, p, cfg.ModTolerancePercent); // every profile must work
                    Profiles.Apply(it, opts, prof, cfg.ModTolerancePercent);
                }

                if (!live) continue;
                try
                {
                    var res = it.ExchangeId != null ? svc.Exchange(league, it.ExchangeId, it.ExchangeId == "exalted" ? "divine" : "exalted") : svc.Search(it, opts, 10);
                    Console.WriteLine("  LIVE: total=" + res.Total + " url=" + res.Url);
                    foreach (var l in res.Listings.Take(5))
                        Console.WriteLine("    " + (res.IsExchange
                            ? PriceService.Fmt(l.Amount / l.GetAmount) + " " + l.Currency + "/szt. stock=" + l.Stock
                            : PriceService.Fmt(l.Amount) + " " + l.Currency + (l.InExalted.HasValue ? " (≈" + PriceService.Fmt(l.InExalted.Value) + " ex)" : "") + " ilvl=" + l.Ilvl));
                }
                catch (Exception ex) { Console.WriteLine("  LIVE BŁĄD: " + ex.Message); fails++; }
            }
            if (live)
            {
                var rates = svc.GetRates();
                Console.WriteLine();
                Console.WriteLine("Kursy (ex za 1): " + string.Join(", ", rates.Select(kv => kv.Key + "=" + PriceService.Fmt(kv.Value))));
            }
            Console.WriteLine();
            Console.WriteLine(fails == 0 ? "OK" : ("PROBLEMY: " + fails));
            return fails == 0 ? 0 : 1;
        }
    }
}
