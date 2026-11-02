# T2 — 服务端骨架（enroll / state / upload / download）

- **阻塞边**：无（**最早可开工**）
- **阻塞谁**：T3、T5、T6、T7
- **规模**：M

## AC（可判定）

`dotnet run --project src/Server` 之后，下列全部成立：

1. 首次启动在控制台**打印管理员邀请码**（无邀请码则无法引导）
2. 用该邀请码 `POST /api/enroll` 返回 `{device_id, token, role:"admin"}`
3. 不带令牌 `GET /api/state` → **401**
4. admin `POST /api/packages`（multipart, kind=program）→ 返回 id 与 sha256；同内容再传一次 → 返回**同一个 id**（幂等）
5. `POST /api/admin/pin` 钉住该包后，`GET /api/state` 的 `program.version` 等于上传时的 version
6. 用**成员**邀请码加入的设备 `POST /api/packages` → **403**
7. `POST /api/admin/settings {uploads_enabled:false}` 后，成员设备上传 → **403**，admin 上传 → **200**
8. `GET /api/packages/{id}/download` 返回的字节 sha256 与元数据一致
9. 每次上传/发布/钉版本都落一条 `AuditEvent`

## 触摸集

- `ClubN1MM.sln`、`Directory.Build.props`（新建）
- `src/Server/**`（新建）
- `src/Shared/**`（新建，模型与契约）
- `tests/Server.Tests/**`（新建）

## 验证命令

```powershell
dotnet build ClubN1MM.sln
dotnet test tests/Server.Tests/Server.Tests.csproj
```

**测试分层**：L2（单模块）——本票只跑 Server.Tests。

## 约束

- SQLite + 文件存 blob（`<dataDir>/blobs/<sha256>`），DB 只存元数据
- 监听地址/端口来自配置，不假设公网
- **不做 Web UI**
