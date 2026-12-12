using System.Text.Encodings.Web;
using System.Text.Json;

namespace Timing.Racing;

/// <summary>
/// Revizyon 74: başlangıç listesinde (StartList) bilinen bir sporcu alanıyla eşleştirilmemiş ek sütunlar — anahtar (dosyadaki sütun
/// başlığı) ve değer metin olarak, dosyadaki sırayla saklanır (<see cref="Athlete.Extra"/>). Değer yorumlanmaz, dönüştürülmez.
/// </summary>
public static class AthleteExtras
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Saklanan metinden anahtar / değer listesi; boş ya da okunamayan metin = boş liste (veri uydurulmaz).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
            var list = new List<KeyValuePair<string, string>>();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                list.Add(new(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText()));
            }
            return list;
        }
        catch (JsonException)
        {
            // Bozuk metin ekranda gösterilmez; kayıt değiştirilmez (yalnızca yeni değer yazılınca üzerine yazılır).
            return [];
        }
    }

    /// <summary>Anahtar / değer listesini saklanacak metne çevirir. Boş değerler yazılmaz; liste boşsa "" döner. Aynı anahtar bir kez (ilk değer).</summary>
    public static string Format(IEnumerable<KeyValuePair<string, string>> items)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (key, value) in items)
        {
            string k = (key ?? "").Trim(), v = (value ?? "").Trim();
            if (k.Length == 0 || v.Length == 0 || dict.ContainsKey(k)) continue;
            dict[k] = v;
            order.Add(k);
        }
        if (order.Count == 0) return "";
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = Options.Encoder }))
        {
            w.WriteStartObject();
            foreach (string k in order) w.WriteString(k, dict[k]);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}
