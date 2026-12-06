using System.Globalization;
using System.Windows;
using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 41 — Yarış Kurulum Sihirbazı'nın ana pencereye bağlanması:
///  • Yeni Yarış: önce 1. adım (ad, tarih, organizasyon) sorulur; yarış klasörü + YBT.db oluşturulur ve sihirbaz 2. adımdan açılır.
///  • Yarış açıldığında kurulumu yarım kalmışsa (YBT.db meta <c>setup_state</c>, tamamlanmamış) sihirbaz kaldığı adımdan kendiliğinden açılır.
///    Kurulum durumu olmayan yarışlar (sihirbaz öncesi / eski program yarışı) ve tamamlanmış kurulumlar için AÇILMAZ.
///  • Veri → "Yarış Kurulumu / Kurulum Özeti…" ile her zaman yeniden açılır.
/// </summary>
public partial class MainWindow
{
    private SetupWizardWindow? _setupWizard;

    /// <summary>Açık sihirbaz (tanılama / test).</summary>
    internal SetupWizardWindow? SetupWizard => _setupWizard is { IsLoaded: true } w ? w : null;

    /// <summary>Kurulum sihirbazını açar (açıksa öne getirir; istenen adıma geçer). Bağımsız pencere: ana pencere de kullanılabilir.</summary>
    internal SetupWizardWindow? ShowSetupWizard(SetupStep? step = null)
    {
        if (Rt is not { } rt) return null;
        // Revizyon 43 (kök neden): açık sihirbaz başka (önceki / kapatılmış) yarışa bağlıysa yeniden kullanılmaz — önceki yarışın
        // mesafeleri yeni yarışta görünüyor ve kayıtlar eski yarışa gidebiliyordu. Kapatılır, açık yarış için yeni pencere açılır.
        if (_setupWizard is { } stale && !ReferenceEquals(stale.Runtime, rt))
        {
            CloseSetupWizard();
        }
        if (_setupWizard is { } open && open.IsLoaded)
        {
            if (step is { } s) open.Go(s);
            open.Activate();
            return open;
        }
        var w = new SetupWizardWindow(this, rt, step);
        w.Closed += (_, _) =>
        {
            if (ReferenceEquals(_setupWizard, w)) _setupWizard = null;
        };
        _setupWizard = w;
        w.Show();
        return w;
    }

    /// <summary>Revizyon 43: yarış kapanırken / değişirken sihirbaz kapatılır (pencere başka yarışın verisini göstermez, ona yazmaz).</summary>
    internal void CloseSetupWizard()
    {
        if (_setupWizard is not { } w) return;
        _setupWizard = null;
        try
        {
            w.CloseForRaceChange();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Kurulum sihirbazı yarış değişirken kapatılamadı", ex);
        }
    }

    /// <summary>Yarış açıldıktan sonra: kurulum yarım kaldıysa sihirbazı kaldığı adımdan açar (yalnızca yazılabilir yarışta).</summary>
    private void ScheduleSetupWizard(EventRuntime runtime)
    {
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(runtime, Rt) || runtime.ReadOnly || SuppressSetupWizard) return;
            bool pending;
            try
            {
                pending = runtime.SetupPending;
            }
            catch (Exception ex)
            {
                runtime.LogError("Kurulum durumu okunamadı; sihirbaz açılmadı (yarış verisi değişmedi)", ex);
                return;
            }
            if (!pending) return;
            runtime.LogInfo("Yarış kurulumu tamamlanmamış; Yarış Kurulum Sihirbazı kaldığı adımdan açılıyor.");
            ShowSetupWizard();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Tanılama / ekran görüntüsü çalıştırmalarında sihirbazın kendiliğinden açılmasını engeller.</summary>
    internal static bool SuppressSetupWizard { get; set; }

    /// <summary>
    /// Yeni Yarış (Revizyon 41): kurulum sihirbazının 1. adımı. Ad, tarih ve organizasyon girilir; aynı adlı yarış varsa oluşturulmaz.
    /// Onaylanınca yarış klasörü (standart alt klasörler + YBT.db) oluşturulur ve sihirbaz Tag List adımından devam eder.
    /// </summary>
    private async void NewEvent_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.Settings.ReadOnly)
        {
            FormDialog.Error(this, "Salt okunur mod açık; yeni yarış oluşturulamaz (Ayarlar → Genel).");
            return;
        }
        var d = BuildNewRaceDialog(out var name, out var date, out var org);
        DateTime when = DateTime.Today;
        d.Validate = () =>
        {
            if (name.Text.Trim().Length == 0) return "Yarış adı boş olamaz.";
            if (!DateTime.TryParseExact(date.Text.Trim(), ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
            {
                return "Yarış tarihi gg.aa.yyyy biçiminde olmalı (ör. 26.04.2027).";
            }
            if (Vm.FindSameNamedRace(name.Text) is { } existing)
            {
                return $"Bu adla bir yarış zaten var ({existing}). Mevcut yarışın üzerine yazılmaz; başka bir ad girin.";
            }
            return null;
        };
        if (d.ShowDialog() != true) return;
        string raceName = name.Text.Trim(), organization = org.Text.Trim();
        bool created = false;
        await Guard(async () =>
        {
            await Vm.NewSetupRaceAsync(raceName, when, organization);
            created = true;
        });
        if (created) ShowSetupWizard(SetupStep.TagList);
    }

    /// <summary>Yeni Yarış penceresi (1. adım alanları). Tanılama da kullanır.</summary>
    internal FormDialog BuildNewRaceDialog(out System.Windows.Controls.TextBox name, out System.Windows.Controls.TextBox date, out System.Windows.Controls.TextBox org)
    {
        var d = new FormDialog("Yeni Yarış — Yarış Kurulum Sihirbazı (1 / 8)", this, 520, "Yarışı Oluştur ve Devam Et");
        name = d.AddText("Yarış adı", "");
        date = d.AddText("Yarış tarihi (gg.aa.yyyy)", DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        org = d.AddText("Organizasyon (isteğe bağlı)", "");
        d.AddNote($"Yarış {Vm.Paths.RacesRoot} içinde kendi klasöründe oluşturulur (Export, Import, ReaderData, Backup, YBT.db). Aynı adlı yarış varsa oluşturulmaz. " +
                  "Sonraki adımlar: Tag List, StartList, mesafeler ve parkurlar, bilgisayarlar ve reader'lar, zamanlama, ödül kuralları, özet. " +
                  "Kurulum her adımda kaydedilir; yarıda bırakılırsa yarış yeniden açıldığında kaldığı adımdan devam eder.");
        return d;
    }
}
