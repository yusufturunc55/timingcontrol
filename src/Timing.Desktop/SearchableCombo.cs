using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 74: aranabilir / süzülebilir açılır seçim listesi (ör. Ülke). Yazılan metin seçeneklerin içinde (büyük / küçük harf duyarsız) aranır,
/// liste süzülür. Seçenekler çağıranın verdiği listedir (sabit liste yok); değer dönüştürülmez.
/// </summary>
public static class SearchableCombo
{
    public static ComboBox Create(IReadOnlyList<string> options, string current)
    {
        var view = new ListCollectionView(options.ToList());
        var combo = new ComboBox
        {
            IsEditable = true, IsTextSearchEnabled = false, StaysOpenOnEdit = true, ItemsSource = view, Text = current ?? "",
            MaxDropDownHeight = 260,
        };
        if (options.Contains(current ?? "")) combo.SelectedItem = current;
        bool busy = false;
        void Apply()
        {
            if (busy) return;
            busy = true;
            try
            {
                string text = combo.Text ?? "";
                if (combo.SelectedItem is string s && s == text)
                {
                    view.Filter = null;
                    return;
                }
                view.Filter = text.Length == 0 ? null : o => o is string v && v.Contains(text, StringComparison.CurrentCultureIgnoreCase);
                if (combo.IsKeyboardFocusWithin && !view.IsEmpty)
                {
                    combo.IsDropDownOpen = true;
                    // Açılan liste metni seçili yapar; yazmaya devam edilebilsin diye imleç sona alınır.
                    if (combo.Template.FindName("PART_EditableTextBox", combo) is TextBox box)
                    {
                        box.SelectionLength = 0;
                        box.SelectionStart = box.Text.Length;
                    }
                }
            }
            finally
            {
                busy = false;
            }
        }
        // Yazılan (ve programla verilen) metin: ComboBox.Text değişimi her iki yolu da kapsar; metin kutusu olayı yazarken imleç için.
        DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox)).AddValueChanged(combo, (_, _) => Apply());
        combo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Apply()), handledEventsToo: true);
        combo.DropDownClosed += (_, _) =>
        {
            // Yalnızca listeden seçim yapıldıysa (metin = seçim) tüm liste geri gelir; yazılan arama metni varken süzgeç kalır.
            if (combo.SelectedItem is string s && s == (combo.Text ?? "")) view.Filter = null;
        };
        return combo;
    }

    /// <summary>Tanılama / test: listede şu an görünen seçenekler (süzgeç uygulanmış).</summary>
    public static IReadOnlyList<string> Visible(ComboBox combo) =>
        combo.ItemsSource is ICollectionView view ? [.. view.Cast<string>()] : [];
}
