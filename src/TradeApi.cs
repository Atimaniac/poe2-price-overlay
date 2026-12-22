using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace Poe2Overlay
{
    class TradeException : Exception
    {
        public TradeException(string msg) : base(msg) { }
    }

    /// <summary>The request was NOT sent: it would have gone over the trade rate limit.</summary>
    class RateLimitedException : TradeException
    {
        public readonly int Seconds;
        public RateLimitedException(int seconds)
            : base("Limit zapytań do trade – następne wyszukiwanie możliwe za " + seconds + " s.") { Seconds = seconds; }
    }

    /// <summary>
    /// Client-side rate limiter for one trade endpoint. Follows the X-Rate-Limit-* headers sent by
    /// pathofexile.com ("max:period:penalty" rules) and keeps a safety margin below them.
    /// Its state is saved to disk, so a restarted overlay (or the test program running at the same
    /// time) knows about requests made a moment ago and never fires "blind" requests.
    /// </summary>
    class Limiter
    {
        class Rule
        {
            public int Max, Period;
            public readonly List<DateTime> Stamps = new List<DateTime>();
            public int CountAt(DateTime now) { Stamps.RemoveAll(t => (now - t).TotalSeconds >= Period); return Stamps.Count; }
        }

        readonly object lk = new object();
        readonly string file;
        List<Rule> rules = new List<Rule>();
        DateTime blockedUntil = DateTime.MinValue;
        DateTime loadedStamp = DateTime.MinValue;

        public Limiter(string file, params int[] maxPeriodPairs)
        {
            this.file = file;
            for (int i = 0; i + 1 < maxPeriodPairs.Length; i += 2)
                rules.Add(new Rule { Max = maxPeriodPairs[i], Period = maxPeriodPairs[i + 1] });
            lock (lk) Load();
        }

        /// <summary>
        /// Safety margin: use at most ~80% of every server rule (5→4, 15→12, 30→24, 600→480).
        /// Leaves room for the trade site open in a browser and for clock differences.
        /// </summary>
        static int Eff(int max) { return Math.Max(1, max - Math.Max(1, max / 5)); }

        TimeSpan WaitNoLock(DateTime now)
        {
            var wait = blockedUntil - now;
            foreach (var r in rules)
            {
                int max = Eff(r.Max);
                if (r.CountAt(now) >= max)
                {
                    var sorted = r.Stamps.OrderBy(t => t).ToList();
                    var free = sorted[sorted.Count - max].AddSeconds(r.Period) - now;
                    if (free > wait) wait = free;
                }
            }
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        /// <summary>How long until a request may be sent (0 = now). Sends nothing.</summary>
        public TimeSpan TimeUntilFree()
        {
            lock (lk) { Load(); return WaitNoLock(DateTime.UtcNow); }
        }

        /// <summary>Waits (at most maxWaitSeconds) for a free slot and reserves it; otherwise throws without sending.</summary>
        public void WaitTurn(int maxWaitSeconds)
        {
            while (true)
            {
                TimeSpan wait;
                lock (lk)
                {
                    Load();
                    var now = DateTime.UtcNow;
                    wait = WaitNoLock(now);
                    if (wait <= TimeSpan.Zero)
                    {
                        foreach (var r in rules) r.Stamps.Add(now);
                        Save();
                        return;
                    }
                }
                if (wait.TotalSeconds > maxWaitSeconds) throw new RateLimitedException((int)Math.Ceiling(wait.TotalSeconds));
                Thread.Sleep(wait + TimeSpan.FromMilliseconds(100));
            }
        }

        public void Update(WebHeaderCollection h)
        {
            if (h == null) return;
            var ruleNames = h["X-Rate-Limit-Rules"];
            if (string.IsNullOrEmpty(ruleNames)) return;
            var now = DateTime.UtcNow;
            lock (lk)
            {
                var newRules = new List<Rule>();
                foreach (var name in ruleNames.Split(','))
                {
                    var n = name.Trim();
                    var limits = Triples(h["X-Rate-Limit-" + n]);
                    var state = Triples(h["X-Rate-Limit-" + n + "-State"]);
                    for (int i = 0; i < limits.Count; i++)
                    {
                        int max = limits[i][0], period = limits[i][1];
                        var rule = rules.FirstOrDefault(r => r.Period == period && !newRules.Contains(r)) ?? new Rule();
                        rule.Max = max;
                        rule.Period = period;
                        if (i < state.Count)
                        {
                            // state: hits:period:activePenaltySeconds
                            if (state[i][2] > 0) Block(now.AddSeconds(state[i][2]));
                            // The server also counts requests we did not make (trade site in a browser,
                            // another tool): add them to this rule so our count matches the server's.
                            for (int k = rule.CountAt(now); k < state[i][0]; k++) rule.Stamps.Add(now);
                        }
                        newRules.Add(rule);
                    }
                }
                if (newRules.Count > 0) rules = newRules;
                Save();
            }
        }

        public void BlockFor(int seconds) { lock (lk) { Block(DateTime.UtcNow.AddSeconds(seconds)); Save(); } }

        void Block(DateTime until) { if (until > blockedUntil) blockedUntil = until; }

        /// <summary>The most used rule, e.g. "12/30 na 5 min"; null when unknown.</summary>
        public string Status()
        {
            lock (lk)
            {
                Load();
                var now = DateTime.UtcNow;
                var blocked = blockedUntil - now;
                if (blocked.TotalSeconds > 1) return string.Format(CultureInfo.InvariantCulture, "blokada {0:0} s", blocked.TotalSeconds);
                var top = rules.OrderByDescending(r => (double)r.CountAt(now) / r.Max).FirstOrDefault();
                if (top == null) return null;
                var per = top.Period >= 3600 ? (top.Period / 3600) + " h" : top.Period >= 60 ? (top.Period / 60) + " min" : top.Period + " s";
                return top.CountAt(now) + "/" + top.Max + " na " + per;
            }
        }

        // ---- persistence (cache\ratelimit-<kind>.json) ---------------------------------------

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static long Ms(DateTime t) { return (long)(t - Epoch).TotalMilliseconds; }
        static DateTime FromMs(double ms) { return Epoch.AddMilliseconds(ms); }

        void Load()
        {
            if (file == null) return;
            try
            {
                if (!File.Exists(file)) return;
                var stamp = File.GetLastWriteTimeUtc(file);
                if (stamp <= loadedStamp) return;
                var o = J.Parse(ReadShared(file));
                var loaded = new List<Rule>();
                foreach (var r in J.Arr(J.Get(o, "rules")))
                {
                    var rule = new Rule { Max = (int)(J.Num(r, "max") ?? 0), Period = (int)(J.Num(r, "period") ?? 0) };
                    if (rule.Max <= 0 || rule.Period <= 0) continue;
                    foreach (var s in J.Arr(J.Get(r, "stamps")))
                        rule.Stamps.Add(FromMs(Convert.ToDouble(s, CultureInfo.InvariantCulture)));
                    loaded.Add(rule);
                }
                if (loaded.Count > 0) rules = loaded;
                var b = J.Num(o, "blockedUntil");
                if (b.HasValue) Block(FromMs(b.Value));
                loadedStamp = stamp;
            }
            catch { /* unreadable file: keep the state we have */ }
        }

        void Save()
        {
            if (file == null) return;
            string tmp = null;
            try
            {
                var now = DateTime.UtcNow;
                var d = new Dictionary<string, object>();
                d["blockedUntil"] = blockedUntil > now ? Ms(blockedUntil) : 0L;
                d["rules"] = rules.Select(r =>
                {
                    r.CountAt(now);
                    return (object)new Dictionary<string, object> { { "max", r.Max }, { "period", r.Period }, { "stamps", r.Stamps.Select(Ms).ToArray() } };
                }).ToArray();
                tmp = file + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                File.WriteAllText(tmp, J.Stringify(d), new UTF8Encoding(false));
                if (!File.Exists(file)) File.Move(tmp, file);
                else
                {
                    try { File.Replace(tmp, file, null); }
                    catch (IOException) { File.Copy(tmp, file, true); File.Delete(tmp); } // file systems without Replace
                    catch (PlatformNotSupportedException) { File.Copy(tmp, file, true); File.Delete(tmp); }
                }
                tmp = null;
                loadedStamp = File.GetLastWriteTimeUtc(file);
            }
            catch { /* another process is writing: next save wins */ }
            finally
            {
                if (tmp != null) try { File.Delete(tmp); } catch { }
            }
        }

        static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadToEnd();
        }

        static List<int[]> Triples(string header)
        {
            var res = new List<int[]>();
            if (string.IsNullOrEmpty(header)) return res;
            foreach (var part in header.Split(','))
            {
                var p = part.Split(':');
                if (p.Length < 3) continue;
                int a, b, c;
                if (int.TryParse(p[0], out a) && int.TryParse(p[1], out b) && int.TryParse(p[2], out c))
                    res.Add(new[] { a, b, c });
            }
            return res;
        }
    }

    /// <summary>The (undocumented) JSON endpoints used by pathofexile.com/trade2.</summary>
    class TradeApi
    {
        public const string Site = "https://www.pathofexile.com";
        readonly Config cfg;
        readonly Dictionary<string, Limiter> limiters = new Dictionary<string, Limiter>();

        /// <summary>
        /// Longest time a request may wait for the limiter before giving up (without sending).
        /// Short in the overlay (the window counts down instead of hanging), long in the test program.
        /// </summary>
        public int MaxWaitSeconds = 8;

        public TradeApi(Config cfg)
        {
            this.cfg = cfg;
            var dir = GameData.CacheDir;
            try { Directory.CreateDirectory(dir); } catch { dir = null; }
            Func<string, string> f = k => dir == null ? null : Path.Combine(dir, "ratelimit-" + k + ".json");
            // Server values (Dec 2026); replaced by the real headers after the first response.
            limiters["search"] = new Limiter(f("search"), 5, 10, 15, 60, 30, 300, 600, 21600);
            limiters["fetch"] = new Limiter(f("fetch"), 12, 4, 16, 12, 50, 300, 1000, 21600);
            limiters["exchange"] = new Limiter(f("exchange"), 5, 15, 10, 90, 30, 300);
            limiters["data"] = new Limiter(f("data"), 5, 10);
        }

        string UserAgent
        {
            get
            {
                var ua = "poe2-price-overlay/1.1";
                if (!string.IsNullOrWhiteSpace(cfg.Contact)) ua += " (contact: " + cfg.Contact.Trim() + ")";
                return ua;
            }
        }

        public static string Esc(string s) { return Uri.EscapeDataString(s); }

        public string LimitStatus(string kind)
        {
            Limiter l;
            return limiters.TryGetValue(kind, out l) ? l.Status() : null;
        }

        public TimeSpan TimeUntilFree(string kind)
        {
            Limiter l;
            return limiters.TryGetValue(kind, out l) ? l.TimeUntilFree() : TimeSpan.Zero;
        }

        public object Get(string kind, string path) { return ParseJson(Request(kind, "GET", Site + path, null)); }
        public object Post(string kind, string path, object body) { return ParseJson(Request(kind, "POST", Site + path, J.Stringify(body))); }

        static object ParseJson(string text)
        {
            try { return J.Parse(text); }
            catch { throw new TradeException("Trade zwrócił niepoprawną odpowiedź (może przerwa techniczna). Spróbuj za chwilę."); }
        }

        /// <summary>
        /// One request through the limiter. GET requests (fetch, data) are retried once after a network
        /// error or a 502/503/504; POST (search, exchange) is never repeated, so a failure costs only one slot.
        /// </summary>
        public string Request(string kind, string method, string url, string body)
        {
            int attempts = method == "GET" ? 2 : 1;
            for (int attempt = 1; ; attempt++)
            {
                try { return Send(kind, method, url, body); }
                catch (TransientException ex)
                {
                    if (attempt >= attempts) throw new TradeException(ex.Message);
                    Thread.Sleep(1500);
                }
            }
        }

        class TransientException : Exception { public TransientException(string m) : base(m) { } }

        string Send(string kind, string method, string url, string body)
        {
            var lim = limiters[kind];
            lim.WaitTurn(MaxWaitSeconds);
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.UserAgent = UserAgent;
            req.Accept = "application/json";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (!string.IsNullOrWhiteSpace(cfg.PoeSessId))
                req.Headers.Add("Cookie", "POESESSID=" + cfg.PoeSessId.Trim());
            try
            {
                if (body != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    lim.Update(resp.Headers);
                    return ReadBody(resp);
                }
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null)
                    throw new TransientException("Brak połączenia z pathofexile.com (" + ex.Status + "). Sprawdź internet i spróbuj ponownie.");
                using (resp)
                {
                    lim.Update(resp.Headers);
                    int code = (int)resp.StatusCode;
                    string text = "";
                    try { text = ReadBody(resp); } catch { }
                    string msg = null;
                    try { msg = J.Str(J.Parse(text), "error", "message"); } catch { }
                    switch (code)
                    {
                        case 429:
                            int sec;
                            if (!int.TryParse(resp.Headers["Retry-After"], out sec)) sec = 60;
                            lim.BlockFor(sec);
                            throw new RateLimitedException(sec);
                        case 400:
                            throw new TradeException("Trade odrzucił zapytanie: " + (msg ?? "niepoprawne filtry") + ". Odznacz ostatnio zmieniony filtr.");
                        case 401:
                        case 403:
                            throw new TradeException("Trade odmówił dostępu (" + code + "). Jeśli to się powtarza, wpisz POESESSID w config.json.");
                        case 404:
                            throw new TradeException("Trade nie zna tej ligi lub wyszukiwania – sprawdź ligę w menu ikony.");
                        case 502:
                        case 503:
                        case 504:
                            throw new TransientException("Serwer trade chwilowo nie odpowiada (" + code + "). Spróbuj za chwilę.");
                        default:
                            throw new TradeException("Trade API " + code + ": " + (msg ?? resp.StatusDescription));
                    }
                }
            }
            catch (IOException ex)
            {
                throw new TransientException("Połączenie przerwane: " + ex.Message);
            }
        }

        static string ReadBody(HttpWebResponse resp)
        {
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}
