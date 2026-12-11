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
    ];

    public static int Latest => All[^1].Version;
}
