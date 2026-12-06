using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r14): Mesafe Düzenle penceresi — sol bölme (mesafe listesi ve bilgileri), sağ bölme (Start → TP → Finish);
    /// sabit Start / Finish silinemez ve taşınamaz; ara nokta ekleme, ad / km değiştirme, sıralama; hata kuralları (aynı ad,
    /// negatif km, TP km'si Finish'ten büyük, sıra); kayıttan sonra kart, ana tablodaki km sütunları ve Canlı Geçişler yapısı.
    /// Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision14DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        string Km(double m) => MetreInput.Text(m);
        int KmOf(DistancePointRow r) => MetreInput.TryParse(r.Km, out double m) ? (int)m : 0;

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var race = rt.Engine.Races.Where(r => r.DistanceM > 0).OrderByDescending(r => r.DistanceM).First();
        var card = Vm.Races.Single(c => c.Id == race.Id);
        long raw0 = rt.Db.RawCount;

        // Canlı Geçişler açık: parkur kaydı yapı değişikliği olarak Koşu Listesini yeniden kurdurmalı.
        var live = new LivePassesWindow(this);
        live.Show();
        await WaitFor(() => live.RunRowsForDiagnostics.Count == rt.Engine.AthleteCount, 15000);
        int liveRebuilds0 = live.RunListRebuildsForDiagnostics;

        // ---- 0) Panel: genel Düzenle düğmesi yok; her mesafe kartında kendi düzenleme ikonu, Tüm Sporcular'da yok
        Pump();
        var editIcons = FindChildren<Button>(RaceList).Where(b => b.IsVisible && b.Content is "").ToList();
        var iconCards = editIcons.Select(b => b.DataContext).OfType<RaceCard>().ToList();
        var visibleRaceCards = Vm.Races.Where(c => c.IsRace && c.PanelVisibility == Visibility.Visible).ToList();
        Ok(FindName("EditRaceButton") is null && FindName("ManageRacesButton") is Button
           && iconCards.Count == visibleRaceCards.Count && iconCards.All(c => c.IsRace) && !iconCards.Any(c => c.IsAll),
            $"Panel: genel Düzenle düğmesi yok; {iconCards.Count} mesafe kartının her birinde düzenleme ikonu var ({string.Join(", ", iconCards.Select(c => c.Name))}); Tüm Sporcular kartında yok.");

        // ---- 1) Küçük pencere: yalnızca bu mesafe; solda temel bilgiler, sağda noktalar
        var w = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        var list = FindChild<ListBox>(w);
        Ok((list is null || !list.IsVisible) && w.Title.Contains(race.Name, StringComparison.Ordinal) && w.NameText == race.Name
           && w.RowElementCount == w.Rows.Count && w.Rows.Count >= 2 && w.ActualWidth < 950,
            $"Küçük pencere \"{w.Title}\" açıldı ({w.ActualWidth:0} px): mesafe listesi yok; solda ad / uzunluk / durum, sağda {w.RowElementCount} nokta satırı.");
        var start = w.Rows[0];
        var finish = w.Rows[^1];
        Ok(start is { Kind: PointKind.Start, IsFixed: false, Km: "0" } && finish is { Kind: PointKind.Finish, IsFixed: true } && KmOf(finish) == race.DistanceM && w.HasStart,
            $"Sıra: {string.Join(" → ", w.Rows.Select(r => $"{r.Name} ({r.Km})"))}. Start en üstte (0 km; kullanıcı ekler / çıkarır), Finish ({finish.Km} km = mesafe uzunluğu) sabit.");
        SaveWindowImage(w, Path.Combine(outDir, "r14-01-pencere.png"));

        // ---- 2) Sabit noktalar silinemez / taşınamaz
        int count0 = w.Rows.Count;
        Ok(!w.Remove(finish) && !w.SortByKm() && w.Rows.Count == count0
           && ReferenceEquals(w.Rows[0], start) && ReferenceEquals(w.Rows[^1], finish),
            "Finish silinemedi; Start en üstte, Finish her zaman en sonda (Revizyon 18: taşıma düğmesi yok, sıra km'ye göre).");
        // Revizyon 15-B düzeltmesi: Start parkurdan çıkarılabilir; "Start Ekle" aynı noktayı en üste geri ekler.
        bool startRemoved = w.Remove(start);
        bool noStart = !w.HasStart && w.Rows.Count == count0 - 1;
        var again = w.AddStart();
        Ok(startRemoved && noStart && again is { Kind: PointKind.Start, Km: "0" } && again.PointId == start.PointId && w.HasStart && w.AddStart() is null && w.Rows.Count == count0,
            "Start çıkarıldı ve \"Start Ekle\" ile aynı nokta en üste geri eklendi (ikinci Start eklenmez).");
        start = w.Rows[0];

        int prev = w.Rows.Where(r => r.Kind != PointKind.Finish).Select(KmOf).Max();
        int fin = KmOf(finish);
        int kmA = prev + (fin - prev) * 3 / 4, kmB = prev + (fin - prev) / 4;

        // ---- 3) Hata kuralları (kaydedilmez, mesaj gösterilir)
        string? Try(Func<DistancePointRow> add)
        {
            var row = add();
            Pump();
            string? e = w.SaveForDiagnostics();
            w.Remove(row);
            Pump();
            return e;
        }
        var courseBefore = rt.GetCourse(race.Id);
        string? dup = Try(() => w.AddPoint(start.Name.ToUpperInvariant(), Km(kmB)));
        Ok(dup is not null && dup.Contains("birden fazla", StringComparison.Ordinal), $"Aynı ad: \"{dup}\"");
        string? neg = Try(() => w.AddPoint("R14 Negatif", "-2"));
        Ok(neg is not null && neg.Contains("negatif", StringComparison.OrdinalIgnoreCase), $"Negatif km: \"{neg}\"");
        string? over = Try(() => w.AddPoint("R14 Fazla", Km(fin + 1000)));
        Ok(over is not null && over.Contains("Finish", StringComparison.Ordinal), $"TP km'si Finish'ten büyük: \"{over}\"");
        string? empty = Try(() => w.AddPoint("R14 Kmsiz", ""));
        Ok(empty is not null, $"Km'si girilmemiş ara nokta: \"{empty}\"");

        var a = w.AddPoint("R14 A", Km(kmA));
        var b = w.AddPoint("R14 B", Km(kmB));
        Pump();
        Ok(w.Rows.IndexOf(b) < w.Rows.IndexOf(a) && ReferenceEquals(w.Rows[^1], finish),
            $"Ekle: yeni noktalar km sırasına göre Finish'in önüne yerleşti ({b.Name} {b.Km} km, {a.Name} {a.Km} km).");
        // Revizyon 18: km değişince satırlar km'ye göre sıralanır (elle taşıma yok).
        string kmA0 = a.Km;
        a.Km = Km(kmB - 1);
        bool sorted = w.SortByKm();
        Pump();
        Ok(sorted && w.Rows.IndexOf(a) < w.Rows.IndexOf(b) && ReferenceEquals(w.Rows[^1], finish) && w.HasStart,
            $"Km sıralaması: {a.Name} km {a.Km} yapılınca {b.Name}'nin önüne geçti; Start üstte, Finish sonda.");
        a.Km = kmA0;
        w.SortByKm();
        Pump();
        string? bad = Try(() => w.AddPoint("R14 Hatalı", "abc"));
        Ok(bad is not null && bad.Contains("(m)", StringComparison.Ordinal), $"Okunamayan metre: \"{bad}\"");
        SaveWindowImage(w, Path.Combine(outDir, "r14-02-hata-mesaji.png"));
        var courseAfterErrors = rt.GetCourse(race.Id);
        Ok(courseAfterErrors.Points.Select(e => (e.Point.Id, e.DistanceM)).SequenceEqual(courseBefore.Points.Select(e => (e.Point.Id, e.DistanceM)))
           && courseAfterErrors.IsDefault == courseBefore.IsDefault,
            "Hatalı denemelerin hiçbiri kaydedilmedi (parkur aynı).");

        // ---- 4) Ad ve km değiştir, kaydet
        b.Name = "R14 Köprü";
        a.Km = Km(kmA + 100);
        Pump();
        string? saved = w.SaveForDiagnostics();
        Pump();
        Ok(saved is null && w.MessageText.StartsWith("Kaydedildi", StringComparison.Ordinal), "Kaydet: " + (saved ?? w.MessageText));
        var course = rt.GetCourse(race.Id);
        var names = course.Points.Select(e => e.Point.Name).ToList();
        Ok(!course.IsDefault && names[0] == start.Name && names[^1] == finish.Name
           && names.IndexOf("R14 Köprü") >= 0 && names.IndexOf("R14 Köprü") < names.IndexOf("R14 A")
           && course.Points.Single(e => e.Point.Name == "R14 A").DistanceM == kmA + 100,
            $"Kaydedilen parkur: {string.Join(" → ", course.Points.Select(e => $"{e.Point.Name} ({Km(e.DistanceM)})"))}.");
        Ok(w.Rows.Count == course.Points.Count && w.HasStart && w.Rows[^1].IsFixed && !w.IsDirty,
            "Pencere kayıttan sonra yeniden yüklendi (Start en üstte, Finish sabit, kaydedilmemiş değişiklik yok).");
        SaveWindowImage(w, Path.Combine(outDir, "r14-03-kaydedildi.png"));

        // ---- 5) Modüller arası etki: kart, ana tablo km sütunları, Canlı Geçişler
        if (!card.IsExpanded) Vm.ToggleCourse(card);
        // Revizyon 17: ara noktalar ayrı sütun değil; Geçiş Süreleri sütununun mesafe sırası (AthleteRow.Layouts) güncellenir.
        bool LayoutHas(string name) => AthleteRow.Layouts.TryGetValue(race.Id, out var l) && l.Any(x => x.Name == name);
        await WaitFor(() => LayoutHas("R14 Köprü"), 10000);
        await WaitFor(() => live.RunListRebuildsForDiagnostics > liveRebuilds0, 10000);
        Pump();
        Ok(card.CoursePoints.Any(p => p.Name == "R14 Köprü" && p.Kind == "TP") && card.CoursePoints.Any(p => p.Name == "R14 A"),
            $"Sol kart güncellendi: {string.Join(" | ", card.CoursePoints.Select(p => p.Name))}.");
        Ok(LayoutHas("R14 Köprü") && LayoutHas("R14 A"),
            $"Ana tablo Geçiş Süreleri sırası güncellendi: {string.Join(", ", AthleteRow.Layouts.GetValueOrDefault(race.Id)?.Select(x => x.Name) ?? [])}.");
        Ok(live.RunListRebuildsForDiagnostics > liveRebuilds0,
            $"Canlı Geçişler yapısı yeniden kuruldu ({liveRebuilds0} → {live.RunListRebuildsForDiagnostics}).");
        Ok(rt.Db.RawCount >= raw0, $"Ham okumalar silinmedi ({raw0:N0} → {rt.Db.RawCount:N0}).");
        SaveWindowImage(this, Path.Combine(outDir, "r14-04-ana-ekran.png"));

        // ---- 6) Silme: ara nokta parkurdan çıkar, yarıştan silinmez
        w.Remove(w.Rows.First(r => r.Name == "R14 A"));
        string? removed = w.SaveForDiagnostics();
        Pump();
        Ok(removed is null && rt.GetCourse(race.Id).Points.All(e => e.Point.Name != "R14 A") && rt.Engine.Points.Any(p => p.Name == "R14 A"),
            "Sil: \"R14 A\" parkurdan çıkarıldı, zaman noktası yarışta duruyor (ham okumalar / reader atamaları korunur).");

        w.CloseForDiagnostics();
        live.Close();
        if (card.IsExpanded) Vm.ToggleCourse(card);
        Pump();
        return report.ToString();
    }
}
