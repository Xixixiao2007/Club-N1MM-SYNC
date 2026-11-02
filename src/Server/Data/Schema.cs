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

        CREATE INDEX IF NOT EXISTS idx_audit_events_at ON audit_events (at DESC);
        CREATE INDEX IF NOT EXISTS idx_packages_kind ON packages (kind, state);
        """;

    public static void Apply(ISqliteEngine database) => database.ExecuteScript(Ddl);
}
