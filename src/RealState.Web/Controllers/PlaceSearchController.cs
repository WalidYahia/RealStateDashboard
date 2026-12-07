using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RealState.Web.Controllers;

/// <summary>
/// Place search for the map pickers (الموقع / الفرع), backed by Google Places (Text Search, the same results as Google
/// Maps). The key stays on the server: <c>GoogleMaps:ApiKey</c>, a key with the «Places API (New)» enabled. Without a
/// key the page falls back to OpenStreetMap search.
/// </summary>
[Authorize]
[Route("PlaceSearch")]
public sealed class PlaceSearchController : Controller
{
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private readonly ILogger<PlaceSearchController> _logger;

    public PlaceSearchController(IHttpClientFactory http, IConfiguration config, ILogger<PlaceSearchController> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    public sealed record PlaceHit(string Name, string? Address, double Lat, double Lng);

    /// <summary>GET /PlaceSearch?q=…&amp;lat=&amp;lng= — up to 8 places, biased towards the given point (the map's centre).</summary>
    [HttpGet]
    public async Task<IActionResult> Search(string? q, double? lat, double? lng, CancellationToken ct)
    {
        var key = _config["GoogleMaps:ApiKey"];
        if (string.IsNullOrWhiteSpace(key)) return Json(new { provider = "none", items = Array.Empty<PlaceHit>() });
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Json(new { provider = "google", items = Array.Empty<PlaceHit>() });

        var body = new Dictionary<string, object>
        {
            ["textQuery"] = q.Trim(),
            ["languageCode"] = "ar",
            ["regionCode"] = "EG",
            ["pageSize"] = 8
        };
        if (lat is double la && lng is double ln)
            body["locationBias"] = new { circle = new { center = new { latitude = la, longitude = ln }, radius = 50000.0 } };

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://places.googleapis.com/v1/places:searchText")
        {
            Content = JsonContent.Create(body)
        };
        req.Headers.Add("X-Goog-Api-Key", key);
        req.Headers.Add("X-Goog-FieldMask", "places.displayName,places.formattedAddress,places.location");

        try
        {
            using var res = await _http.CreateClient().SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Google place search failed: {Status} {Body}", (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct));
                return StatusCode(502, new { error = "تعذّر البحث في خرائط جوجل." });
            }
            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var items = new List<PlaceHit>();
            if (doc.RootElement.TryGetProperty("places", out var places))
            {
                foreach (var p in places.EnumerateArray())
                {
                    if (!p.TryGetProperty("location", out var loc)) continue;
                    var name = p.TryGetProperty("displayName", out var dn) && dn.TryGetProperty("text", out var t) ? t.GetString() : null;
                    var address = p.TryGetProperty("formattedAddress", out var fa) ? fa.GetString() : null;
                    items.Add(new PlaceHit(name ?? address ?? "—", address,
                        loc.GetProperty("latitude").GetDouble(), loc.GetProperty("longitude").GetDouble()));
                }
            }
            return Json(new { provider = "google", items });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Google place search failed.");
            return StatusCode(502, new { error = "تعذّر البحث في خرائط جوجل." });
        }
    }
}
