using System.Net;
using Timing.Clock;
using Timing.Reader;

namespace App.Tests;

/// <summary>
/// Revizyon 106 — iPicoWiz analizinden (öneri 1): reader saat yanıtlarını kontrol portundaki (9999) AÇIK BÜTÜN bağlantılara yazar. Başka bir program
/// (iPicoWiz, IPICO Dashboard, başka YBT / Agent) sorgu yaparken YBT'nin bağlantısına istenmeyen yanıt düşer; bu artık ayrı bir "başka program bağlı"
/// uyarısıdır. YBT'nin kendi geç yanıtı başka program SAYILMAZ, reader'a ek bayt yazılmaz, renk standardı değişmez. Sahte sunucu — gerçek cihaz DEĞİL.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon106CiftBaglantiTests
{
    private static TimeSpan Local => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private static async Task Until(Func<bool> ok, string what, int ms = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!ok())
        {
            Assert.True(DateTime.UtcNow < end, "Beklenen durum oluşmadı: " + what);
            await Task.Delay(30);
        }
    }

    [Fact]
    public async Task Baska_baglantinin_sorgusu_YBT_baglantisinda_baska_program_olarak_sayilir()
    {
        await using var fake = new FakeIpicoControlServer(Local) { BroadcastReplies = true };
        await using var ybt = await IpicoControlClient.ConnectAsync("127.0.0.1", fake.Port, null, TimeSpan.FromSeconds(4), CancellationToken.None);
        await ybt.GetDateAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
        Assert.Equal(0, ybt.ForeignReplies);

        int seen = 0;
        ybt.ForeignRepliesSeen += n => Interlocked.Add(ref seen, n);
        await using (var other = await IpicoControlClient.ConnectAsync("127.0.0.1", fake.Port, null, TimeSpan.FromSeconds(4), CancellationToken.None))
        {
            await other.GetDateAsync(TimeSpan.FromSeconds(3), CancellationToken.None);   // "iPicoWiz" sorgusu
            await Task.Delay(300);
        }
        ybt.DrainAvailable();
        Assert.Equal(1, ybt.ForeignReplies);
        Assert.Equal(1, Volatile.Read(ref seen));
        Assert.True(ybt.UnsolicitedReplies >= 1);   // ölçüm reddetme kuralı aynen
        Assert.Equal(2, fake.Commands.Count(c => c == "getdate"));   // YBT ek komut göndermedi
    }

    [Fact]
    public async Task Kendi_gec_yanitimiz_baska_program_sayilmaz()
    {
        await using var fake = new FakeIpicoControlServer(Local) { ProcessingDelay = TimeSpan.FromMilliseconds(700) };
        await using var ybt = await IpicoControlClient.ConnectAsync("127.0.0.1", fake.Port, null, TimeSpan.FromSeconds(4), CancellationToken.None);
        await Assert.ThrowsAsync<TimeoutException>(() => ybt.GetDateAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None));
        await Task.Delay(900);           // kendi yanıtımız geç düşer
        ybt.DrainAvailable();
        Assert.True(ybt.UnsolicitedReplies >= 1);
        Assert.Equal(0, ybt.ForeignReplies);
    }

    [Fact]
    public async Task Help_metnindeki_setdate_parcasi_ve_karsilama_baska_program_sayilmaz()
    {
        await using var fake = new FakeIpicoControlServer(Local) { BroadcastReplies = true };
        await using var ybt = await IpicoControlClient.ConnectAsync("127.0.0.1", fake.Port, null, TimeSpan.FromSeconds(4), CancellationToken.None);
        await ybt.HelpAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
        await ybt.GetDateAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
        ybt.DrainAvailable();
        Assert.Equal(0, ybt.ForeignReplies);
    }

    [Fact]
    public async Task Saat_servisi_reader_basina_kaydeder_gunluge_ayri_uyari_yazar_ve_olcumu_reddeder()
    {
        await using var fake = new FakeIpicoControlServer(Local) { BroadcastReplies = true };
        var warnings = new List<string>();
        using var cts = new CancellationTokenSource();
        var svc = new ReaderClockService(_ => { }, w => { lock (warnings) warnings.Add(w); }, cts.Token) { ControlPort = fake.Port, LocalAddresses = () => [] };
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        var first = await svc.MeasureOnceAsync(target, CancellationToken.None);
        Assert.True(first.Ok, first.Message);
        Assert.Null(svc.ForeignActivityOf(target));

        // Başka program aynı reader'ın kontrol portuna bağlanıp sürekli saat soruyor.
        using var stop = new CancellationTokenSource();
        var other = Task.Run(async () =>
        {
            await using var o = await IpicoControlClient.ConnectAsync("127.0.0.1", fake.Port, null, TimeSpan.FromSeconds(4), CancellationToken.None);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await o.GetDateAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
                }
                catch (TimeoutException)
                {
                    // test: diğer programın kendi sorunu
                }
                await Task.Delay(40);
            }
        });
        try
        {
            ReaderControlReport? second = null;
            await Until(() =>
            {
                second = svc.MeasureOnceAsync(target, CancellationToken.None).GetAwaiter().GetResult();
                return svc.ForeignActivityOf(target) is not null;
            }, "başka program kaydedildi", 15000);
            var activity = svc.ForeignActivityOf(target)!;
            Assert.True(activity.Replies >= 1);
            Assert.Contains("BAŞKA PROGRAM", activity.Text, StringComparison.Ordinal);
            Assert.Contains("iPicoWiz", activity.Text, StringComparison.Ordinal);
            lock (warnings) Assert.Contains(warnings, w => w.Contains("Revizyon 106: BAŞKA PROGRAM", StringComparison.Ordinal));
        }
        finally
        {
            stop.Cancel();
            await other;
            await svc.CloseControlSessionsAsync();
        }
        // Yalnızca help / getdate gönderildi (setdate / IP-X ayarı / başka komut yok).
        Assert.DoesNotContain(fake.Commands, c => c != "getdate" && c != "help" && c != "ab00000222");
        // Bir reader'ın kaydı diğerini etkilemez.
        Assert.Null(svc.ForeignActivityOf(new ClockTarget(2, "Reader 02", "127.0.0.2", null)));
    }

    [Fact]
    public void Kaynak_uyari_renk_kararina_karismaz()
    {
        string root = RepoRoot();
        string light = File.ReadAllText(Path.Combine(root, "src", "Timing.App", "EventRuntime.Revision54.cs"));
        int i = light.IndexOf("ForeignControlOf(reader) is { } foreign", StringComparison.Ordinal);
        Assert.True(i > 0);
        string line = light[i..light.IndexOf('\n', i)];
        Assert.Contains("L(true, clock.Verified,", line, StringComparison.Ordinal);   // renk = bağlı + saat kararı, uyarı rengi değiştirmez
        string agent = File.ReadAllText(Path.Combine(root, "src", "YBT.Agent.Core", "Readers", "AgentReaderManager.cs"));
        Assert.Contains("_clock.ForeignActivityOf(e.Target)?.Text", agent, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
