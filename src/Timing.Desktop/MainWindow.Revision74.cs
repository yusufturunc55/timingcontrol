using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Revizyon 74: sporcu düzenleme penceresinin denetimleri (tanılama da aynı pencereyi kullanır).</summary>
internal sealed record AthleteDialogParts(FormDialog Dialog, TextBox Bib, TextBox Chip, TextBox First, TextBox Last, ComboBox Race, ComboBox Group,
    ComboBox Country, TextBox Club, ComboBox Gender, ComboBox Age, ComboBox Status, TextBox Email, TextBox Phone, TextBox City, TextBox Town,
    DataGrid? Crossings, DataGrid? Extras, Button? ManualDegree, IReadOnlyList<string> CountryOptions);

public partial class MainWindow
{
    // ================================================================== sporcu düzenleme (Revizyon 74)
    private void ShowAthleteDialog(Athlete? athlete) => BuildAthleteDialog(athlete).Dialog.ShowDialog();

    /// <summary>
    /// Sporcu düzenleme penceresi: mevcut alanlar korunur; Ülke aranabilir liste (yalnızca yarıştaki StartList ülkeleri), Cinsiyet / Yaş Kategorisi /
    /// Mesafe açılır liste, E-posta / Telefon / Şehir / İlçe, Ek Bilgiler (eşleştirilmemiş StartList sütunları), geçiş tablosu ve turuncu
    /// "Manuel Derece Ekle". Kaydet tek işlemdir ve Geri Al ile geri alınabilir.
    /// </summary>
    internal AthleteDialogParts BuildAthleteDialog(Athlete? athlete)
    {
        var rt = Rt!;
        var races = rt.Engine.Races;
        var d = new FormDialog(athlete is null ? Loc.T("Athlete.Title") : $"{Loc.T("Athlete.Title")} #{athlete.Bib} — {athlete.DisplayName}", this, 900, Loc.T("Dlg.Save"));
        d.MakeResizable(720);
        var bib = new TextBox { Text = athlete?.Bib ?? "", Tag = "athlete:bib" };
        var chip = new TextBox { Text = athlete?.ChipId ?? "", FontFamily = new FontFamily("Consolas"), Tag = "athlete:chip" };
        var first = new TextBox { Text = athlete?.FirstName ?? "", Tag = "athlete:first" };
        var last = new TextBox { Text = athlete?.LastName ?? "", Tag = "athlete:last" };
        // Mesafe kendiliğinden atanmaz: "atanmamış" seçeneği her zaman var; silinmiş mesafedeki sporcu da atanmamış görünür.
        int initialRace = athlete?.RaceId ?? (Vm.SelectedRace is { IsRace: true } sel ? sel.Id : Race.Unassigned);
        if (races.All(r => r.Id != initialRace)) initialRace = Race.Unassigned;
        var race = FormDialog.NewCombo(
            [(En ? "— unassigned —" : "— atanmamış —", (object?)Race.Unassigned), .. races.Select(r => (r.Name, (object?)r.Id))], initialRace);
        race.Tag = "athlete:race";
        // Yarış grubu parkur mesafesinden bağımsız; grup kendiliğinden atanmaz.
        var groups = rt.Groups;
        int initialGroup = athlete?.GroupId ?? (Vm.SelectedRace is { IsGroup: true } gs ? gs.GroupId : RaceGroup.None);
        if (groups.All(g => g.Id != initialGroup)) initialGroup = RaceGroup.None;
        var group = FormDialog.NewCombo(
            [(En ? "— no group —" : "— grup yok —", (object?)RaceGroup.None), .. groups.Select(g => (g.Name, (object?)g.Id))], initialGroup);
        group.Tag = "athlete:group";

        // Ülke: yarıştaki sporcuların ülke değerleri (StartList); sabit dünya listesi yok, biçim korunur. Kod ya da ad yazarak aranır.
        var countries = rt.CountryOptions();
        var country = SearchableCombo.Create(countries, athlete?.Country ?? "");
        country.Tag = "athlete:country";
        var club = new TextBox { Text = athlete?.Club ?? "", Tag = "athlete:club" };
        var genders = rt.GenderOptions().ToList();
        string curGender = athlete?.Gender ?? "";
        if (curGender.Length > 0 && !genders.Contains(curGender)) genders.Insert(0, curGender);
        var gender = new ComboBox { ItemsSource = new List<string> { "" }.Concat(genders).ToList(), SelectedItem = curGender, Tag = "athlete:gender" };
        // Yaş kategorisi: seçili mesafenin mevcut kategorileri (mesafe değişince liste yenilenir); yeni kategori yazılabilir.
        var age = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, Tag = "athlete:age" };
        void FillAges()
        {
            string keep = age.Text ?? "";
            var list = rt.AgeCategoryOptions(race.SelectedValue is int rid ? rid : Race.Unassigned).ToList();
            if (keep.Length > 0 && !list.Contains(keep)) list.Insert(0, keep);
            age.ItemsSource = list;
            age.Text = keep;
        }
        age.Text = athlete?.AgeCategory ?? "";
        FillAges();
        race.SelectionChanged += (_, _) => FillAges();
        var status = FormDialog.NewCombo(
            [(En ? "Normal (automatic)" : "Normal (otomatik)", null), ("DNS", AthleteStatus.Dns), ("DNF", AthleteStatus.Dnf), ("DQ (DSQ)", AthleteStatus.Dsq)], athlete?.StatusOverride);
        status.Tag = "athlete:status";
        var email = new TextBox { Text = athlete?.Email ?? "", Tag = "athlete:email" };
        var phone = new TextBox { Text = athlete?.Phone ?? "", FontFamily = new FontFamily("Consolas"), Tag = "athlete:phone" };
        var city = new TextBox { Text = athlete?.City ?? "", Tag = "athlete:city" };
        var town = new TextBox { Text = athlete?.Town ?? "", Tag = "athlete:town" };

        d.AddRow((Loc.T("Col.Bib"), bib), (Loc.T("Col.Chip"), chip), (Loc.T("Col.Race"), race), (En ? "RACE GROUP" : "YARIŞ GRUBU", group));
        d.AddRow((Loc.T("Athlete.First"), first), (Loc.T("Athlete.Last"), last), (Loc.T("Col.Club"), club));
        d.AddRow((Loc.T("Col.Country"), country), (Loc.T("Col.Gender"), gender), (Loc.T("Col.Age"), age), (Loc.T("Athlete.StatusOverride"), status));
        d.AddElement(new TextBlock { Text = En ? "CONTACT AND LOCATION" : "İLETİŞİM VE KONUM", Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 14, 0, 0) });
        d.AddRow((En ? "E-MAIL" : "E-POSTA", email), (En ? "PHONE" : "TELEFON", phone), (En ? "CITY" : "ŞEHİR", city), (En ? "TOWN" : "İLÇE", town));
        d.AddElement(new TextBlock
        {
            Text = En ? "Personal data: used only for athlete management; not written to results, live results, exports, the central server or field clients."
                      : "Kişisel veri: yalnızca sporcu yönetiminde kullanılır; sonuçlara, canlı sonuçlara, dışa aktarmaya, merkezi sunucuya ve saha Client'ına yazılmaz.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });

        DataGrid? extrasGrid = null;
        var extras = AthleteExtras.Parse(athlete?.Extra).Select(kv => new { Key = kv.Key, Value = kv.Value }).ToList();
        if (extras.Count > 0)
        {
            d.AddElement(new TextBlock { Text = En ? "ADDITIONAL INFORMATION" : "EK BİLGİLER", Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 14, 0, 6) });
            extrasGrid = FormDialog.MakeGrid(extras, (En ? "Field" : "Alan", "Key", 220, false), (En ? "Value" : "Değer", "Value", double.NaN, false));
            extrasGrid.Tag = "athlete:extras";
            extrasGrid.MaxHeight = 160;
            GridLook.Apply(extrasGrid);
            d.AddElement(extrasGrid);
        }

        DataGrid? crossingsGrid = null;
        Button? manualButton = null;
        if (athlete is not null)
        {
            var summary = d.AddElement(new TextBlock
            {
                FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 16, 0, 0), Foreground = (Brush)FindResource("AccentBrush"),
            });
            var early = d.AddElement(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = (Brush)FindResource("AmberBrush") });
            d.AddElement(new TextBlock { Text = Loc.T("Athlete.Crossings"), Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 14, 0, 6) });
            crossingsGrid = FormDialog.MakeGrid(Array.Empty<object>(),
                (Loc.T("Athlete.Point"), "Point", 130, false), (En ? "Time (Gun)" : "Derece (Gun Time)", "Degree", 120, true),
                (Loc.T("Athlete.FirstSeen"), "First", 175, true), (Loc.T("Athlete.LastSeen"), "Last", 175, true),
                (Loc.T("Athlete.Reads"), "Reads", 62, true), (Loc.T("Athlete.Source"), "Source", double.NaN, false));
            crossingsGrid.Tag = "athlete:crossings";
            crossingsGrid.MaxHeight = 240;
            crossingsGrid.MinHeight = 80;
            GridLook.Apply(crossingsGrid);
            // Tahmini geçiş turuncu (gerçek reader ölçümü gibi gösterilmez).
            var rowStyle = new Style(typeof(DataGridRow), crossingsGrid.RowStyle);
            var trig = new DataTrigger { Binding = new Binding("Estimated"), Value = true };
            trig.Setters.Add(new Setter(ForegroundProperty, FindResource("AccentBrush")));
            rowStyle.Triggers.Add(trig);
            crossingsGrid.RowStyle = rowStyle;
            d.AddElement(crossingsGrid);
            void Refresh()
            {
                var current = rt.Engine.Athletes.FirstOrDefault(a => a.Id == athlete.Id) ?? athlete;
                var r = rt.Engine.GetResult(current.Id);
                summary.Text = Loc.F("Athlete.Summary", Dash(TimeFormat.Duration(r?.GunTime)), Dash(TimeFormat.Duration(r?.MatTime)), Dash(r?.OverallRank?.ToString()), Dash(r?.CategoryRank?.ToString()));
                // Revizyon 42: En Kısa Geçerli Derece dolmadan gelen finish okuması (finiş sayılmadı, silinmedi).
                early.Text = r is { EarlyFinishReads: > 0 } && rt.Engine.Races.FirstOrDefault(x => x.Id == current.RaceId) is { } ar
                    ? (En ? $"⚠ {r.EarlyFinishReads} finish read(s) before the minimum valid time ({DurationInput.Text(ar.MinLapSeconds)}) after the start — not counted as finish; raw reads kept."
                          : $"⚠ Starttan sonra En Kısa Geçerli Derece ({DurationInput.Text(ar.MinLapSeconds)}) dolmadan {r.EarlyFinishReads} finish geçişi — finiş sayılmadı, ham okuma silinmedi.")
                    : "";
                early.Visibility = early.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                // Revizyon 75: derece = resmi starttan geçen süre (Gun Time referansı); resmi start yoksa "—" (saat uydurulmaz). Reader saati özgün biçimde.
                var gun = rt.Engine.GetOfficialStart(current.Id);
                string Degree(DateTime t) => RaceDegree.FromAbsolute(gun, t) is TimeSpan dg ? RaceDegree.Text(dg) : "—";
                var rows = rt.Engine.GetCrossings(current.Id).Select(c => new CrossingRow(Vm.PointName(c.PointId), TimeFormat.DateClock(c.First), TimeFormat.DateClock(c.Last),
                    c.Reads.ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.T(c.Manual ? "Athlete.Manual" : "Athlete.Chip"), false, c.First, Degree(c.First))).ToList();
                foreach (var e in rt.Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == current.Id))
                {
                    rows.Add(new CrossingRow(Vm.PointName(e.PointId), "~ " + TimeFormat.DateClock(e.Time), "", "—", En ? "Estimated (~)" : "Tahmini (~)", true, e.Time, "~" + Degree(e.Time)));
                }
                crossingsGrid.ItemsSource = rows.OrderBy(x => x.Sort).ToList();
            }
            Refresh();
            // AddExtraButton başa ekler: sıra Sporcuyu Sil · Manuel Derece Ekle · Kaydet · Vazgeç.
            manualButton = d.AddExtraButton(En ? "Add Manual Time" : "Manuel Derece Ekle", () =>
            {
                try
                {
                    var current = rt.Engine.Athletes.FirstOrDefault(a => a.Id == athlete.Id) ?? athlete;
                    if (new ManualDegreeWindow(d, rt, current.Bib).ShowDialog() == true) Refresh();
                }
                catch (Exception ex)
                {
                    rt.LogError("Manuel Derece Ekle penceresi açılamadı", ex);
                    FormDialog.Error(d, ex.Message);
                }
            });
            manualButton.Style = (Style)FindResource("PrimaryButton");
            manualButton.Tag = "athlete:manual-degree";
            d.AddExtraButton(Loc.T("Athlete.Delete"), () =>
            {
                if (!FormDialog.Confirm(d, Loc.F("Athlete.DeleteConfirm", athlete.Bib))) return;
                rt.DeleteAthlete(athlete.Id);
                d.DialogResult = false;
            });
        }

        d.Validate = () =>
        {
            string countryText = (country.Text ?? "").Trim();
            if (countryText.Length > 0 && !countries.Contains(countryText) && countryText != (athlete?.Country ?? "") &&
                !FormDialog.Confirm(d, En ? $"\"{countryText}\" is not in this race's start list countries. Save anyway?"
                                          : $"\"{countryText}\" bu yarışın StartList ülkelerinde yok. Yine de kaydedilsin mi?"))
            {
                return En ? "Choose a country from the list." : "Listeden bir ülke seçin.";
            }
            string mail = email.Text.Trim(), tel = phone.Text.Trim();
            if (mail.Length > 0 && !LooksLikeEmail(mail)) return En ? "E-mail address is not valid." : "E-posta adresi geçerli değil (ör. ad@alan.com).";
            if (tel.Length > 0 && !LooksLikePhone(tel)) return En ? "Phone number may contain only digits, +, space, -, ( ) and /." : "Telefon numarası yalnızca rakam, +, boşluk, -, ( ) ve / içerebilir.";
            // Mevcut kayıttan türetilir: pencerede olmayan alanlar (doğum tarihi, ek bilgiler vb.) korunur.
            var baseAthlete = athlete ?? new Athlete(0, "", "", "", "", Race.Unassigned, "", "", "", "", null);
            rt.SaveAthlete(baseAthlete with
            {
                Bib = bib.Text.Trim(), ChipId = chip.Text.Trim(), FirstName = first.Text.Trim(), LastName = last.Text.Trim(), RaceId = (int)race.SelectedValue!,
                Country = countryText, Club = club.Text.Trim(), Gender = (gender.SelectedItem as string ?? "").Trim(), AgeCategory = (age.Text ?? "").Trim(),
                StatusOverride = status.SelectedValue as AthleteStatus?, GroupId = (int)group.SelectedValue!,
                Email = mail, Phone = tel, City = city.Text.Trim(), Town = town.Text.Trim(),
            });
            return null;
        };
        return new AthleteDialogParts(d, bib, chip, first, last, race, group, country, club, gender, age, status, email, phone, city, town,
            crossingsGrid, extrasGrid, manualButton, countries);

        static string Dash(string? s) => string.IsNullOrEmpty(s) ? "—" : s;
    }

    /// <summary>Geçiş tablosu satırı (Estimated = tahmini, turuncu gösterilir).</summary>
    internal sealed record CrossingRow(string Point, string First, string Last, string Reads, string Source, bool Estimated, DateTime Sort, string Degree = "");

    internal static bool LooksLikeEmail(string s)
    {
        int at = s.IndexOf('@');
        return at > 0 && at == s.LastIndexOf('@') && at < s.Length - 3 && s.IndexOf('.', at) > at + 1 && !s.Any(char.IsWhiteSpace) && !s.EndsWith('.');
    }

    internal static bool LooksLikePhone(string s) => s.Any(char.IsAsciiDigit) && s.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '(' or ')' or '/' or '.');

    // ================================================================== Geri Al (Revizyon 74)
    private void Undo_Click(object sender, RoutedEventArgs e) => UndoLastAction();

    /// <summary>Metin düzenleme alanında mı (o zaman Ctrl+Z alanın kendi geri almasıdır).</summary>
    internal static bool IsTextEditing(IInputElement? focused) =>
        focused is TextBoxBase or PasswordBox || (focused is DependencyObject o && UiTree.FindAncestor<ComboBox>(o) is { IsEditable: true });

    /// <summary>
    /// Son geri alınabilir işlemi geri alır. Revizyon 80: önce koyu temalı onay penceresi (<see cref="UndoConfirm"/>; Vazgeç varsayılan); Geri Al
    /// düğmesi ve Ctrl+Z aynı yoldan geçer. Reddedilirse nedeni gösterilir (hiçbir şey değişmez).
    /// </summary>
    internal UndoResult? UndoLastAction()
    {
        if (Vm.Runtime is not { } rt) return null;
        bool quiet = UndoConfirm.Quiet;
        UndoConfirm.Quiet = quiet || QuietUndo;
        try
        {
            var r = UndoConfirm.Run(this, rt, rt.PreviewNextUndo, "Geri alınabilecek işlem yok.");
            Vm.RefreshUndo();
            LastUndoMessage = r.Message;
            return new UndoResult(r.Done, r.Message);
        }
        finally
        {
            UndoConfirm.Quiet = quiet;
        }
    }

    /// <summary>Tanılama: ret iletisi pencere açmadan <see cref="LastUndoMessage"/>'a yazılır.</summary>
    internal bool QuietUndo { get; set; }

    /// <summary>Tanılama: son geri alma iletisi.</summary>
    internal string LastUndoMessage { get; private set; } = "";
}
