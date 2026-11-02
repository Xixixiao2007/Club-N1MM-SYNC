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
