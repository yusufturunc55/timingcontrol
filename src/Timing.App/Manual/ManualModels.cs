using Timing.Racing;
using Timing.Storage;

namespace Timing.App.Manual;

/// <summary>Revizyon 34: Manuel Derece Girişi ekranında sporcunun kendi parkurundaki bir nokta.</summary>
/// <param name="Time">Noktada sonuç hesabının kullandığı geçiş (gerçek / manuel / düzeltilmiş). Tahmini geçiş burada değil, <see cref="Estimate"/>'te.</param>
/// <param name="RealTimes">Noktadaki reader (ham chip) geçişleri — düzeltilmiş ya da manuel noktada da gösterilir, değişmez.</param>
public sealed record ManualSheetRow(int Index, TimingPoint Point, PointKind Role, double Metres, DateTime? Time, PassSource Source,
    TimeSpan? GunDegree, TimeSpan? MatDegree, ManualEntryRecord? Manual, EstimatedPass? Estimate, IReadOnlyList<DateTime> RealTimes)
{
    /// <summary>Satır yeni giriş alabilir mi (eksik ya da yalnızca tahmini). Gerçek / manuel değer yetkili düzeltme ister.</summary>
    public bool CanEnter => Source is PassSource.Missing or PassSource.Estimated;

    /// <summary>
    /// Revizyon 95: MANTIKSAL kontrol noktası adı — START / FINISH rolündeki satır her zaman "START" / "FINISH", ara nokta kendi adı. Ortak Start / Finish
    /// halısında iki satır aynı fiziksel noktadadır (adı ör. "Finish"); fiziksel nokta / reader adı mantıksal adın yerine GEÇMEZ.
    /// </summary>
    public string Name => Role switch { PointKind.Start => "START", PointKind.Finish => "FINISH", _ => Point.Name };

    /// <summary>Revizyon 95: fiziksel nokta adı mantıksal addan farklıysa (ör. ortak halıda START satırı → "Finish" noktası) o ad; aynıysa null.</summary>
    public string? PhysicalName => string.Equals(Point.Name, Name, StringComparison.OrdinalIgnoreCase) ? null : Point.Name;

    public string SourceText => Source switch
    {
        PassSource.Real => "Gerçek",
        PassSource.Manual => "Manuel",
        PassSource.Corrected => Manual?.InputMode == (int)ManualInputMode.Recalculated ? "Otomatik yeniden hesaplanan" : "Düzeltilmiş (yetkili)",
        PassSource.Estimated => "Tahmini (~)",
        _ => "Eksik",
    };
}

/// <summary>Revizyon 34: sporcunun manuel derece sayfası (bilgiler + parkur satırları).</summary>
public sealed record ManualSheet(Athlete Athlete, Race Race, AthleteResult Result, DateTime? OfficialStart, DateTime? ChipStart,
    int? GenderRank, IReadOnlyList<ManualSheetRow> Rows, bool ResultsFinal, StartFinishLayout Layout)
{
    /// <summary>Doğrulama için satırlar (tahmini geçiş sıra denetiminde kullanılmaz).</summary>
    public IReadOnlyList<ValidationSlot> Slots =>
        [.. Rows.Select(r => new ValidationSlot(r.Point.Id, r.Name, r.Role, r.Metres, r.Source is PassSource.Estimated or PassSource.Missing ? null : r.Time, r.Source))];
}

/// <summary>Ekrandan gelen ham giriş: nokta, biçim (mutlak saat / Gun derecesi / Mat derecesi) ve metin.</summary>
/// <param name="Slot">Revizyon 50: satır numarası (<see cref="ManualSheetRow.Index"/>); ortak Start / Finish halısında aynı nokta iki satırdır. -1 = noktanın ilk satırı.</param>
public sealed record ManualInput(int PointId, ManualInputMode Mode, string Text, int Slot = -1);

/// <summary>Manuel derece kaydetme isteği. Neden zorunlu; kesinleşmiş sonuçta yetkili onayı (<paramref name="ApprovedBy"/>) zorunlu.</summary>
public sealed record ManualSaveRequest(string Bib, IReadOnlyList<ManualInput> Inputs, string Source, string Reason, bool AcceptWarnings, string ApprovedBy = "");

/// <summary>Gerçek (ya da önceden girilmiş manuel) ölçümün düzeltilmesi: neden ve yetkili onayı zorunlu.</summary>
public sealed record ManualCorrectionRequest(string Bib, ManualInput Input, string Source, string Reason, string ApprovedBy, bool AcceptWarnings);

/// <summary>Kayıt sonucu: kaydedilmediyse <see cref="Issues"/> nedenleri söyler.</summary>
public sealed record ManualSaveResult(bool Saved, long OperationId, IReadOnlyList<ManualPassIssue> Issues, string Message)
{
    public bool HasErrors => Issues.Any(i => i.Level == IssueLevel.Error);
    public bool HasWarnings => Issues.Any(i => i.Level == IssueLevel.Warning);
}

/// <summary>Manuel geçiş ile sonradan gelen gerçek okuma çakışması (kullanıcıya bildirilir; hiçbiri silinmez).</summary>
public sealed record ManualConflict(ManualEntryRecord Manual, Athlete Athlete, string PointName, IReadOnlyList<DateTime> RealTimes);

/// <summary>Geri alma sonucu.</summary>
public sealed record PassUndoResult(long OperationId, string Kind, int Estimates, int Manual, string Message);
