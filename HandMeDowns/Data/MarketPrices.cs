using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HandMeDowns.Data;

/// <summary>
/// Market board prices from Universalis, a community price database. Only asks when the player
/// presses the button, and only sends item ids and the world id.
/// </summary>
public sealed class MarketPrices : IDisposable
{
    private const int ItemsPerRequest = 100;

    // The server works out how fast an item sells from the sales it's asked for, so asking for none means it never sells.
    private const int SalesPerItem = 50;

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<uint, MarketPrice> prices = new();
    private Task? running;

    public IReadOnlyDictionary<uint, MarketPrice> Prices => this.prices;

    public bool Busy => this.running is { IsCompleted: false };

    public string? Error { get; private set; }

    public DateTime? Updated { get; private set; }

    public void Fetch(uint worldId, IEnumerable<uint> itemIds)
    {
        if (this.Busy || worldId == 0)
            return;
        var ids = itemIds.Distinct().ToList();
        this.Error = null;
        this.running = Task.Run(async () =>
        {
            try
            {
                foreach (var chunk in ids.Chunk(ItemsPerRequest))
                {
                    var url = $"https://universalis.app/api/v2/{worldId}/{string.Join(',', chunk)}?listings=1&entries={SalesPerItem}";
                    var parsed = Parse(await this.http.GetStringAsync(url, this.stop.Token).ConfigureAwait(false));
                    // An item that is no longer listed must not keep its old price.
                    foreach (var id in chunk.Where(id => !parsed.ContainsKey(id)))
                        this.prices.TryRemove(id, out _);
                    foreach (var (id, price) in parsed)
                        this.prices[id] = price;
                }

                this.Updated = DateTime.Now;
            }
            catch (OperationCanceledException) when (this.stop.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                this.Error = ex.Message;
            }
        });
    }

    /// <summary>One item comes back as a bare object; several come back under "items".</summary>
    internal static Dictionary<uint, MarketPrice> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var result = new Dictionary<uint, MarketPrice>();
        var entries = root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object
            ? items.EnumerateObject().Select(p => p.Value)
            : new[] { root };
        foreach (var e in entries)
        {
            if (!e.TryGetProperty("itemID", out var id) || !id.TryGetUInt32(out var itemId))
                continue;
            var price = Number(e, "minPriceNQ");
            if (price <= 0)
                price = Number(e, "minPrice");
            if (price > 0)
                result[itemId] = new MarketPrice((long)price, Number(e, "regularSaleVelocity"));
        }

        return result;
    }

    public void Dispose()
    {
        this.stop.Cancel();
        this.http.Dispose();
    }

    private static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
