# C11 — 配置包下载 + 合成接线（D6/D7 在成员机上生效）

- **阻塞边**：无（合成器 `ConfigSynthesisService` 与 `/api/state` 的 `configs[]` 都已就绪）
- **阻塞谁**：C13 的端到端演示（导出共享层 → 上传 → 成员切换）
- **规模**：M
- **本票解决的缺陷**：`ConfigSynthesisService` 在生产代码里**零调用方**，配置包也没有下载方法 →
  D6/D7 承诺的"客户端可切换配置、且不丢个人项"在成员机上**等于不存在**。

## AC（可判定）

1. `ApiClient` 新增**配置包下载**：`DownloadConfigPackageAsync(packageId, destinationPath, ct)`。
   使用 `GET /api/packages/{id}/download`；**流式**写盘；下载完成后按 `/state.configs[].sha256` 校验。
2. 新增 `ConfigApplyService`：输入 = 选中的配置包（`ConfigPackageRef`）+ 本机上下文，输出 = 可判定的结局枚举：
   `Applied` / `RefusedNotInstalled`（无 UserDir）/ `RefusedN1mmRunning` / `RefusedSynthesis`（合成器返回 Refused，**带原因**）/ `FailedDownload` / `FailedChecksum` / `FailedSynthesis`。
3. **校验先于合成**：sha256 不匹配 → 丢弃 + `FailedChecksum`，**绝不**把坏文件交给合成器。
4. **N1MM 运行中必须拒绝**：结局 `RefusedN1mmRunning`，且**不得**强杀进程、不得改动任何文件
   （合成器已有该判定；本服务层不得绕过、不得先写盘再判定）。
5. **缓存复用**：同一 `sha256` 第二次调用**不再发 HTTP**（磁盘命中），由用例断言 HTTP 调用次数。
6. 失败路径**不留下半个文件**：下载用临时文件名 + 校验后原子改名；任何失败都必须清理临时文件。
7. 单元测试覆盖 1–6（用现有 `LoopbackHttpServer` / `FakeProcessChecker` / `TrackingConfigFileSystem` 风格）；
   真机合成验收**不在本票**（本机 ini 是首运行骨架 → 合成按 fail-closed 拒绝，是预期行为）。

## 触摸集

- `src/Client/Api/ApiClient.cs`（加下载方法；沿用既有错误映射）
- `src/Client/Config/ConfigApplyService.cs`（新建）
- `src/Client/Config/ConfigApplyOutcome.cs`（新建）
- `tests/Client.Tests/ConfigApplyTests.cs`（新建）
- **不动** `src/Shared/**`、`src/Server/**`（端点已够用；若确需服务端改动，先停工上报）

## 验证命令（本机唯一正确形态）

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

测试层级：**② 单模块**（只碰 `src/Client`；服务端零改动但仍全跑作回归）。

## 实施口径与理由

- **不新增 NuGet 包**（本机离线）：HTTP 用 `HttpClient`，JSON 用 `System.Text.Json`，哈希用 `System.Security.Cryptography`。
- **不改合成器语义**：白名单/fail-closed/备份/原子替换全部沿用 T5+C9；本票只负责"把文件弄到本地并调用它"。
- **结局枚举而不是抛异常**：与 `ProgramInstallOutcome` / `UpdateCycleOutcome` 一致，便于 `--check` 与 UI 呈现。
- **N1MM 运行中拒绝**是 D7 的硬约束（"合成必须在 N1MM 未运行时"），不是可选项。
