namespace ClubN1MM.Server.Data;

/// <summary>
/// 表结构（SPEC §3.1 的实体）。用 <c>IF NOT EXISTS</c> 做幂等初始化，
/// 本票不引入迁移框架（v1 只有这一版结构；T7 若要加列再谈迁移）。
/// </summary>
public static class Schema
{
    private const string Ddl = """
        CREATE TABLE IF NOT EXISTS devices (
            id            TEXT PRIMARY KEY,
            name          TEXT NOT NULL,
            role          TEXT NOT NULL,
            can_upload    INTEGER NOT NULL DEFAULT 0,
            token_hash    TEXT NOT NULL UNIQUE,
            created_at    TEXT NOT NULL,
            last_seen_at  TEXT NULL,
            revoked_at    TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS invites (
            code_hash     TEXT PRIMARY KEY,
            role          TEXT NOT NULL,
            can_upload    INTEGER NOT NULL DEFAULT 0,
            created_at    TEXT NOT NULL,
            expires_at    TEXT NOT NULL,
            used_by       TEXT NULL,
            used_at       TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS packages (
            id            TEXT PRIMARY KEY,
            kind          TEXT NOT NULL,
            version       TEXT NOT NULL,
            sha256        TEXT NOT NULL UNIQUE,
            size          INTEGER NOT NULL,
            filename      TEXT NOT NULL,
            notes         TEXT NULL,
            state         TEXT NOT NULL,
            uploaded_by   TEXT NOT NULL,
            uploaded_at   TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS pointers (
            kind          TEXT PRIMARY KEY,
            package_id    TEXT NOT NULL
        );

        -- T11（AC3/AC4）：一个包**内**的文件清单。数据包是「两份文件组成的一个分发单元」，
        -- 清单必须跟着包走（而不是从 data_sources 的实时行派生），否则 pin 后被刷新会让
        -- 指针说 P、清单说 P2 —— 同一类错位正是 AC5 要防的。
        -- 幂等新增表：既有库执行 CREATE TABLE IF NOT EXISTS 即可，不给既有表加列。
        CREATE TABLE IF NOT EXISTS package_files (
            package_id    TEXT NOT NULL,
            filename      TEXT NOT NULL,
            sha256        TEXT NOT NULL,
            PRIMARY KEY (package_id, filename)
        );

        CREATE TABLE IF NOT EXISTS settings (
            key           TEXT PRIMARY KEY,
            value         TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS freeze_windows (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            start_utc     TEXT NOT NULL,
            end_utc       TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS audit_events (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            at            TEXT NOT NULL,
            device_id     TEXT NULL,
            action        TEXT NOT NULL,
            payload       TEXT NOT NULL
        );

        -- T8（D17）：服务端自行抓取的两份数据的当前状态。name = "cty" / "scp"。
        -- etag 是 MASTER.SCP 的零成本变更探测依据（R1 实测 ETag == sha256）；
        -- 上游不给 ETag 时由 sha256 合成一个强校验器写在这里（见 DataPackageService）。
        CREATE TABLE IF NOT EXISTS data_sources (
            name          TEXT PRIMARY KEY,
            url           TEXT NOT NULL,
            etag          TEXT NOT NULL,
            sha256        TEXT NOT NULL,
            version       TEXT NOT NULL,
            size          INTEGER NOT NULL,
            filename      TEXT NOT NULL,
            fetched_at    TEXT NULL,
            checked_at    TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_audit_events_at ON audit_events (at DESC);
        CREATE INDEX IF NOT EXISTS idx_packages_kind ON packages (kind, state);
        """;

    public static void Apply(ISqliteEngine database) => database.ExecuteScript(Ddl);
}
