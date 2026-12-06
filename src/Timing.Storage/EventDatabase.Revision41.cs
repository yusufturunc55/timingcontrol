namespace Timing.Storage;

/// <summary>
/// Revizyon 41: yarış kurulumundaki bilgisayar kaydı (ana makine / saha bilgisayarı). Reader kayıtları bilgisayara ADI ile bağlıdır
/// (<c>readers.computer_name</c>; Revizyon 02'den beri). <paramref name="Role"/>: 0 = ana makine, 1 = saha bilgisayarı.
/// <paramref name="PointId"/>: bilgisayarın bulunduğu ölçüm noktası (0 = belirtilmemiş).
/// </summary>
public sealed record ComputerRecord(int Id, string Name, string DeviceId, string Ip, int Role, int PointId);

/// <summary>
/// Revizyon 41: mesafeye ait kurulum bilgisi (mesafe kaydından AYRI tutulur; mesafe düzenleme ekranları bu bilgiyi bilmeden
/// mesafeyi yeniden yazsa da kaybolmaz). <paramref name="PlannedStart"/>: planlanan start saati — yalnızca bilgi; resmi start
/// (Gun Time) DEĞİLDİR, sonuç hesabına girmez. <paramref name="AwardBasis"/>: ödül sıralamasının dayanağı (0 = Gun, 1 = Mat).
/// </summary>
public sealed record RaceSetupRecord(int RaceId, DateTime? PlannedStart, int AwardBasis);

public sealed partial class EventDatabase
{
    /// <summary>Revizyon 41 (şema 15): bilgisayarlar ve mesafe kurulum bilgisi. Yalnızca tablo eklenir; mevcut kayıtlar değişmez.</summary>
    private const string Revision41Schema = """
        CREATE TABLE IF NOT EXISTS computers (
          id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, device_id TEXT NOT NULL DEFAULT '', ip TEXT NOT NULL DEFAULT '',
          role INTEGER NOT NULL DEFAULT 1, point_id INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS race_setup (
          race_id INTEGER PRIMARY KEY, planned_start_ticks INTEGER, award_basis INTEGER NOT NULL DEFAULT 0);
        """;

    // ---------------- bilgisayarlar ----------------

    public List<ComputerRecord> GetComputers()
    {
        var list = new List<ComputerRecord>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, name, device_id, ip, role, point_id FROM computers ORDER BY role, id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ComputerRecord(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5)));
            }
        }
        return list;
    }

    /// <summary>Bilgisayarı yazar (Id 0 = yeni). Ad boş olamaz.</summary>
    public ComputerRecord SaveComputer(ComputerRecord computer)
    {
        if (computer.Name.Trim().Length == 0) throw new ArgumentException("Bilgisayar adı boş olamaz.");
        lock (_gate)
        {
            if (computer.Id == 0)
            {
                using var cmd = Cmd("INSERT INTO computers (name, device_id, ip, role, point_id) VALUES ($a,$b,$c,$d,$e); SELECT last_insert_rowid();",
                    computer.Name.Trim(), computer.DeviceId.Trim(), computer.Ip.Trim(), computer.Role, computer.PointId);
                return computer with { Id = (int)(long)cmd.ExecuteScalar()!, Name = computer.Name.Trim(), DeviceId = computer.DeviceId.Trim(), Ip = computer.Ip.Trim() };
            }
            Exec("UPDATE computers SET name=$b, device_id=$c, ip=$d, role=$e, point_id=$f WHERE id=$a;",
                computer.Id, computer.Name.Trim(), computer.DeviceId.Trim(), computer.Ip.Trim(), computer.Role, computer.PointId);
            return computer with { Name = computer.Name.Trim(), DeviceId = computer.DeviceId.Trim(), Ip = computer.Ip.Trim() };
        }
    }

    /// <summary>Bilgisayar kaydını kaldırır (reader kayıtlarına dokunmaz; reader'ı olan bilgisayarın silinmesini çağıran engeller).</summary>
    public void DeleteComputer(int id) => Exec("DELETE FROM computers WHERE id=$a;", id);

    // ---------------- mesafe kurulum bilgisi ----------------

    public List<RaceSetupRecord> GetRaceSetups()
    {
        var list = new List<RaceSetupRecord>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT race_id, planned_start_ticks, award_basis FROM race_setup ORDER BY race_id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new RaceSetupRecord(r.GetInt32(0), r.IsDBNull(1) ? null : new DateTime(r.GetInt64(1)), r.GetInt32(2)));
            }
        }
        return list;
    }

    public void SaveRaceSetup(RaceSetupRecord setup)
    {
        if (setup.AwardBasis is < 0 or > 1) throw new ArgumentException("Ödül sıralama dayanağı Gun ya da Mat olmalı.");
        Exec("""
            INSERT INTO race_setup (race_id, planned_start_ticks, award_basis) VALUES ($a,$b,$c)
            ON CONFLICT(race_id) DO UPDATE SET planned_start_ticks=$b, award_basis=$c;
            """, setup.RaceId, setup.PlannedStart?.Ticks, setup.AwardBasis);
    }
}
