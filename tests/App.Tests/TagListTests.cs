using System.Text;
using Microsoft.Data.Sqlite;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

public class TagListInspectorTests
{
    private static TagListInspection Inspect(string text, Encoding? encoding = null) =>
        TagListInspector.Inspect((encoding ?? new UTF8Encoding(false)).GetBytes(text));

    [Fact]
    public void Satirlar_degistirilmeden_alinir_bastaki_sifirlar_ve_bosluklar_korunur()
    {
        var r = Inspect("000123\r\n  0045 \n0580017164f0\r00000\n");
        Assert.Equal(["000123", "  0045 ", "0580017164f0", "00000"], r.Lines);
        Assert.Equal(4, r.RecordCount);
        Assert.Empty(r.DuplicateLines);
        Assert.Empty(r.InvalidLines);
    }

    [Fact]
    public void Yinelenen_satirlar_satir_numarasiyla_bulunur_ve_sayima_dahildir()
    {
        var r = Inspect("A1\nB2\nA1\n\nB2\nA1\nC3");
        Assert.Equal(6, r.RecordCount);
        Assert.Equal(3, r.UniqueCount);
        Assert.Equal([(3, "A1"), (5, "B2"), (6, "A1")], r.DuplicateLines.Select(x => (x.LineNo, x.Text)));
        Assert.Equal(1, r.EmptyLines);
    }

    [Fact]
    public void Bastaki_sifir_farki_yineleme_sayilmaz()
    {
        // "0123" ile "123" farklı chip'lerdir; sayıya çevrilip birleştirilmez.
        var r = Inspect("0123\n123\n00123");
        Assert.Empty(r.DuplicateLines);
        Assert.Equal(3, r.UniqueCount);
    }

    [Fact]
    public void Okunamayan_ve_denetim_karakterli_satirlar_bildirilir_ama_atilmaz()
    {
        byte[] content = [.. Encoding.UTF8.GetBytes("IYI\n"), 0x41, 0x00, 0x42, 0x0A, .. Encoding.UTF8.GetBytes("SON")];
        var r = TagListInspector.Inspect(content);
        Assert.Equal(3, r.RecordCount);
        var bad = Assert.Single(r.InvalidLines);
        Assert.Equal(2, bad.LineNo);
    }

    [Fact]
    public void UTF8_BOM_ve_Turkce_kodlama_dogru_cozulur()
    {
        var bom = TagListInspector.Inspect([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Şükrü;0042")]);
        Assert.Equal("UTF-8 (BOM)", bom.Encoding);
        Assert.Equal("Şükrü;0042", Assert.Single(bom.Lines));

        // Windows-1254: 0xDE = Ş, 0xFC = ü (UTF-8 olarak geçersiz)
        var ansi = TagListInspector.Inspect([0xDE, 0xFC, 0x6B, 0x72, 0xFC, 0x3B, 0x30, 0x30, 0x34, 0x32]);
        Assert.Equal("Windows-1254", ansi.Encoding);
        Assert.Equal("Şükrü;0042", Assert.Single(ansi.Lines));
        Assert.Empty(ansi.InvalidLines);
    }

    [Fact]
    public void Ayni_icerik_ayni_ozet_degeri_verir()
    {
        Assert.Equal(Inspect("A\nB").Sha256, Inspect("A\nB").Sha256);
        Assert.NotEqual(Inspect("A\nB").Sha256, Inspect("A\nb").Sha256);
        Assert.Equal(64, Inspect("A").Sha256.Length);
    }
}

public class TagListStorageTests
{
    [Fact]
    public async Task Tag_List_yaris_dosyasina_bayt_bayt_saklanir_ozgun_dosya_degismez_ve_yarisla_iliskilendirilir()
    {
        using var dir = new TempDir();
        string source = dir.File("taglist.txt");
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("0001\r\n0002\r\n0001\r\n\r\n000000000003\r\n")];
        File.WriteAllBytes(source, original);
        var writeTime = File.GetLastWriteTimeUtc(source);
        string eventPath = dir.File("yaris.tcc");

        await using (var rt = EventRuntime.CreateNew(eventPath, "Maraton", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions()))
        {
            var (file, inspection) = rt.AttachTagList(source);
            Assert.Equal(4, inspection.RecordCount);
            Assert.Equal(3, inspection.UniqueCount);
            Assert.Equal((3, "0001"), Assert.Single(inspection.DuplicateLines));
            Assert.Equal(1, inspection.EmptyLines);
            Assert.Equal("taglist.txt", file.FileName);
            Assert.Equal(original.Length, file.SizeBytes);
        }

        // Özgün dosyaya dokunulmadı.
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Equal(writeTime, File.GetLastWriteTimeUtc(source));

        // Yarış yeniden açıldığında Tag List kaydı ve içeriği aynen orada.
        await using var again = EventRuntime.Open(eventPath, new AppLog(dir.File("log")), new RuntimeOptions());
        var stored = Assert.Single(again.Db.GetTagListFiles());
        Assert.Equal(original, again.Db.GetTagListContent(stored.Id));
        Assert.Equal(TagListInspector.Inspect(original).Sha256, stored.Sha256);
        Assert.Equal(source, stored.SourcePath);
    }

    [Fact]
    public void Saklanan_Tag_List_degistirilemez()
    {
        using var dir = new TempDir();
        string path = dir.File("y.tcc");
        using var db = EventDatabase.Create(path, "Y", DataClass.Real);
        var saved = db.SaveTagListFile(dir.File("t.txt"), [0x30, 0x31], "X");

        using var raw = new SqliteConnection($"Data Source={path};Pooling=False");
        raw.Open();
        using var cmd = raw.CreateCommand();
        cmd.CommandText = "UPDATE tag_list_files SET content = x'39';";
        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
        Assert.Equal([0x30, 0x31], db.GetTagListContent(saved.Id));
    }

    [Fact]
    public async Task Bos_ya_da_olmayan_dosya_reddedilir_ve_salt_okunur_modda_yuklenemez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("y.tcc"), "Y", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        File.WriteAllBytes(dir.File("bos.txt"), []);
        File.WriteAllText(dir.File("dolu.txt"), "0001");

        Assert.Throws<FileNotFoundException>(() => rt.AttachTagList(dir.File("yok.txt")));
        Assert.Throws<InvalidDataException>(() => rt.AttachTagList(dir.File("bos.txt")));
        rt.ReadOnly = true;
        Assert.Throws<InvalidOperationException>(() => rt.AttachTagList(dir.File("dolu.txt")));
        Assert.Empty(rt.Db.GetTagListFiles());
    }

    [Fact]
    public void Sema_2_dosyasi_acilirken_Tag_List_tablosu_eklenir()
    {
        using var dir = new TempDir();
        string path = dir.File("eski.tcc");
        using (EventDatabase.Create(path, "Eski", DataClass.Real))
        {
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                DROP TRIGGER tag_list_files_no_update; DROP TABLE tag_list_files;
                DROP INDEX ix_raw_reader;
                ALTER TABLE readers DROP COLUMN computer_name; ALTER TABLE readers DROP COLUMN computer_ip; ALTER TABLE readers DROP COLUMN race_id;
                UPDATE meta SET value='2' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }

        using var db = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), db.GetSetting("schema_version"));
        db.SaveTagListFile(dir.File("t.txt"), [0x41], "S");
        Assert.Single(db.GetTagListFiles());
    }
}
