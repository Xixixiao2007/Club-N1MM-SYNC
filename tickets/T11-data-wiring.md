# T11 — 数据包接线（把 T8 的抓取引擎接到线上）

- **阻塞边**：`blocked_by = T8, T7`
- **阻塞谁**：无（但它是 D17 真正生效的前提）
- **规模**：M
- **由来**：T8 只交付了抓取/校验/缓存引擎（`DataPackageService`），**没有端点、没有 DI 注册、没有 packages 行**，所以 `GET /api/state` 的 Data 指针目前恒为 `null` —— 客户端看不到数据包。

## 现状（T8 实测）

- 已具备：`DataPackageService`（配置化 URL → 抓取 → 校验 `=VER\d+` / `Release \d{4}\.\d{2}\.\d{2}` → ETag/sha256 短路 → 字节进 BlobStore → 元数据进 `data_sources` 表 → `data.fetch` 审计）
- 缺口：① 未在 `ServerApp` 注册 DI；② 无管理员触发端点；③ **未写 `packages` 行**（`PackageRepository.Insert` 的 `uploaded_by` 是 NOT NULL，服务端自抓无设备身份）；④ 无定时检查

## AC（可判定）

1. `DataPackageService` 在 `ServerApp` 中注册为单例，配置从 `ServerOptions` 读取
2. 新增管理员端点：`POST /api/admin/data/refresh`（body 可选指定 `cty` / `scp` / 两者），**仅管理员**（403 对成员），每次调用返回各自结果（new / unchanged / rejected）
3. 抓取成功且内容有变时，**落一条 `packages` 行**（`kind=data`），使其可被现有 pin 流程引用；`uploaded_by` 用服务端内置的系统设备或放宽约束——**两者取其一必须在票内写明理由**
4. 管理员可把该数据包 pin 成 data 推荐版；此后 `GET /api/state` 的 `data` 指针不再为 `null`，且 `files[]` 含文件名与 sha256
5. 抓取失败/校验拒绝**不得**破坏既有推荐版（旧指针原样可用）
6. 既有 **38** 条服务端测试全绿且断言不改，新增用例叠加

## 触摸集

- `src/Server/Endpoints/**`（新增 Data 端点）
- `src/Server/ServerApp.cs`、`src/Server/Bootstrap/**`（DI 注册）
- `src/Server/Data/**`（改造 `DataPackageService` 使其能产 packages 行）
- `tests/Server.Tests/**`（新增）

## 验证命令

```powershell
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
```

基线下限：服务端 **38** 条；收口时全解决方案构建必须为 0。

**测试分层**：③ 全高风险套件（全解决方案构建 + 服务端全量）。

## 禁止

- 不实现 Call History / UDC 下载（D17：无许可声明）
- 不做客户端数据版本显示（另开票）
- 不引入真实外网请求到测试（用现有 `StubHttpServer`）
- 不用 `dotnet test`、不执行 git 命令

---

## 实施口径与理由（AC3 要求「写在票内」的那一节；上面 AC 原文未改）

1. **`uploaded_by` 选「预留固定 GUID」，不建 devices 行、不放宽约束。**
   取值 `PackageRepository.SystemUploaderId = 11111111-1111-4111-8111-111111111111`（明显人工、非 `Guid.Empty`），语义是「本服务端自己」。
   - 不建 devices 行：那台幽灵设备会被 `GET /api/admin/devices` 列出，并**打破既有断言** `AdminFlowsTests:148`（=2 台设备，AC6 禁止改断言），还会造出「能撤销、撤销不生效」的死控件。
   - 不放宽 NOT NULL：`Schema` 只有 `CREATE TABLE IF NOT EXISTS`（本票不引入迁移框架），既有库不会迁移，改约束会与线上库不一致；packages 也会失去「每个包都有来源」的不变式。
   - 现状全仓没有一处把 `uploaded_by` 反解回 devices（无外键、无 join、面板不回显），代价为零。

2. **数据包 = 「两份文件组成的一个分发单元」，落一条 `kind=data` 行。**
   `kind=data` 只有一个推荐指针（SPEC §3.1）；按文件各落一条会让另一份永远指不到、在 `state` 里彻底不可见。
   单元摘要 `sha256` 是对两份文件 `filename:sha256` 做域分隔哈希（`clubn1mm:data-unit:v1` 前缀），不是任何单份文件的 sha；同样的两份内容 → 同一代包（幂等命中，不重复落行）。包内清单落到新表 `package_files`，与包行同一事务。

3. **`files[]` 从被 pin 的那一代包派生**（`package_files`），**不**从实时 `data_sources` 派生。
   否则「pin 了 P、又刷新出 P2」时指针说 P、清单说 P2，客户端会装错字节（与 AC5 同一类错位，只是发生在刷新成功的路径上）。
   每项格式 `<filename> <sha256>`，**暂定**（下载契约另开票）。

4. **AC2 状态回 `new / unchanged / rejected / failed` 四个值**（票面只列前三个）。
   `DataRefreshStatus.Failed` 是 T8 已有的第四态；丢掉它，调用方无法区分「上游挂了（环境问题、可重试）」与「内容不合规（数据问题）」，AC5 的两条分支也就无法分开证明。词表与 `data.fetch` 审计一致。

5. **偏离（已在证据里单列）：AC3 字面「内容有变即落一条」→ 实际「两份都齐才落一条」。**
   半套数据包会让客户端 pin 到一个残缺单元（`files[]` 只有一项）。第一次单份刷新只更新 `data_sources` 并在响应里给 `package_id=null`，补齐第二份时一次性组装。
   配套：内容未变的分支也会幂等组装一次，用来补齐「T8 时期已抓过、升级上来的库没有 packages 行」的情况（有专门用例）。

6. **额外加两个审计动作**（票面未要求）：`data.package`（新落一代包：包 id/版本/单元 sha256/清单/上传者哨兵）、`data.refresh`（管理员触发：谁、选了哪几份、各自结局、包 id）。逐份抓取细节仍在 `data.fetch`。

7. **`ServerApp` 的 `configure` 与 `FromConfiguration` 先后顺序未动**：URL 用启动参数 `--data-cty-url/--data-scp-url` 进入 `ServerOptions`，`configure` 只用于注入 stub `HttpClient`。

