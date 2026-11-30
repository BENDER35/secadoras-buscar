using System.Text.Json.Serialization;

namespace SecadorasBuscar;

// Las propiedades mantienen los nombres del JSON compartido con la version Python.

public sealed class Product
{
    public string store { get; set; } = "";
    public string store_id { get; set; } = "";
    public string country { get; set; } = "";
    public string currency { get; set; } = "";
    public string title { get; set; } = "";
    public double? price { get; set; }
    public string url { get; set; } = "";
    public string rating { get; set; } = "";
    public string image { get; set; } = "";
    public string status { get; set; } = "ok";
}

public sealed class StoreStatus
{
    public string store_id { get; set; } = "";
    public string store { get; set; } = "";
    public string country { get; set; } = "";
    public string status { get; set; } = "";
    public string detail { get; set; } = "";
    public string url { get; set; } = "";
    public int count { get; set; }
}

public sealed class SearchPayload
{
    public string query { get; set; } = "";
    public List<string> countries { get; set; } = new();
    public string generated_at { get; set; } = "";
    public string mode { get; set; } = "live";
    public Dictionary<string, int> summary { get; set; } = new();
    public List<Product> results { get; set; } = new();
    public List<StoreStatus> statuses { get; set; } = new();
}

public sealed class StoreConfig
{
    public string id { get; set; } = "";
    public string name { get; set; } = "";
    public string country { get; set; } = "";
    public string currency { get; set; } = "";
    public string price_locale { get; set; } = "es";
    public string url { get; set; } = "";
    public string search_url { get; set; } = "";
    public bool enabled { get; set; } = true;
    public bool requires_js { get; set; }
    public string notes { get; set; } = "";
    public int max_results_per_store { get; set; }
    public Dictionary<string, string> selectors { get; set; } = new();
}

public sealed class ConfigDefaults
{
    public string query { get; set; } = "secadora";
    public Dictionary<string, string> queries_by_country { get; set; } = new();
    public double timeout_seconds { get; set; } = 12;
    public double delay_seconds { get; set; } = 1.5;
    public bool respect_robots { get; set; } = true;
    public string user_agent { get; set; } = "SecadorasBuscar/0.1";
    public int max_results_per_store { get; set; } = 20;
    public int max_html_bytes { get; set; } = 3_000_000;
    public int max_nodes { get; set; } = 60_000;
    public Dictionary<string, string> selectors { get; set; } = new();
}

public sealed class StoreConfigFile
{
    public int version { get; set; } = 1;
    public ConfigDefaults defaults { get; set; } = new();
    public List<StoreConfig> stores { get; set; } = new();
}

// Opciones de linea de comandos compartidas por el motor.
public sealed class RunOptions
{
    public string? Query { get; set; }
    public string? Country { get; set; }
    public List<string> Stores { get; } = new();
    public double? MaxPrice { get; set; }
    public string? Currency { get; set; }
    public double? Timeout { get; set; }
    public double? Delay { get; set; }
    public string? UserAgent { get; set; }
    public bool NoRobots { get; set; }
    public bool Demo { get; set; }
    public bool DryRun { get; set; }
    public bool ListStores { get; set; }
    public bool Verbose { get; set; }
    public string? JsonOut { get; set; }
    public string? CsvOut { get; set; }
    public string? ConfigPath { get; set; }
    public string? DataDir { get; set; }
}
