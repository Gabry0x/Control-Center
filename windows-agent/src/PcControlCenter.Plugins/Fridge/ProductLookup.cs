using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcControlCenter.Plugins.Fridge;

/// <summary>A product found by its barcode: "Latte intero" by "Granarolo", "1 l".</summary>
public sealed record ProductInfo(string Barcode, string? Name, string? Brand, string? Quantity)
{
    /// <summary>The name to show and to say: "Latte intero Granarolo" (brand only when not already in the name).</summary>
    public string? Display => Name is null ? null
        : Brand is { Length: > 0 } b && !Name.Contains(b, StringComparison.OrdinalIgnoreCase) ? $"{Name} {b}" : Name;
}

public interface IProductLookup
{
    /// <summary>The product with this EAN/UPC, or null when unknown or offline.</summary>
    Task<ProductInfo?> FindAsync(string barcode, CancellationToken ct = default);
}

/// <summary>
/// Product names by barcode from Open Food Facts (free, open database, no key). Only the barcode is sent. Answers,
/// found or not, are kept for the whole run (and saved in the agent's data folder), so the same package is asked once.
/// </summary>
public sealed class OpenFoodFactsLookup : IProductLookup
{
    public const string Endpoint = "https://world.openfoodfacts.org/api/v2/product/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly string? _cachePath;
    private readonly ConcurrentDictionary<string, ProductInfo?> _cache;

    public OpenFoodFactsLookup(HttpMessageHandler? handler = null, string? cachePath = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(8);
        // Open Food Facts asks apps to name themselves; a generic name, nothing about the user.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ControlCenterFridge/1.0");
        _cachePath = cachePath;
        _cache = new ConcurrentDictionary<string, ProductInfo?>(LoadCache());
    }

    public static bool IsBarcode(string? code) => code is { Length: >= 8 and <= 14 } && code.All(char.IsAsciiDigit);

    public async Task<ProductInfo?> FindAsync(string barcode, CancellationToken ct = default)
    {
        if (!IsBarcode(barcode)) return null;
        if (_cache.TryGetValue(barcode, out var known)) return known;
        try
        {
            using var res = await _http.GetAsync(Endpoint + barcode + ".json?fields=product_name,product_name_it,generic_name_it,brands,quantity", ct);
            if (!res.IsSuccessStatusCode && res.StatusCode != System.Net.HttpStatusCode.NotFound) return null; // try again next time
            ProductInfo? found = null;
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.TryGetProperty("product", out var p) && p.ValueKind == JsonValueKind.Object)
                {
                    string? S(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s ? s : null;
                    var name = S("product_name_it") ?? S("product_name") ?? S("generic_name_it");
                    var brand = S("brands")?.Split(',')[0].Trim();
                    if (name is not null) found = new ProductInfo(barcode, Clean(name), brand, S("quantity"));
                }
            }
            _cache[barcode] = found;
            SaveCache();
            return found;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    private static string Clean(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 70 ? s[..70] : s;
    }

    private Dictionary<string, ProductInfo?> LoadCache()
    {
        try
        {
            if (_cachePath is not null && File.Exists(_cachePath))
                return JsonSerializer.Deserialize<Dictionary<string, ProductInfo?>>(File.ReadAllText(_cachePath), Json) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException) { }
        return new();
    }

    private void SaveCache()
    {
        if (_cachePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(_cache.Take(2000).ToDictionary(kv => kv.Key, kv => kv.Value), Json));
        }
        catch (IOException) { }
    }
}

/// <summary>No lookups (tests, offline setups).</summary>
public sealed class NoProductLookup : IProductLookup
{
    public Task<ProductInfo?> FindAsync(string barcode, CancellationToken ct = default) => Task.FromResult<ProductInfo?>(null);
}
