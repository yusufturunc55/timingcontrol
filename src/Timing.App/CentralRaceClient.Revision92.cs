using System.Text.Json;

namespace Timing.App;

/// <summary>Revizyon 92: merkezde saklanan bir saha chip okuması (Agent'ın reader'dan aldığı özgün ham satır).</summary>
public sealed record CentralReadItem(long Seq, string PointUid, string ReaderUid, string ReaderName, string ComputerName, string Chip, string ReaderTime, string RawLine);

public sealed record CentralReadsPage(bool Ok, string Problem, IReadOnlyList<CentralReadItem> Reads, long Last, bool More);

public static partial class CentralRaceClient
{
    /// <summary>
    /// Revizyon 92: yarışın <paramref name="after"/> sıra numarasından sonraki saha okumalarını OKUR (yarış anahtarı; Revizyon 87 yönetim kimliği).
    /// Hata fırlatmaz.
    /// </summary>
    public static async Task<CentralReadsPage> FieldReadsAsync(CentralInventorySync sync, string serverUrl, string raceUid, long after, int limit = 2000,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(raceUid, out var g)) return new(false, "Yarış merkezi kimliği geçersiz.", [], after, false);
        string path = $"api/v1/races/{g:D}/reads?after={after.ToString(System.Globalization.CultureInfo.InvariantCulture)}&limit={limit.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        var r = await SendWebAsync(sync, serverUrl, HttpMethod.Get, path, null, write: true, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        if (r.Problem is not null) return new(false, r.Problem, [], after, false);
        if (r.Code == 404) return new(false, "Merkezi sunucu saha okumalarını desteklemiyor (sunucu sürümü eski) ya da yarış merkezde yok (HTTP 404).", [], after, false);
        if (r.Code is < 200 or >= 300) return new(false, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).", [], after, false);
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            var root = doc.RootElement;
            static string S(JsonElement x, string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var list = new List<CentralReadItem>();
            foreach (var x in root.GetProperty("reads").EnumerateArray())
                list.Add(new CentralReadItem(x.GetProperty("seq").GetInt64(), S(x, "pointUid"), S(x, "readerUid"), S(x, "readerName"), S(x, "computerName"),
                    S(x, "chip"), S(x, "readerTime"), S(x, "rawLine")));
            long last = root.TryGetProperty("last", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt64() : after;
            bool more = root.TryGetProperty("more", out var m) && m.ValueKind == JsonValueKind.True;
            // Sıra numaraları artan olmalı; değilse yanıt kullanılmaz (imleç geri gitmez).
            if (list.Count > 0 && (list[0].Seq <= after || list.Zip(list.Skip(1)).Any(p => p.Second.Seq <= p.First.Seq) || last < list[^1].Seq))
                return new(false, "Sunucunun yanıtı doğrulanamadı (sıra numaraları).", [], after, false);
            return new(true, "", list, Math.Max(after, last), more);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(false, "Sunucunun yanıtı doğrulanamadı.", [], after, false);
        }
    }
}
