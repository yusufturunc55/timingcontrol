using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Parkur düzenleme satırı (Revizyon 10). Ad, tür ve km tabloda doğrudan düzenlenir.</summary>
public sealed class CourseEditRow : ObservableObject
{
    /// <summary>0 = yeni nokta (kaydedilince oluşturulur ya da aynı adlı ortak nokta kullanılır).</summary>
    public int PointId { get; init; }

    private string _order = "";
    public string Order { get => _order; set => Set(ref _order, value); }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private PointKind _kind = PointKind.Checkpoint;
    public PointKind Kind { get => _kind; set => Set(ref _kind, value); }

    private string _km = "";
    /// <summary>Km metin olarak ("5", "21,1", "42.195"); boş = belirtilmedi.</summary>
    public string Km { get => _km; set => Set(ref _km, value); }

    public string Readers { get; init; } = "";
    public string Shared { get; init; } = "";
}

/// <summary>
/// Revizyon 10 — mesafe ve parkur düzenleme: mesafe adı, uzunluk, tur, en kısa süre; parkur noktaları (Start / TP / Finish),
/// sıraları ve mesafeye özel km değerleri. Noktalar sabit değildir; eklenir, silinir, yeniden adlandırılır, sıralanır.
/// Parkurdan çıkarılan nokta yarıştan silinmez (reader ve ham okumalar korunur).
/// </summary>
public sealed class CourseEditorDialog : FormDialog
{
    private readonly EventRuntime _rt;
    private readonly Race _race;
    private readonly DataGrid _grid;
    private readonly ComboBox _existing;
    private readonly TextBox _name, _km, _laps, _minLap;

    public ObservableCollection<CourseEditRow> Rows { get; } = [];

    private static bool En => Loc.Instance.Language == "en";
    private static string L(string tr, string en) => En ? en : tr;

    private static readonly (string Text, PointKind Kind)[] Kinds =
        [("Start", PointKind.Start), ("TP", PointKind.Checkpoint), ("Finish", PointKind.Finish)];

    public CourseEditorDialog(EventRuntime rt, Race race, Window owner)
        : base(L("Mesafe ve Parkur — ", "Distance and Course — ") + race.Name, owner, 780, Loc.T("Dlg.Save"))
    {
        _rt = rt;
        _race = race;

        _name = new TextBox { Text = race.Name };
        _km = new TextBox { Text = race.KmText };
        _laps = new TextBox { Text = race.Laps.ToString(CultureInfo.InvariantCulture) };
        _minLap = new TextBox { Text = race.MinLapSeconds.ToString(CultureInfo.InvariantCulture) };
        AddRow((Loc.T("Race.Name"), _name), (L("UZUNLUK (km)", "LENGTH (km)"), _km), (Loc.T("Race.Laps"), _laps), (Loc.T("Race.MinLap"), _minLap));

        AddElement(new TextBlock
        {
            Text = L("PARKUR — Start, ara TP noktaları, Finish (yukarıdan aşağı sırayla)", "COURSE — Start, TP points, Finish (top to bottom)"),
            Style = (Style)Application.Current.Resources["SectionTitle"], Margin = new Thickness(0, 14, 0, 6),
        });

        _grid = new DataGrid
        {
            ItemsSource = Rows, IsReadOnly = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
            CanUserReorderColumns = false, SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
            MinHeight = 190, MaxHeight = 330, RowHeight = 26,
        };
        _grid.Columns.Add(new DataGridTextColumn { Header = L("SIRA", "ORDER"), Binding = new Binding(nameof(CourseEditRow.Order)) { Mode = BindingMode.OneWay }, IsReadOnly = true, Width = 50, FontFamily = new FontFamily("Consolas") });
        _grid.Columns.Add(new DataGridTextColumn { Header = L("NOKTA ADI", "POINT NAME"), Binding = new Binding(nameof(CourseEditRow.Name)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 170 });
        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = L("TÜR", "TYPE"), ItemsSource = Kinds.Select(k => new KeyValuePair<string, PointKind>(k.Text, k.Kind)).ToList(),
            DisplayMemberPath = "Key", SelectedValuePath = "Value", SelectedValueBinding = new Binding(nameof(CourseEditRow.Kind)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 90,
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = "KM", Binding = new Binding(nameof(CourseEditRow.Km)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 80, FontFamily = new FontFamily("Consolas") });
        _grid.Columns.Add(new DataGridTextColumn { Header = L("READER", "READER"), Binding = new Binding(nameof(CourseEditRow.Readers)) { Mode = BindingMode.OneWay }, IsReadOnly = true, Width = 140 });
        _grid.Columns.Add(new DataGridTextColumn { Header = L("DİĞER MESAFELER", "OTHER DISTANCES"), Binding = new Binding(nameof(CourseEditRow.Shared)) { Mode = BindingMode.OneWay }, IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        GridLook.Apply(_grid);
        AddElement(_grid);

        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Btn(string text, Action click, string tip)
        {
            var b = new Button { Content = text, Style = (Style)Application.Current.Resources["MiniButton"], Margin = new Thickness(0, 0, 6, 4), ToolTip = tip };
            b.Click += (_, _) => click();
            bar.Children.Add(b);
        }
        Btn(L("+ TP Ekle", "+ Add TP"), () => AddPoint(PointKind.Checkpoint, ""), L("Finish'in önüne yeni ara nokta ekler", "Adds a new split point before Finish"));
        Btn(L("+ Start", "+ Start"), () => AddPoint(PointKind.Start, "Start"), L("En üste Start noktası ekler", "Adds a Start point at the top"));
        Btn(L("+ Finish", "+ Finish"), () => AddPoint(PointKind.Finish, "Finish"), L("En alta Finish noktası ekler", "Adds a Finish point at the bottom"));
        Btn(L("Sil", "Remove"), RemoveSelected, L("Noktayı bu mesafenin parkurundan çıkarır; yarıştan silmez", "Removes the point from this course only"));
        Btn(L("▲ Yukarı", "▲ Up"), () => MoveSelected(-1), "");
        Btn(L("▼ Aşağı", "▼ Down"), () => MoveSelected(1), "");
        _existing = new ComboBox { MinWidth = 150, Margin = new Thickness(12, 0, 6, 4), DisplayMemberPath = "Name", SelectedValuePath = "Id" };
        bar.Children.Add(new TextBlock { Text = L("Mevcut nokta:", "Existing point:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 4), Style = (Style)Application.Current.Resources["Small"] });
        bar.Children.Add(_existing);
        Btn(L("Ekle", "Add"), AddExisting, L("Başka mesafelerde kullanılan (ortak) noktayı bu parkura ekler", "Adds a shared point used by other distances"));
        AddElement(bar);

        AddNote(L("Nokta adı ve türü fiziksel noktaya aittir: aynı nokta başka mesafelerin parkurunda da varsa (\"Diğer mesafeler\" sütunu) değişiklik onlara da yansır. " +
                  "Sıra ve km bu mesafeye özeldir. \"Sil\" noktayı yalnızca bu parkurdan çıkarır; nokta, reader atamaları ve ham okumalar silinmez. " +
                  "Sonuçlar şimdilik noktanın türüne göre hesaplanır (Start = start matı, TP = ara süre, Finish = bitiş); parkur tanımı sonuç hesabını değiştirmez.",
                  "Point name and type belong to the physical point: if it is on other distances' courses too, they change as well. Order and km are per distance. " +
                  "\"Remove\" only takes the point off this course; the point, its readers and raw reads are kept. Results are still calculated by point type."));

        Load();
        Validate = Save;
    }

    private void Load()
    {
        var course = _rt.GetCourse(_race.Id);
        var readers = _rt.Readers.Select(r => r.Config).ToList();
        Rows.Clear();
        foreach (var e in course.Points)
        {
            Rows.Add(new CourseEditRow
            {
                PointId = e.Point.Id, Name = e.Point.Name, Kind = e.Point.Kind,
                Km = e.DistanceM > 0 ? (e.DistanceM / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) : "",
                Readers = ReaderText(readers, e.Point.Id), Shared = string.Join(", ", _rt.RacesUsingPoint(e.Point.Id, _race.Id)),
            });
        }
        Renumber();
    }

    private static string ReaderText(List<ReaderConfig> readers, int pointId)
    {
        var names = readers.Where(r => r.PointId == pointId).Select(r => r.Name).ToList();
        return names.Count > 0 ? string.Join(", ", names) : L("Atanmadı", "Not assigned");
    }

    private void Renumber()
    {
        for (int i = 0; i < Rows.Count; i++) Rows[i].Order = (i + 1).ToString(CultureInfo.InvariantCulture);
        var used = Rows.Select(r => r.PointId).ToHashSet();
        var names = Rows.Select(r => r.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _existing.ItemsSource = _rt.Engine.Points.Where(p => !used.Contains(p.Id) && !names.Contains(p.Name)).ToList();
    }

    /// <summary>Yeni nokta: Start en üste, Finish en alta, TP ilk Finish'in önüne.</summary>
    public CourseEditRow AddPoint(PointKind kind, string name)
    {
        var row = new CourseEditRow { Name = name, Kind = kind, Readers = L("Atanmadı", "Not assigned") };
        int at = kind switch
        {
            PointKind.Start => 0,
            PointKind.Finish => Rows.Count,
            _ => Rows.Select((r, i) => (r, i)).Where(x => x.r.Kind == PointKind.Finish).Select(x => x.i).DefaultIfEmpty(Rows.Count).First(),
        };
        Rows.Insert(at, row);
        Renumber();
        _grid.SelectedItem = row;
        if (kind == PointKind.Checkpoint && name.Length == 0)
        {
            _grid.ScrollIntoView(row);
            _grid.CurrentCell = new DataGridCellInfo(row, _grid.Columns[1]);
            _grid.BeginEdit();
        }
        return row;
    }

    private void AddExisting()
    {
        if (_existing.SelectedItem is not TimingPoint p) return;
        var readers = _rt.Readers.Select(r => r.Config).ToList();
        var row = new CourseEditRow
        {
            PointId = p.Id, Name = p.Name, Kind = p.Kind,
            Km = p.DistanceM > 0 ? (p.DistanceM / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) : "",
            Readers = ReaderText(readers, p.Id), Shared = string.Join(", ", _rt.RacesUsingPoint(p.Id, _race.Id)),
        };
        int at = p.Kind switch
        {
            PointKind.Start => 0,
            PointKind.Finish => Rows.Count,
            _ => Rows.Select((r, i) => (r, i)).Where(x => x.r.Kind == PointKind.Finish).Select(x => x.i).DefaultIfEmpty(Rows.Count).First(),
        };
        Rows.Insert(at, row);
        Renumber();
        _grid.SelectedItem = row;
    }

    public void RemoveSelected()
    {
        if (_grid.SelectedItem is not CourseEditRow row) return;
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        Rows.Remove(row);
        Renumber();
    }

    public void MoveSelected(int delta)
    {
        if (_grid.SelectedItem is not CourseEditRow row) return;
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        int i = Rows.IndexOf(row), j = i + delta;
        if (j < 0 || j >= Rows.Count) return;
        Rows.Move(i, j);
        Renumber();
        _grid.SelectedItem = row;
    }

    /// <summary>Satırları çalışma katmanının beklediği biçime çevirir; km okunamazsa hata metni döner.</summary>
    public (List<CourseEditItem>? Items, string? Error) BuildItems()
    {
        var items = new List<CourseEditItem>();
        for (int i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            if (!MainWindow.TryParseKm(r.Km, out int m)) return (null, L($"{i + 1}. satır: km değeri okunamadı (ör. 5 ya da 21,1).", $"Row {i + 1}: km value not readable (e.g. 5 or 21.1)."));
            items.Add(new CourseEditItem(r.PointId, r.Name, r.Kind, m));
        }
        return (items, null);
    }

    private string? Save()
    {
        _grid.CommitEdit(DataGridEditingUnit.Cell, true);
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!MainWindow.TryParseKm(_km.Text, out int length)) return L("Uzunluk: km girin, ör. 42,195 (ya da boş bırakın)", "Length: enter km, e.g. 42.195 (or leave empty)");
        if (!int.TryParse(_laps.Text, out int laps) || laps is < 1 or > 500) return Loc.T("Race.Laps") + " ?";
        if (!int.TryParse(_minLap.Text, out int minLap) || minLap < 0) return Loc.T("Race.MinLap") + " ?";
        var (items, error) = BuildItems();
        if (error is not null) return error;
        if (_rt.ValidateCourse(_race.Id, items!) is { } problem) return problem;

        // Ortak noktanın adı/türü değişecekse kullanıcı onaylar (diğer mesafelerin parkuru da etkilenir).
        var points = _rt.Engine.Points.ToDictionary(p => p.Id);
        var sharedChanges = Rows.Where(r => r.PointId > 0 && r.Shared.Length > 0 && points.TryGetValue(r.PointId, out var p)
                                            && (p.Name != r.Name.Trim() || p.Kind != r.Kind)).ToList();
        if (sharedChanges.Count > 0 && !Confirm(this, L(
                $"Şu ortak noktaların adı/türü değişecek ve diğer mesafelere de yansıyacak: {string.Join(", ", sharedChanges.Select(r => r.Name.Trim() + " (" + r.Shared + ")"))}. Devam edilsin mi?",
                $"These shared points will change on other distances too: {string.Join(", ", sharedChanges.Select(r => r.Name.Trim()))}. Continue?")))
        {
            return L("Kaydedilmedi.", "Not saved.");
        }

        if (_name.Text.Trim() != _race.Name || length != _race.DistanceM || laps != _race.Laps || minLap != _race.MinLapSeconds)
        {
            _rt.SaveRace(_race with { Name = _name.Text, DistanceM = length, Laps = laps, MinLapSeconds = minLap });
        }
        _rt.SaveCourse(_race.Id, items!);
        return null;
    }

    /// <summary>Yalnızca tanılama: kaydetme adımını pencere kapanmadan çalıştırır.</summary>
    internal string? SaveForDiagnostics() => Save();
}
