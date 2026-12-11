using System.Net;
using System.Net.Sockets;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 55: cihazların hangi ekranda gösterildiği (yalnızca gösterim; kayıt, bağlantı, parkur ve sonuç hesabı değişmez).
/// Ortak Start / Finish "Start / Finish" adıyla ve motor parkurunda gerçekten iki görevde; sonuç ekranı kartlarında yalnızca ana makineye doğrudan bağlı
/// reader'lar; Reader Yönetimi bütün cihazları gösterir; mesafe ve nokta ışıkları ortak kuraldan (bağlı ama saat doğrulanmamış = turuncu).
/// Reader adresleri belgeleme aralığından (192.0.2.x); bağlantı testi yerel TCP dinleyicisine (gerçek IPICO yok).
/// </summary>
public class Revizyon55GosterimTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static EventRuntime NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R55 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R55 Test", Gun.Date, "Test");
        return rt;
    }

    private static Race Shared(EventRuntime rt, string name, double metres, int order)
    {
        var race = rt.SaveRace(new Race(0, name, 0, metres, order, null, 600));
        return rt.SetSharedStartFinish(race.Id, true);
    }

    [Fact]
    public async Task Ortak_start_finish_reader_yonetiminde_tek_satir_start_finish_ve_motorda_iki_gorev()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        Race[] races = [Shared(rt, "5K", 5000, 1), Shared(rt, "10K", 10000, 2), Shared(rt, "21K", 21000, 3)];
        int main = rt.MainFinish!.Id;
        var reader = rt.AddDirectReader("192.0.2.60", 10000, main, connect: false).Reader;

        // Gösterim adı motorun parkur yuvalarından doğrulanır: her mesafede aynı nokta hem Start hem Finish.
        foreach (var r in races)
        {
            var slots = rt.Engine.GetCourseSlots(r.Id);
            Assert.Equal(main, slots.Single(s => s.Role == PointKind.Start).Point.Id);
            Assert.Equal(main, slots.Single(s => s.Role == PointKind.Finish).Point.Id);
        }
        Assert.Equal(races.Select(r => r.Id).Order(), rt.StartFinishRacesAt(main).Select(r => r.Id).Order());

        var group = Assert.Single(rt.GetReaderGroups());
        Assert.Equal(EventRuntime.StartFinishLabel, group.Name);
        Assert.Equal(EventRuntime.StartFinishLabel, rt.PointRoleName(group.Point!));
        Assert.Equal(["5K", "10K", "21K"], rt.RacesUsingPoint(main));
        // Tek fiziksel reader kaydı (Start ve Finish için ayrı kayıt yok), noktanın kendi adı değişmedi.
        Assert.Single(rt.Readers);
        Assert.Equal(main, reader.Config.PointId);
        Assert.Equal("Finish", rt.Engine.Points.Single(p => p.Id == main).Name);
        Assert.True(rt.IsMainMachineDevice(reader.Config));
        Assert.Equal(EventRuntime.MainMachineName, rt.ComputerDisplayName(reader.Config));
    }

    [Fact]
    public async Task Ayri_start_ve_finishte_ad_degismez_karisik_kullanimda_start_finish()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        int main = rt.MainFinish!.Id;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        var separate = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(separate.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main, "Finish", PointKind.Finish, 10000)]);
        rt.AddDirectReader("192.0.2.61", 10000, main, connect: false);

        Assert.False(rt.IsStartFinishPoint(main));
        Assert.False(rt.IsStartFinishPoint(start.Id));
        Assert.Equal("Finish", Assert.Single(rt.GetReaderGroups()).Name);

        // Aynı Finish'i ortak halı olarak kullanan ikinci mesafe → nokta Start / Finish; ayrı Start'lı mesafe de "Atanan yarış"ta.
        var shared = Shared(rt, "5K", 5000, 2);
        Assert.Equal([shared.Id], rt.StartFinishRacesAt(main).Select(r => r.Id));
        Assert.Equal(EventRuntime.StartFinishLabel, Assert.Single(rt.GetReaderGroups()).Name);
        Assert.Equal(["10K", "5K"], rt.RacesUsingPoint(main));
        // Ayrı Start parkuru değişmedi.
        Assert.Equal(start.Id, rt.Engine.GetCourseSlots(separate.Id).Single(s => s.Role == PointKind.Start).Point.Id);
    }

    [Fact]
    public async Task Sonuc_karti_yalnizca_ana_makine_reader_lari_reader_yonetimi_hepsini_gosterir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = Shared(rt, "21K", 21000, 1);
        int main = rt.MainFinish!.Id;
        var tp = rt.SavePoint(new TimingPoint(0, "KM10", PointKind.Checkpoint, 2, 0));
        var remoteTp = rt.SavePoint(new TimingPoint(0, "KM15", PointKind.Checkpoint, 3, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 10000), new CourseEditItem(remoteTp.Id, remoteTp.Name, PointKind.Checkpoint, 15000),
                                new CourseEditItem(main, "Finish", PointKind.Finish, 21000)]);

        // Ana makinede bir noktada iki fiziksel reader + ana makineye kablolu TP reader'ı; saha bilgisayarına bağlı TP reader'ı.
        var m1 = rt.AddDirectReader("192.0.2.70", 10001, main, connect: false).Reader;
        var m2 = rt.AddDirectReader("192.0.2.71", 10002, main, connect: false).Reader;
        var mTp = rt.AddDirectReader("192.0.2.72", 10003, tp.Id, connect: false).Reader;
        var pc = rt.AddComputerAtPoint("KM15-PC", "192.0.2.30", ComputerRole.Field, remoteTp.Id);
        var field = rt.AddReaderAt(pc.Id, remoteTp.Id, "KM15 R01", "192.0.2.110", 10004);

        Assert.True(rt.IsMainMachineDevice(mTp.Config));
        Assert.False(rt.IsMainMachineDevice(field.Config));
        Assert.Equal("KM15-PC", rt.ComputerDisplayName(field.Config));
        var cards = rt.CardReaders().Select(r => r.Config.Id).ToList();
        Assert.Equal(new[] { m1.Config.Id, m2.Config.Id, mTp.Config.Id }.Order(), cards.Order());   // her fiziksel cihaz ayrı kart

        // Reader Yönetimi: dört reader de tam bir satırda; kart dışı kalan saha reader'ı silinmedi / pasif değil.
        var groups = rt.GetReaderGroups();
        Assert.All(rt.Readers, r => Assert.Single(groups, g => g.Members.Contains(r)));
        Assert.Contains(groups, g => g.Members.Contains(field) && g.Point!.Id == remoteTp.Id);
        Assert.True(field.Config.Enabled);
        Assert.Equal(4, rt.Readers.Count);
    }

    [Fact]
    public async Task Uzak_finish_reader_i_ana_makine_sayilmaz_kart_olmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        int main = rt.MainFinish!.Id;
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(main, "Finish", PointKind.Finish, 10000)]);
        // Finish noktası sahadaki bilgisayara bağlı (ana makine yarış merkezinde).
        var pc = rt.AddComputerAtPoint("FINISH-PC", "192.0.2.31", ComputerRole.Field, main);
        var remote = rt.AddReaderAt(pc.Id, main, "Finish R01", "192.0.2.120", 10000);

        Assert.True(rt.IsMainMachineReader(remote.Config));          // nokta ana Finish (sonuç kuralı değişmedi)
        Assert.False(rt.IsMainMachineDevice(remote.Config));          // ama cihaz saha bilgisayarında
        Assert.Equal("FINISH-PC", rt.ComputerDisplayName(remote.Config));
        Assert.Empty(rt.CardReaders());
        Assert.Contains(rt.GetReaderGroups(), g => g.Members.Contains(remote));
    }

    [Fact]
    public async Task Mesafe_ve_nokta_isigi_ortak_kural_bagli_ama_saat_dogrulanmamis_kirmizi()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = Shared(rt, "10K", 10000, 1);
        int main = rt.MainFinish!.Id;
        var tp = rt.SavePoint(new TimingPoint(0, "KM5", PointKind.Checkpoint, 2, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 5000), new CourseEditItem(main, "Finish", PointKind.Finish, 10000)]);
        Assert.Equal(ReaderLightColor.Black, rt.GetPointLight(tp.Id).Color);        // cihaz yok = bağlantı yok
        Assert.Equal(RaceLinkState.NoReaders, rt.GetRaceLinkStatus(race.Id).State);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var reader = rt.AddDirectReader("127.0.0.1", port, main).Reader;
            using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var until = DateTime.UtcNow.AddSeconds(10);
            while (reader.State != ConnectionState.Connected && DateTime.UtcNow < until) await Task.Delay(25);
            Assert.Equal(ConnectionState.Connected, reader.State);

            // Bağlı ama referans saat yok → yeşil DEĞİL: nokta kırmızı, mesafe "saat doğrulanmadı".
            Assert.Equal(ReaderLightColor.Red, rt.GetPointLight(main).Color);
            Assert.Equal(rt.GetReaderLight(reader).Color, rt.GetPointLight(main).Color);
            Assert.Equal(RaceLinkState.ClockUnverified, rt.GetRaceLinkStatus(race.Id).State);

            await rt.DisconnectAsync(reader.Config.Id);
            Assert.Equal(ReaderLightColor.Black, rt.GetPointLight(main).Color);
            Assert.Equal(RaceLinkState.Offline, rt.GetRaceLinkStatus(race.Id).State);
        }
        finally
        {
            listener.Stop();
        }
    }
}
