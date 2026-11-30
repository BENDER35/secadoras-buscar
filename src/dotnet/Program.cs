using System.Text.Json;

namespace SecadorasBuscar;

internal static class Program
{
    private const string Version = "0.1.0";

    private static async Task<int> Main(string[] args)
    {
        var options = new RunOptions();
        string? dataDirArg = null;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("Falta valor para " + a);
            switch (a)
            {
                case "-h": case "--help": PrintHelp(); return 0;
                case "--version": Console.WriteLine("secadoras-buscar " + Version); return 0;
                case "-q": case "--query": options.Query = Next(); break;
                case "-c": case "--country": options.Country = Next(); break;
                case "--store": options.Stores.Add(Next()); break;
                case "--max-price": options.MaxPrice = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--currency": options.Currency = Next(); break;
                case "--timeout": options.Timeout = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--delay": options.Delay = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--user-agent": options.UserAgent = Next(); break;
                case "--no-robots": options.NoRobots = true; break;
                case "--demo": options.Demo = true; break;
                case "--dry-run": options.DryRun = true; break;
                case "--list-stores": options.ListStores = true; break;
                case "-v": case "--verbose": options.Verbose = true; break;
                case "--json": options.JsonOut = Next(); break;
                case "--csv": options.CsvOut = Next(); break;
                case "--config": options.ConfigPath = Next(); break;
                case "--data-dir": dataDirArg = Next(); options.DataDir = dataDirArg; break;
                default:
                    Console.Error.WriteLine("Opcion desconocida: " + a);
                    PrintHelp();
                    return 2;
            }
        }

        string dataDir = FindDataDir(dataDirArg);
        string configPath = options.ConfigPath ?? Path.Combine(dataDir, "stores.json");
        StoreConfigFile config;
        try
        {
            var json = await File.ReadAllTextAsync(configPath);
            config = JsonSerializer.Deserialize<StoreConfigFile>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? throw new JsonException("config vacia");
        }
        catch (Exception exc)
        {
            Console.Error.WriteLine($"Error al leer {configPath}: {exc.Message}");
            return 2;
        }

        if (options.ListStores)
        {
            Console.WriteLine("ID               PAIS  ACTIVO TIENDA                URL");
            foreach (var s in config.stores)
            {
                string term = config.defaults.queries_by_country.GetValueOrDefault(s.country, "secadora");
                Console.WriteLine($"{s.id,-16} {s.country,-5} {(s.enabled ? "si" : "no"),-6} {Trunc(s.name, 22),-22} {SearchEngine.BuildSearchUrl(s, term)}");
            }
            return 0;
        }

        if (options.DryRun && !options.Demo)
        {
            foreach (var s in SearchEngine.SelectStores(config, options))
            {
                string term = options.Query ?? config.defaults.queries_by_country.GetValueOrDefault(s.country, "secadora");
                Console.WriteLine($"{s.id,-16} {SearchEngine.BuildSearchUrl(s, term)}");
            }
            return 0;
        }

        SearchPayload payload;
        try
        {
            payload = options.Demo
                ? BuildDemo(config, options, dataDir)
                : await SearchEngine.SearchAsync(config, options);
        }
        catch (Exception exc)
        {
            Console.Error.WriteLine("Error durante la busqueda: " + exc.Message);
            return 3;
        }

        PrintTable(payload);
        WriteOutputs(payload, options.JsonOut, options.CsvOut);
        return 0;
    }

    private static string FindDataDir(string? explicitDir)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitDir)) candidates.Add(explicitDir);
        string? env = Environment.GetEnvironmentVariable("SECADORAS_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);
        string baseDir = AppContext.BaseDirectory;
        candidates.Add(Path.GetFullPath(Path.Combine(baseDir, "data")));
        candidates.Add(Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "data")));
        candidates.Add(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "data")));
        candidates.Add(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "data")));
        foreach (string c in candidates)
            if (File.Exists(Path.Combine(c, "stores.json"))) return c;
        return candidates[0];
    }

    private static SearchPayload BuildDemo(StoreConfigFile config, RunOptions options, string dataDir)
    {
        string path = Path.Combine(dataDir, "sample_results.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        bool auto = string.IsNullOrWhiteSpace(options.Query);
        string query = options.Query ?? root.GetProperty("query").GetString() ?? "secadora";
        var countries = SearchEngine.SplitList(options.Country);
        var currencies = SearchEngine.SplitList(options.Currency);
        var terms = SearchEngine.QueryTerms(query, auto);
        var products = new List<Product>();
        foreach (var item in root.GetProperty("results").EnumerateArray())
        {
            var p = new Product
            {
                store = Get(item, "store"), store_id = Get(item, "store_id"),
                country = Get(item, "country"), currency = Get(item, "currency"),
                title = Get(item, "title"),
                price = item.TryGetProperty("price", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetDouble() : null,
                url = Get(item, "url"), rating = Get(item, "rating"), status = Get(item, "status")
            };
            if (SearchEngine.Matches(p, terms, countries, currencies, options.MaxPrice)) products.Add(p);
        }
        var filtered = SearchEngine.Dedupe(products);
        return new SearchPayload
        {
            query = query,
            countries = countries.Count > 0 ? countries : new List<string> { "ES", "US", "UK" },
            generated_at = root.TryGetProperty("generated_at", out var g) ? g.GetString() ?? "" : "",
            mode = "demo",
            summary = new Dictionary<string, int> { ["results"] = filtered.Count, ["stores_consulted"] = 0, ["stores_ok"] = 0, ["stores_blocked"] = 0 },
            results = filtered,
            statuses = new List<StoreStatus>()
        };
    }

    private static string Get(JsonElement element, string name) =>
        element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static void PrintTable(SearchPayload payload)
    {
        if (payload.results.Count == 0)
        {
            Console.WriteLine("Sin resultados. Prueba --demo para ver el formato con datos de ejemplo.");
            return;
        }
        Console.WriteLine($"Query: {payload.query} | modo: {payload.mode} | resultados: {payload.results.Count}");
        var used = payload.results.Select(r => r.currency).Distinct().OrderBy(c => c).ToList();
        if (used.Count > 1)
            Console.WriteLine($"AVISO: hay varias divisas ({string.Join(',', used)}). Los precios NO estan convertidos; usa --currency para comparar.");
        Console.WriteLine(new string('-', 100));
        Console.WriteLine($"{"#",-3} {"TIENDA",-19} {"PAIS",-6} {"PRODUCTO",-52} {"PRECIO",12}  URL");
        int i = 1;
        foreach (var r in payload.results)
        {
            string price = r.price.HasValue
                ? $"{r.currency} {r.price.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}"
                : "n/d";
            Console.WriteLine($"{i++,-3} {Trunc(r.store_id, 19),-19} {Trunc(r.country, 6),-6} {Trunc(r.title, 52),-52} {price,12}  {Trunc(r.url, 70)}");
        }
        Console.WriteLine(new string('-', 100));
        if (payload.statuses.Count > 0)
        {
            Console.WriteLine("Estados de tiendas:");
            foreach (var s in payload.statuses)
                Console.WriteLine($"  {Trunc(s.store_id, 16),-16} {Trunc(s.status, 13),-13} {s.detail}");
        }
    }

    private static void WriteOutputs(SearchPayload payload, string? jsonPath, string? csvPath)
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        if (!string.IsNullOrWhiteSpace(jsonPath))
        {
            string full = Path.GetFullPath(jsonPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, JsonSerializer.Serialize(payload, options));
            Console.WriteLine("JSON guardado en " + full);
        }
        if (!string.IsNullOrWhiteSpace(csvPath))
        {
            string full = Path.GetFullPath(csvPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using var writer = new StreamWriter(full, false, System.Text.Encoding.UTF8);
            writer.WriteLine("store_id,store,country,currency,title,price,url,rating,status");
            foreach (var r in payload.results)
                writer.WriteLine(string.Join(',', new[] { r.store_id, r.store, r.country, r.currency, r.title,
                    r.price?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", r.url, r.rating, r.status }
                    .Select(Csv)));
            Console.WriteLine("CSV guardado en " + full);
        }
    }

    private static string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    private static string Trunc(string value, int max) => value.Length <= max ? value : value[..max];

    private static void PrintHelp()
    {
        Console.WriteLine(@"
Uso: secadoras-buscar [opciones]

Busca secadoras en tiendas, supermercados e hipermercados de ES, US y UK.
Respeta robots.txt, limita la frecuencia y NUNCA intenta saltar CAPTCHAs.

Opciones:
  -q, --query TEXTO      Termino (por defecto: secadora / electric dryer / tumble dryer)
  -c, --country LISTA    ES,US,UK (separados por comas)
      --store ID         ID de tienda (repetible; ver --list-stores)
      --max-price N      Precio maximo por divisa
      --currency LISTA   EUR,USD,GBP
      --timeout S        Timeout HTTP (por defecto 12)
      --delay S          Retardo minimo por host (por defecto 1.5)
      --user-agent UA    User-Agent propio
      --no-robots        No consultar robots.txt (no recomendado)
      --demo             Datos de ejemplo, sin red
      --dry-run          Mostrar URLs planeadas y salir
      --list-stores      Listar adaptadores
      --json RUTA        Guardar JSON
      --csv RUTA         Guardar CSV
      --config RUTA      stores.json alternativo
      --data-dir RUTA    Directorio con stores.json y sample_results.json
  -v, --verbose          Detalle por tienda en stderr
  -h, --help             Esta ayuda
      --version          Version

Ejemplo: secadoras-buscar --demo --country ES,UK --max-price 400 --json salida.json
");
    }
}
