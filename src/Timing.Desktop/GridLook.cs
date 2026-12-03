using System.Windows;
using System.Windows.Controls;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 09: Excel benzeri tablo görünümü (ana sonuç tablosu ve Canlı Geçişler).
/// Izgara çizgileri, kaydırma ve almaşık satırlar "ExcelGrid" stilinden gelir. Kalın başlık ve turuncu seçili satır
/// sütun düzeyinde verilir: uygulamadaki örtük başlık/hücre stilleri DataGrid.ColumnHeaderStyle / CellStyle'ı bastırdığı için.
/// </summary>
public static class GridLook
{
    /// <summary>Tabloya Excel benzeri görünümü uygular. Sütunlar eklendikten sonra çağrılır; sütuna özel stil varsa korunur.</summary>
    public static void Apply(DataGrid grid)
    {
        var app = Application.Current;
        grid.Style = (Style)app.FindResource("ExcelGrid");
        var header = (Style)app.FindResource("ExcelHeader");
        var cell = (Style)app.FindResource("ExcelCell");
        foreach (var column in grid.Columns)
        {
            column.HeaderStyle ??= header;
            column.CellStyle ??= cell;
        }
    }

    /// <summary>Zaman/süre değerleri için sağa hizalı metin stili.</summary>
    public static Style TimeText => (Style)Application.Current.FindResource("TimeCellText");
}
