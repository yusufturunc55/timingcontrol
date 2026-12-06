using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 27: sonuç tablosunun en solunda seçim kutuları yerine "Sıra" sütunu. Numara, tablonun o anki görünümündeki konumdur:
/// önce süzgeçler (mesafe, durum, kategori, cinsiyet, ülke, arama), sonra aktif sıralama (Sırala açılır kutusu ya da sütun başlığı).
/// Süzgeç ya da sıralama değişince 1'den yeniden numaralanır. Yalnızca görünümdür: sporcu, geçiş ve resmi derece değişmez.
/// </summary>
public partial class MainWindow
{
    private const string RankKey = "__rank";
    private ListCollectionView? _rankedView;
    private bool _rankPending;

    private DataGridColumn BuildRankColumn()
    {
        var text = new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center));
        text.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        text.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily("Consolas")));
        return new DataGridTextColumn
        {
            Header = En ? "#" : "Sıra",
            Binding = new Binding(nameof(AthleteRow.RankText)) { Mode = BindingMode.OneWay },
            ElementStyle = text,
            Width = 46,
            IsReadOnly = true,
            CanUserSort = false,
            CanUserReorder = false,
            CanUserResize = false,
            SortMemberPath = RankKey,
        };
    }

    /// <summary>Görünüm değişince (süzgeç, sıralama, satır ekleme / çıkarma) Sıra numaralarını yeniler.</summary>
    private void AttachRankNumbering(ListCollectionView view)
    {
        if (_rankedView is not null) ((INotifyCollectionChanged)_rankedView).CollectionChanged -= OnRankedViewChanged;
        _rankedView = view;
        ((INotifyCollectionChanged)view).CollectionChanged += OnRankedViewChanged;
        Renumber();
    }

    private void OnRankedViewChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Aynı turdaki çok sayıda değişiklik tek numaralandırmada toplanır (büyük tablolarda gereksiz tekrar yok).
        if (_rankPending) return;
        _rankPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _rankPending = false;
            Renumber();
        });
    }

    /// <summary>Görünümdeki satırları sırayla 1, 2, 3 … numaralar; görünmeyen satırların numarası silinir. Numaralanan satır sayısını döndürür.</summary>
    internal int Renumber()
    {
        if (_rankedView is not { } view || !ReferenceEquals(view, _view)) return 0;
        var visible = new HashSet<AthleteRow>();
        int n = 0;
        foreach (AthleteRow row in view)
        {
            row.Rank = ++n;
            visible.Add(row);
        }
        foreach (var row in Vm.Rows)
        {
            if (row.Rank != 0 && !visible.Contains(row)) row.Rank = 0;
        }
        return n;
    }
}
