using System.Text.RegularExpressions;

namespace SecadorasBuscar;

public static class PriceParser
{
    public static double? Parse(string? text, string locale)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string compact = SelectorEngine.CleanText(text).Replace("\u00a0", " ");
        var matches = System.Text.RegularExpressions.Regex.Matches(compact, @"\d[\d.,\s]*\d|\d");
        foreach (Match m in matches)
        {
            string token = System.Text.RegularExpressions.Regex.Replace(m.Value, @"\s+", "");
            var seps = token.Where(c => c is '.' or ',').ToList();
            if (seps.Count == 0)
            {
                if (double.TryParse(token, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double simple))
                    return simple;
                continue;
            }
            if (seps.Count > 1)
            {
                char last = seps[^1];
                token = token.Replace(last == '.' ? "," : ".", "").Replace(last.ToString(), ".");
            }
            else
            {
                char sep = seps[0];
                string tail = token[(token.LastIndexOf(sep) + 1)..];
                bool isDecimal = locale == "en" ? tail.Length == 2 : tail.Length is 1 or 2;
                token = isDecimal ? token.Replace(sep, '.') : token.Replace(sep.ToString(), "");
            }
            if (double.TryParse(token, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double value)
                && value >= 1 && value <= 20000)
                return Math.Round(value, 2);
        }
        return null;
    }
}

public static class SearchEngine
{
    private static readonly HashSet<string> Tracking = new(StringComparer.OrdinalIgnoreCase)
    { "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "gclid", "fbclid", "mc_cid", "mc_eid" };

    private static readonly string[] CaptchaMarkers =
    {
        "captcha", "are you a human", "verify you are human", "robot check",
        "access denied", "request blocked", "enable javascript",
        "activa javascript", "acceso denegado"
    };

    public static string BuildSearchUrl(StoreConfig store, string query)
    {
        string template = string.IsNullOrWhiteSpace(store.search_url) ? store.url : store.search_url;
        if (!template.Contains("{query}"))
            return template.TrimEnd('/') + "/" + Uri.EscapeDataString(query);
        int mark = template.IndexOf('?');
        string pathPart = mark >= 0 ? template[..mark] : template;
        string encoded = pathPart.Contains("{query}")
            ? Uri.EscapeDataString(query)
            : Uri.EscapeDataString(query).Replace("%20", "+");
        return template.Replace("{query}", encoded);
    }

    public static string CanonicalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return url;
        var pairs = new List<string>();
        foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string key = part.Split('=')[0];
            string decoded;
            try { decoded = Uri.UnescapeDataString(key); } catch { decoded = key; }
            if (!Tracking.Contains(decoded)) pairs.Add(part);
        }
        string query = pairs.Count == 0 ? "" : "?" + string.Join("&", pairs);
        string path = uri.AbsolutePath.TrimEnd('/');
        var builder = new UriBuilder(uri.Scheme, uri.Host, uri.Port, path) { Query = query, Fragment = "" };
        return builder.Uri.AbsoluteUri;
    }

    public static List<StoreConfig> SelectStores(StoreConfigFile config, RunOptions options)
    {
        var countries = SplitList(options.Country);
        var stores = config.stores.Where(s => s.enabled).ToList();
        if (options.Stores.Count > 0)
        {
            var wanted = new HashSet<string>(options.Stores, StringComparer.OrdinalIgnoreCase);
            stores = stores.Where(s => wanted.Contains(s.id)).ToList();
        }
        if (countries.Count > 0)
            stores = stores.Where(s => countries.Contains(s.country.ToUpperInvariant())).ToList();
        return stores;
    }

    public static List<string> SplitList(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(v => v.ToUpperInvariant()).ToList();

    public static List<string> QueryTerms(string query, bool auto) =>
        auto ? new List<string> { "secadora", "secador", "dryer", "tumble" }
             : new List<string> { query.ToLowerInvariant() };

    public static bool Matches(Product p, List<string> terms, List<string> countries,
        List<string> currencies, double? maxPrice)
    {
        if (countries.Count > 0 && !countries.Contains(p.country.ToUpperInvariant())) return false;
        if (currencies.Count > 0 && !currencies.Contains(p.currency.ToUpperInvariant())) return false;
        if (maxPrice.HasValue && (!p.price.HasValue || p.price.Value > maxPrice.Value)) return false;
        if (terms.Count > 0 && !terms.Any(t => p.title.ToLowerInvariant().Contains(t))) return false;
        return true;
    }

    public static List<Product> Dedupe(IEnumerable<Product> products)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Product>();
        foreach (var p in products)
        {
            string key = string.IsNullOrWhiteSpace(p.url) ? p.title.ToLowerInvariant() : p.url.ToLowerInvariant();
            if (!seen.Add(key)) continue;
            result.Add(p);
        }
        result.Sort((a, b) =>
        {
            int c = (a.price ?? double.MaxValue).CompareTo(b.price ?? double.MaxValue);
            return c != 0 ? c : string.CompareOrdinal(a.title, b.title);
        });
        return result;
    }

    public static (List<Product>, string, string) ParseStore(StoreConfig store, string html, ConfigDefaults defaults)
    {
        var selectors = new Dictionary<string, string>(defaults.selectors, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in store.selectors) selectors[kv.Key] = kv.Value;
        try
        {
            var root = HtmlParserLite.Parse(html, defaults.max_nodes);
            var cards = SelectorEngine.Select(root, selectors.GetValueOrDefault("product", "article"));
            var results = new List<Product>();
            int limit = store.max_results_per_store > 0 ? store.max_results_per_store : defaults.max_results_per_store;
            foreach (var card in cards)
            {
                var titleNode = SelectorEngine.First(card, selectors["title"]);
                var priceNode = SelectorEngine.First(card, selectors["price"]);
                if (titleNode == null || priceNode == null) continue;
                double? price = PriceParser.Parse(priceNode.Text(), store.price_locale);
                string title = SelectorEngine.CleanText(titleNode.Text());
                if (!price.HasValue || title.Length == 0) continue;

                var linkNode = SelectorEngine.First(card, selectors["link"]);
                string href = linkNode?.Attributes.GetValueOrDefault("href", "") ?? "";
                string rawUrl = BuildSearchUrl(store, "secadora");
                if (!string.IsNullOrWhiteSpace(href))
                {
                    try { rawUrl = new Uri(new Uri(store.url), href).AbsoluteUri; } catch { /* se mantiene la URL de busqueda */ }
                }
                var imageNode = SelectorEngine.First(card, selectors["image"]);
                string image = imageNode?.Attributes.GetValueOrDefault("data-src", "") ?? imageNode?.Attributes.GetValueOrDefault("src", "") ?? "";
                if (!string.IsNullOrWhiteSpace(image))
                {
                    try { image = new Uri(new Uri(store.url), image).AbsoluteUri; } catch { /* se deja tal cual */ }
                }
                var ratingNode = SelectorEngine.First(card, selectors["rating"]);
                results.Add(new Product
                {
                    store = store.name, store_id = store.id, country = store.country,
                    currency = store.currency, title = title.Length > 180 ? title[..180] : title,
                    price = price, url = CanonicalUrl(rawUrl),
                    rating = ratingNode == null ? "" : SelectorEngine.CleanText(ratingNode.Text())[..Math.Min(40, SelectorEngine.CleanText(ratingNode.Text()).Length)],
                    image = image
                });
                if (results.Count >= limit) break;
            }
            return results.Count > 0
                ? (results, "ok", "")
                : (results, "no_results", "sin tarjetas con precio reconocible (revisa los selectores)");
        }
        catch (Exception exc)
        {
            return (new List<Product>(), "parse_error", exc.GetType().Name + ": " + exc.Message);
        }
    }

    public static async Task<SearchPayload> SearchAsync(StoreConfigFile config, RunOptions options,
        CancellationToken ct = default)
    {
        var defs = config.defaults;
        bool auto = string.IsNullOrWhiteSpace(options.Query);
        string query = options.Query ?? defs.query;
        string ua = options.UserAgent ?? defs.user_agent;
        double timeout = options.Timeout ?? defs.timeout_seconds;
        double delay = options.Delay ?? defs.delay_seconds;
        var countries = SplitList(options.Country);
        var currencies = SplitList(options.Currency);
        var terms = QueryTerms(query, auto);

        var products = new List<Product>();
        var statuses = new List<StoreStatus>();
        var robots = new RobotsCache();
        var lastRequest = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        string language = "";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(2, timeout)) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ua);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8");

        foreach (var store in SelectStores(config, options))
        {
            string storeQuery = auto
                ? defs.queries_by_country.GetValueOrDefault(store.country, query)
                : query;
            string url = BuildSearchUrl(store, storeQuery);
            language = store.country switch
            {
                "ES" => "es-ES,es;q=0.9",
                "US" => "en-US,en;q=0.9",
                "UK" => "en-GB,en;q=0.9",
                _ => "en;q=0.9"
            };
            if (options.Verbose && storeQuery != query)
                Console.Error.WriteLine($"[{store.id}] buscando '{storeQuery}'");

            var (allowed, robotDelay) = await robots.CheckAsync(http, url, ua, options.NoRobots, ct);
            if (!allowed)
            {
                statuses.Add(new StoreStatus { store_id = store.id, store = store.name, country = store.country,
                    status = "robots_denied", detail = "robots.txt no permite esta URL", url = url });
                continue;
            }
            double required = Math.Max(delay, robotDelay ?? 0);
            var host = new Uri(url).Host;
            double elapsed = lastRequest.TryGetValue(host, out DateTime last)
                ? (DateTime.UtcNow - last).TotalSeconds : 999;
            if (required > elapsed) await Task.Delay(TimeSpan.FromSeconds(required - elapsed), ct);
            lastRequest[host] = DateTime.UtcNow;

            var (html, status, detail) = await FetchAsync(http, url, ua, language, defs.max_html_bytes, ct);
            lastRequest[host] = DateTime.UtcNow;
            if (status != "ok")
            {
                statuses.Add(new StoreStatus { store_id = store.id, store = store.name, country = store.country,
                    status = status, detail = detail, url = url });
                if (options.Verbose) Console.Error.WriteLine($"[{store.id}] {status}: {detail}");
                continue;
            }

            var (found, parseStatus, parseDetail) = ParseStore(store, html, defs);
            statuses.Add(new StoreStatus { store_id = store.id, store = store.name, country = store.country,
                status = parseStatus, detail = parseDetail, url = url, count = found.Count });
            products.AddRange(found);
            if (options.Verbose) Console.Error.WriteLine($"[{store.id}] {parseStatus}: {found.Count} resultados");
        }

        var filtered = Dedupe(products.Where(p => Matches(p, terms, countries, currencies, options.MaxPrice)));
        return new SearchPayload
        {
            query = query,
            countries = countries.Count > 0 ? countries : new List<string> { "ES", "US", "UK" },
            generated_at = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            mode = "live",
            summary = new Dictionary<string, int>
            {
                ["results"] = filtered.Count,
                ["stores_consulted"] = statuses.Count,
                ["stores_ok"] = statuses.Count(s => s.status == "ok"),
                ["stores_blocked"] = statuses.Count(s => s.status is "blocked" or "robots_denied")
            },
            results = filtered,
            statuses = statuses
        };
    }

    private static async Task<(string Html, string Status, string Detail)> FetchAsync(
        HttpClient http, string url, string ua, string language, int maxBytes, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", ua);
        request.Headers.TryAddWithoutValidation("Accept-Language", language);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden
                || response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                || (int)response.StatusCode == 429)
                return ("", "blocked", "HTTP " + (int)response.StatusCode);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return ("", "not_found", "HTTP 404");
            if (!response.IsSuccessStatusCode)
                return ("", "error", "HTTP " + (int)response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    buffer.Write(chunk, 0, Math.Max(0, maxBytes - (int)buffer.Length));
                    break;
                }
                buffer.Write(chunk, 0, read);
            }
            string html = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            string head = html.Length > 400000 ? html[..400000] : html;
            foreach (string marker in CaptchaMarkers)
            {
                if (head.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    return ("", "blocked", "posible CAPTCHA/bloqueo: " + marker);
            }
            return (html, "ok", "");
        }
        catch (TaskCanceledException) { return ("", "error", "timeout o cancelacion"); }
        catch (HttpRequestException exc) { return ("", "error", exc.GetType().Name); }
    }

    // robots.txt: User-agent / Disallow / Allow / Crawl-delay (subconjunto estandar).
    private sealed class RobotsCache
    {
        private readonly Dictionary<string, (bool Allowed, double? Delay)> _cache = new(StringComparer.OrdinalIgnoreCase);

        public async Task<(bool, double?)> CheckAsync(HttpClient http, string url, string ua, bool noRobots, CancellationToken ct)
        {
            if (noRobots) return (true, null);
            var uri = new Uri(url);
            string origin = uri.GetLeftPart(UriPartial.Authority);
            if (_cache.TryGetValue(origin, out var cached)) return cached;
            (bool, double?) result;
            try
            {
                string text = await http.GetStringAsync(origin + "/robots.txt", ct);
                var doc = ParseRobots(text);
                result = IsAllowed(doc, ua, uri.AbsolutePath);
            }
            catch (HttpRequestException exc)
            {
                bool forbidden = exc.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized;
                result = (forbidden ? false : true, null);
            }
            catch { result = (true, null); }
            _cache[origin] = result;
            return result;
        }

        private sealed class Group
        {
            public List<string> Agents { get; } = new();
            public List<(bool Allow, string Path)> Rules { get; } = new();
            public double? Delay { get; set; }
        }

        private static List<Group> ParseRobots(string text)
        {
            var groups = new List<Group>();
            Group? current = null;
            bool inAgents = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Split('#')[0].Trim();
                if (line.Length == 0) continue;
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line[..colon].Trim().ToLowerInvariant();
                string value = line[(colon + 1)..].Trim();
                if (key == "user-agent")
                {
                    if (!inAgents || current == null)
                    {
                        current = new Group();
                        groups.Add(current);
                    }
                    inAgents = true;
                    current.Agents.Add(value.ToLowerInvariant());
                    continue;
                }
                inAgents = false;
                current ??= new Group();
                groups.AddIfMissing(current);
                if (key == "disallow") current.Rules.Add((false, value));
                else if (key == "allow") current.Rules.Add((true, value));
                else if (key == "crawl-delay" && double.TryParse(value,
                    System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double d))
                    current.Delay = d;
            }
            return groups;
        }

        private static (bool, double?) IsAllowed(List<Group> groups, string ua, string path)
        {
            string agent = ua.Split('/')[0].ToLowerInvariant();
            var exact = groups.Where(g => g.Agents.Any(a => a != "*" && agent.Contains(a))).ToList();
            var relevant = exact.Count > 0 ? exact : groups.Where(g => g.Agents.Contains("*")).ToList();
            bool allowed = true;
            int best = -1;
            double? delay = null;
            foreach (var g in relevant)
            {
                foreach (var (ruleAllowed, rulePath) in g.Rules)
                {
                    if (rulePath.Length == 0) continue;
                    if (path.StartsWith(rulePath, StringComparison.OrdinalIgnoreCase) && rulePath.Length >= best)
                    {
                        best = rulePath.Length;
                        allowed = ruleAllowed;
                        delay = g.Delay;
                    }
                }
                if (best < 0 && g.Delay.HasValue) delay = g.Delay;
            }
            return (allowed, delay);
        }
    }
}

internal static class ListExtensions
{
    public static void AddIfMissing<T>(this List<T> list, T item)
    {
        if (!list.Contains(item)) list.Add(item);
    }
}
