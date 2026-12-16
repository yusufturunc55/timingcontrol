using System.Security.Cryptography;
using System.Text;

namespace Ybt.Server.Database;

/// <summary>Revizyon 58: tek bir veritabanı migration'ı (sürüm, ad, SQL). Uygulanmış migration'ın SQL'i DEĞİŞTİRİLMEZ (checksum denetlenir).</summary>
public sealed record Migration(int Version, string Name, string Sql)
{
    /// <summary>SQL metninin SHA-256 özeti (satır sonu farkı özeti değiştirmez).</summary>
    public string Checksum { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.Replace("\r\n", "\n", StringComparison.Ordinal))));
}

/// <summary>
/// Revizyon 58: sürümlendirilmiş migration listesi (mevcut <c>ybt</c> veritabanında, <c>public</c> şemasında <c>ybt_</c> önekli tablolar).
/// Kurallar (testle denetlenir):
/// <list type="bullet">
/// <item>Migration'lar YALNIZCA ekler: <c>DROP</c>, <c>TRUNCATE</c>, <c>DELETE</c>, <c>ALTER ... DROP</c> içermez; veritabanı silinmez / yeniden oluşturulmaz.</item>
/// <item>Uygulanmış bir migration'ın metni değiştirilmez; değişiklik YENİ sürümle eklenir.</item>
/// <item>Sürümler 1'den başlar, ardışıktır.</item>
/// </list>
/// Uygulama kaydı <see cref="HistoryTable"/> tablosunda (sürüm, ad, checksum, zaman, program sürümü).
/// </summary>
public static class Migrations
{
    public const string HistoryTable = "ybt_schema_migrations";

    /// <summary>Migration'lar sırasında başka bir sunucu sürecinin aynı anda uygulamasını önleyen PostgreSQL danışma kilidi numarası.</summary>
    public const long AdvisoryLock = 5_801_158;

    public const string CreateHistorySql = $"""
        CREATE TABLE IF NOT EXISTS {HistoryTable} (
            version      integer PRIMARY KEY,
            name         text NOT NULL,
            checksum     text NOT NULL,
            applied_utc  timestamptz NOT NULL,
            app_version  text NOT NULL
        );
        """;

    public static IReadOnlyList<Migration> All { get; } =
    [
        new(1, "Web Admin: kullanicilar, oturumlar, islem kayitlari", """
            CREATE TABLE ybt_users (
                id                    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                user_name             text NOT NULL,
                display_name          text NOT NULL DEFAULT '',
                role                  text NOT NULL CHECK (role IN ('admin', 'viewer')),
                password_hash         text NOT NULL,
                enabled               boolean NOT NULL DEFAULT true,
                failed_logins         integer NOT NULL DEFAULT 0,
                locked_until_utc      timestamptz NULL,
                must_change_password  boolean NOT NULL DEFAULT false,
                created_utc           timestamptz NOT NULL,
                created_by            text NOT NULL,
                last_login_utc        timestamptz NULL,
                password_changed_utc  timestamptz NOT NULL
            );
            CREATE UNIQUE INDEX ybt_users_name_uq ON ybt_users (lower(user_name));

            CREATE TABLE ybt_sessions (
                token_hash     text PRIMARY KEY,
                user_id        bigint NOT NULL REFERENCES ybt_users (id),
                created_utc    timestamptz NOT NULL,
                last_seen_utc  timestamptz NOT NULL,
                expires_utc    timestamptz NOT NULL,
                revoked_utc    timestamptz NULL,
                client_ip      text NOT NULL DEFAULT '',
                user_agent     text NOT NULL DEFAULT ''
            );
            CREATE INDEX ybt_sessions_user_ix ON ybt_sessions (user_id);

            CREATE TABLE ybt_audit_log (
                id         bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                at_utc     timestamptz NOT NULL,
                user_name  text NOT NULL,
                action     text NOT NULL,
                target     text NOT NULL DEFAULT '',
                detail     text NOT NULL DEFAULT '',
                client_ip  text NOT NULL DEFAULT '',
                success    boolean NOT NULL
            );
            CREATE INDEX ybt_audit_log_at_ix ON ybt_audit_log (at_utc DESC);

            CREATE TABLE ybt_meta (
                key    text PRIMARY KEY,
                value  text NOT NULL
            );
            """),

        new(2, "Merkezi cihaz envanteri: PC01-PC20, Reader01-Reader20", """
            CREATE TABLE ybt_computers (
                id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                name              text NOT NULL,
                device_uid        text NOT NULL,
                address           text NOT NULL DEFAULT '',
                description       text NOT NULL DEFAULT '',
                enabled           boolean NOT NULL DEFAULT true,
                connection_state  text NOT NULL DEFAULT 'unknown',
                last_seen_utc     timestamptz NULL,
                row_version       integer NOT NULL DEFAULT 1,
                created_utc       timestamptz NOT NULL DEFAULT now(),
                updated_utc       timestamptz NOT NULL DEFAULT now()
            );
            CREATE UNIQUE INDEX ybt_computers_name_uq ON ybt_computers (lower(name));
            CREATE UNIQUE INDEX ybt_computers_uid_uq ON ybt_computers (device_uid);

            CREATE TABLE ybt_readers (
                id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                name               text NOT NULL,
                device_uid         text NOT NULL,
                ip                 text NOT NULL DEFAULT '',
                tcp_port           integer NULL CHECK (tcp_port BETWEEN 1 AND 65535),
                computer_id        bigint NULL REFERENCES ybt_computers (id),
                connection_method  text NOT NULL DEFAULT 'unset'
                                   CHECK (connection_method IN ('unset', 'direct_ethernet', 'field_computer', 'sim_vpn')),
                connection_state   text NOT NULL DEFAULT 'unknown',
                clock_sync         text NOT NULL DEFAULT 'unknown',
                last_seen_utc      timestamptz NULL,
                description        text NOT NULL DEFAULT '',
                enabled            boolean NOT NULL DEFAULT true,
                row_version        integer NOT NULL DEFAULT 1,
                created_utc        timestamptz NOT NULL DEFAULT now(),
                updated_utc        timestamptz NOT NULL DEFAULT now()
            );
            CREATE UNIQUE INDEX ybt_readers_name_uq ON ybt_readers (lower(name));
            CREATE UNIQUE INDEX ybt_readers_uid_uq ON ybt_readers (device_uid);
            CREATE INDEX ybt_readers_computer_ix ON ybt_readers (computer_id);

            -- Baslangic kayit alanlari: adresler BOS (sahte IP / port uretilmez), baglanti yontemi tanimlanmadi.
            INSERT INTO ybt_computers (name, device_uid)
            SELECT 'PC' || lpad(g::text, 2, '0'), uuid_in(md5(random()::text || clock_timestamp()::text || 'pc' || g::text)::cstring)::text
            FROM generate_series(1, 20) AS g;
            INSERT INTO ybt_readers (name, device_uid)
            SELECT 'Reader' || lpad(g::text, 2, '0'), uuid_in(md5(random()::text || clock_timestamp()::text || 'rd' || g::text)::cstring)::text
            FROM generate_series(1, 20) AS g;
            INSERT INTO ybt_meta (key, value) VALUES ('inventory_revision', '1') ON CONFLICT (key) DO NOTHING;
            """),

        new(3, "YBT entegrasyon anahtarlari", """
            CREATE TABLE ybt_api_keys (
                id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                name           text NOT NULL,
                prefix         text NOT NULL,
                key_hash       text NOT NULL,
                scope          text NOT NULL,
                created_utc    timestamptz NOT NULL,
                created_by     text NOT NULL,
                last_used_utc  timestamptz NULL,
                revoked_utc    timestamptz NULL
            );
            CREATE UNIQUE INDEX ybt_api_keys_hash_uq ON ybt_api_keys (key_hash);
            """),

        new(4, "Guvenli cihaz eslestirme ve heartbeat", """
            -- Tek kullanimlik eslestirme kodlari: kodun kendisi DEGIL, PBKDF2 ozeti saklanir. Kod yalnizca kendi bilgisayar kaydi icin gecerlidir.
            -- Hic baglanmamis bilgisayar silinirken kullanilmamis kodlari uygulama tarafindan ayni islemde kaldirilir.
            CREATE TABLE ybt_pairing_codes (
                id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                computer_id  bigint NOT NULL REFERENCES ybt_computers (id),
                code_hash    text NOT NULL,
                created_utc  timestamptz NOT NULL,
                expires_utc  timestamptz NOT NULL,
                used_utc     timestamptz NULL,
                revoked_utc  timestamptz NULL,
                created_by   text NOT NULL
            );
            CREATE INDEX ybt_pairing_codes_computer_ix ON ybt_pairing_codes (computer_id);

            -- Cihaz kimlik bilgileri: anahtarin yalnizca SHA-256 ozeti. Bilgisayar ve Agent basina en cok bir etkin kayit. IP adresi kimlik DEGILDIR.
            CREATE TABLE ybt_device_credentials (
                id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                computer_id         bigint NOT NULL REFERENCES ybt_computers (id),
                agent_id            text NOT NULL,
                key_prefix          text NOT NULL,
                key_hash            text NOT NULL,
                created_utc         timestamptz NOT NULL,
                revoked_utc         timestamptz NULL,
                last_heartbeat_utc  timestamptz NULL,
                machine_name        text NOT NULL DEFAULT '',
                local_ips           text NOT NULL DEFAULT '',
                agent_version       text NOT NULL DEFAULT '',
                os_version          text NOT NULL DEFAULT '',
                last_ip             text NOT NULL DEFAULT ''
            );
            CREATE UNIQUE INDEX ybt_device_credentials_hash_uq ON ybt_device_credentials (key_hash);
            CREATE UNIQUE INDEX ybt_device_credentials_computer_uq ON ybt_device_credentials (computer_id) WHERE revoked_utc IS NULL;
            CREATE UNIQUE INDEX ybt_device_credentials_agent_uq ON ybt_device_credentials (agent_id) WHERE revoked_utc IS NULL;
            """),

        new(5, "Merkezi yarislar, gorev atamalari ve reader durumu", """
            -- Yaris tanimi (mesafeler / kontrol noktalari) JSON metni; race_uid YBT'nin urettigi kalici kimliktir.
            CREATE TABLE ybt_races (
                id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                race_uid       text NOT NULL,
                name           text NOT NULL,
                race_date      text NOT NULL DEFAULT '',
                organization   text NOT NULL DEFAULT '',
                state          text NOT NULL DEFAULT 'stored' CHECK (state IN ('stored', 'active', 'running', 'finished')),
                definition     text NOT NULL,
                row_version    integer NOT NULL DEFAULT 1,
                uploaded_utc   timestamptz NOT NULL,
                uploaded_by    text NOT NULL,
                activated_utc  timestamptz NULL,
                started_utc    timestamptz NULL,
                finished_utc   timestamptz NULL
            );
            CREATE UNIQUE INDEX ybt_races_uid_uq ON ybt_races (race_uid);

            CREATE TABLE ybt_race_assignments (
                id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                race_id      bigint NOT NULL REFERENCES ybt_races (id),
                point_uid    text NOT NULL,
                computer_id  bigint NOT NULL REFERENCES ybt_computers (id),
                created_utc  timestamptz NOT NULL,
                created_by   text NOT NULL
            );
            CREATE UNIQUE INDEX ybt_race_assignments_uq ON ybt_race_assignments (race_id, point_uid, computer_id);

            -- Reader basina SON bildirilen durum (gecmis degil). computer_id NULL = YBT.exe (ana makineye dogrudan bagli reader).
            CREATE TABLE ybt_reader_status (
                reader_id       bigint PRIMARY KEY,
                computer_id     bigint NULL,
                reported_utc    timestamptz NOT NULL,
                connected       boolean NOT NULL,
                clock_verified  boolean NOT NULL,
                offset_ms       double precision NULL,
                drift_ms        double precision NULL,
                uncertainty_ms  double precision NULL,
                measured_utc    timestamptz NULL,
                detail          text NOT NULL DEFAULT ''
            );
            """),

        new(6, "Yaris yayimlama: yapilandirma revizyonu ve gorev alindi onayi", """
            -- Yarisin yapilandirma revizyonu ve ozeti (yalnizca icerik degisince artar).
            CREATE TABLE ybt_race_configs (
                race_id          bigint PRIMARY KEY REFERENCES ybt_races (id),
                config_revision  integer NOT NULL,
                config_hash      text NOT NULL,
                published_utc    timestamptz NULL
            );

            -- Saha bilgisayarinin (Agent) yerel diske kaydettigini onayladigi SON gorev. credential_id: yeniden eslestirmede eski onay gecersizdir.
            CREATE TABLE ybt_task_receipts (
                computer_id    bigint PRIMARY KEY,
                credential_id  bigint NOT NULL,
                race_uid       text NOT NULL,
                revision       integer NOT NULL,
                received_utc   timestamptz NOT NULL
            );
            """),

        new(7, "Web sonuclari: sayisal yaris kimligi ve merkezi sonuc veritabani", """
            -- Sayisal web yaris kimligi 1001'den baslar; dizi geri sarilmaz, silinen kaydin numarasi baska yarisa verilmez.
            CREATE SEQUENCE ybt_web_race_id_seq START WITH 1001 MINVALUE 1001 NO CYCLE;

            -- Yaris basina tek web kaydi (dahili ybt_races.id ile eslesir; dahili kimlikler degismez).
            CREATE TABLE ybt_web_races (
                web_id            bigint PRIMARY KEY DEFAULT nextval('ybt_web_race_id_seq'),
                race_id           bigint NOT NULL REFERENCES ybt_races (id),
                publication       text NOT NULL DEFAULT 'hidden' CHECK (publication IN ('hidden', 'provisional', 'final')),
                results_revision  bigint NOT NULL DEFAULT 0,
                athletes          integer NOT NULL DEFAULT 0,
                started           integer NOT NULL DEFAULT 0,
                finished          integer NOT NULL DEFAULT 0,
                created_utc       timestamptz NOT NULL,
                updated_utc       timestamptz NOT NULL,
                results_utc       timestamptz NULL,
                published_utc     timestamptz NULL
            );
            CREATE UNIQUE INDEX ybt_web_races_race_uq ON ybt_web_races (race_id);

            CREATE TABLE ybt_web_distances (
                race_id         bigint NOT NULL REFERENCES ybt_races (id),
                distance_uid    text NOT NULL,
                seq             integer NOT NULL,
                name            text NOT NULL,
                meters          double precision NOT NULL,
                official_start  text NULL,
                PRIMARY KEY (race_id, distance_uid)
            );

            CREATE TABLE ybt_web_points (
                race_id       bigint NOT NULL REFERENCES ybt_races (id),
                distance_uid  text NOT NULL,
                seq           integer NOT NULL,
                point_uid     text NOT NULL,
                name          text NOT NULL,
                role          text NOT NULL,
                meters        double precision NOT NULL,
                PRIMARY KEY (race_id, distance_uid, seq)
            );

            -- city / town yalnizca yetkili sorgularda; herkese acik sayfada yayinlanmaz. Telefon / e-posta / dogum tarihi / chip SAKLANMAZ.
            CREATE TABLE ybt_web_athletes (
                race_id        bigint NOT NULL REFERENCES ybt_races (id),
                athlete_key    text NOT NULL,
                seq_no         text NOT NULL DEFAULT '',
                bib            text NOT NULL,
                first_name     text NOT NULL DEFAULT '',
                middle_name    text NOT NULL DEFAULT '',
                last_name      text NOT NULL DEFAULT '',
                gender         text NOT NULL DEFAULT '',
                distance_uid   text NOT NULL DEFAULT '',
                club           text NOT NULL DEFAULT '',
                category       text NOT NULL DEFAULT '',
                country        text NOT NULL DEFAULT '',
                city           text NOT NULL DEFAULT '',
                town           text NOT NULL DEFAULT '',
                status         text NOT NULL,
                gun_ms         bigint NULL,
                mat_ms         bigint NULL,
                finish_source  text NOT NULL DEFAULT '',
                rank_overall   integer NULL,
                rank_gender    integer NULL,
                rank_category  integer NULL,
                verification   text NOT NULL DEFAULT '',
                PRIMARY KEY (race_id, athlete_key)
            );

            -- Ara gecis dereceleri (resmi starttan, Gun Time referansi) ve kaynagi (chip / manual / recalculated / estimated).
            CREATE TABLE ybt_web_splits (
                race_id      bigint NOT NULL REFERENCES ybt_races (id),
                athlete_key  text NOT NULL,
                seq          integer NOT NULL,
                point_uid    text NOT NULL,
                gun_ms       bigint NULL,
                source       text NOT NULL DEFAULT '',
                PRIMARY KEY (race_id, athlete_key, seq)
            );
            """),
        new(8, "Saha chip okumalari: Agent ham okumalarinin merkezi kopyasi", """
            -- Revizyon 92: Agent'in reader'dan aldigi ham chip okumalarinin merkezi kopyasi. YALNIZCA eklenir; ayni reader + ayni ham satir
            -- tek kayittir (Agent yeniden gonderse de mukerrer olusmaz). Reader'in urettigi ham satir ve zaman degistirilmeden saklanir.
            CREATE TABLE ybt_chip_reads (
                seq            bigserial PRIMARY KEY,
                computer_id    bigint NOT NULL REFERENCES ybt_computers (id),
                agent_read_id  bigint NOT NULL,
                race_uid       text NOT NULL,
                point_uid      text NOT NULL DEFAULT '',
                reader_uid     text NOT NULL,
                chip           text NOT NULL,
                reader_time    text NOT NULL,
                raw_line       text NOT NULL,
                received_utc   timestamptz NOT NULL,
                stored_utc     timestamptz NOT NULL,
                UNIQUE (reader_uid, raw_line)
            );
            CREATE INDEX ix_ybt_chip_reads_race ON ybt_chip_reads (race_uid, seq);
            """),
        new(9, "Canli veriler: saha aktarim sayaclari ve YBT canli sporcu / gecis anlik goruntusu", """
            -- Revizyon 96: Agent'in heartbeat ile bildirdigi SON yerel aktarim sayaclari (bilgisayar basina tek satir; gecmis degil).
            -- Cevrimdisi bilgisayarin satiri silinmez ama "son bilinen" olarak gosterilir (guncel toplama katilmaz).
            CREATE TABLE ybt_device_transfer (
                computer_id        bigint PRIMARY KEY REFERENCES ybt_computers (id),
                credential_id      bigint NOT NULL,
                reported_utc       timestamptz NOT NULL,
                race_uid           text NOT NULL DEFAULT '',
                attempt            text NOT NULL DEFAULT '',
                local_total        bigint NOT NULL,
                sent               bigint NOT NULL,
                pending            bigint NOT NULL,
                rejected           bigint NOT NULL,
                last_read_utc      timestamptz NULL,
                last_transfer_utc  timestamptz NULL,
                message            text NOT NULL DEFAULT ''
            );

            -- Revizyon 96: YBT.exe'nin gonderdigi canli anlik goruntu (sporcu + chip eslesmesi + resmi gecisler). Yalnizca yetkili Web Admin
            -- okur; herkese acik sayfaya GIRMEZ. Eski revizyon yeniyi ezmez.
            CREATE TABLE ybt_live_snapshots (
                race_id       bigint PRIMARY KEY REFERENCES ybt_races (id),
                revision      bigint NOT NULL,
                received_utc  timestamptz NOT NULL,
                content       text NOT NULL
            );

            CREATE INDEX ix_ybt_chip_reads_race_time ON ybt_chip_reads (race_uid, received_utc);
            """),
        new(10, "Uzaktan yonetim: cihaz komutlari ve saha bilgisayari saglik bildirimi", """
            -- Revizyon 96 (2. asama): Web Admin'den saha Agent'ina gonderilen YALNIZCA onceden tanimli YBT komutlari (serbest komut / betik YOK).
            -- Komut mevcut guvenli heartbeat baglantisiyla teslim edilir; Agent "alindi / uygulaniyor / sonuc" bildirir. Kayitlar silinmez.
            CREATE TABLE ybt_device_commands (
                id             bigserial PRIMARY KEY,
                uid            text NOT NULL UNIQUE,
                request_id     text NOT NULL DEFAULT '',
                computer_id    bigint NOT NULL REFERENCES ybt_computers (id),
                reader_uid     text NOT NULL DEFAULT '',
                command        text NOT NULL,
                args           text NOT NULL DEFAULT '{}',
                state          text NOT NULL,
                created_utc    timestamptz NOT NULL,
                created_by     text NOT NULL,
                client_ip      text NOT NULL DEFAULT '',
                expires_utc    timestamptz NOT NULL,
                delivered_utc  timestamptz NULL,
                started_utc    timestamptz NULL,
                completed_utc  timestamptz NULL,
                message        text NOT NULL DEFAULT '',
                result         text NOT NULL DEFAULT '',
                race_state     text NOT NULL DEFAULT '',
                confirmed      boolean NOT NULL DEFAULT false
            );
            CREATE INDEX ix_ybt_device_commands_pc ON ybt_device_commands (computer_id, id);
            CREATE INDEX ix_ybt_device_commands_state ON ybt_device_commands (state);
            CREATE UNIQUE INDEX ux_ybt_device_commands_request ON ybt_device_commands (request_id) WHERE request_id <> '';

            -- Agent'in heartbeat ile bildirdigi SON saglik bilgisi (isletim sistemi, CPU, RAM, disk, surumler, Client durumu). Bilgisayar basina tek satir.
            CREATE TABLE ybt_device_health (
                computer_id   bigint PRIMARY KEY REFERENCES ybt_computers (id),
                reported_utc  timestamptz NOT NULL,
                content       text NOT NULL
            );
            """),
        new(11, "Reader cift port: ham chip veri portu ve IPICO kontrol (saat) portu ayri alanlarda", """
            -- Revizyon 98: ybt_readers.tcp_port Revizyon 92'den beri HAM CHIP VERI portudur ve DEGISMEZ (ozel degerler korunur, bos = IPICO 10000).
            -- IPICO kontrol portu (saat okuma / NTP esitleme / cihaz komutlari) ayri tabloda (eski tablonun yapisi degismez). Satiri olmayan reader =
            -- IPICO belgelenmis kontrol portu 9999 (mevcut reader'lar bu degerle tasinmis sayilir; Agent'in varsayilaniyla ayni).
            CREATE TABLE ybt_reader_ports (
                reader_id     bigint PRIMARY KEY REFERENCES ybt_readers (id),
                control_port  integer NOT NULL CHECK (control_port BETWEEN 1 AND 65535),
                updated_utc   timestamptz NOT NULL
            );
            """),
        new(12, "Gecen sporcu: yarisin chip listesi (sporcu anahtari + mesafe + chip) ve saha bilgisayarinin yerel sayimi", """
            -- Revizyon 103: YBT.exe'nin yarisi yayimlarken gonderdigi chip listesi. Sporcu anahtari YBT'nin ic kimligidir; ad / telefon / e-posta /
            -- dogum tarihi YAZILMAZ. Saha Agent'i bu listeyle kendi yerel okumalarindan "gecen sporcu" sayar (internet kesilse de). Yaris basina tek satir.
            CREATE TABLE ybt_race_chip_maps (
                race_id       bigint PRIMARY KEY REFERENCES ybt_races (id),
                hash          text NOT NULL,
                athletes      integer NOT NULL,
                updated_utc   timestamptz NOT NULL,
                content       text NOT NULL
            );

            -- Revizyon 103: Agent'in heartbeat ile bildirdigi SON yerel gecen sporcu sayimi (bilgisayar basina tek satir; yalnizca gosterim).
            CREATE TABLE ybt_device_passed (
                computer_id   bigint PRIMARY KEY REFERENCES ybt_computers (id),
                reported_utc  timestamptz NOT NULL,
                race_uid      text NOT NULL DEFAULT '',
                attempt       text NOT NULL DEFAULT '',
                total         integer NULL,
                content       text NOT NULL
            );
            """),
    ];

    public static int Latest => All[^1].Version;
}
