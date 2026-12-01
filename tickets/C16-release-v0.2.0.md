# C16 — v0.2.0 发布（配置/数据两条线真正落地）

- **阻塞边**：C11 / C12 / C13 / C14 全部收口
- **规模**：S（版本号 + 变更日志 + 产物 + Release）
- **human 前置**：推送与发 Release 是外部动作，**要 human 点头**（批次收尾闸门）

## AC（可判定）

1. `Directory.Build.props` 的 `Version` 由 `0.1.0` → **`0.2.0`**（`tests/Client.Tests` 的 `1.0.10715` 是刻意覆盖，不动）。
2. `CHANGELOG.md` 新增 `[0.2.0]` 段：配置落地、数据落地、共享层导出、更新周期接线四条主线 + 已知限制更新。
3. `README.md` 的「现状」表把"配置 / 数据"两行从 ⚠️ 改为 ✅，并更新「已知限制」。
4. `dotnet publish` 出 server / client 两份产物，压缩为 zip，附 `SHA256SUMS.txt`（同 C10 的形态与文件名规则）。
5. 本地三条命令全绿（强制 `-t:Rebuild`）后提交。
6. 推送后：GitHub Release `v0.2.0`，资产与本地 sha256 逐个一致；**远程 CI 绿**才算完成。

## 触摸集

- `Directory.Build.props`、`CHANGELOG.md`、`README.md`、`tickets/README.md`
- `dist/**`（产物，已在 `.gitignore`）
- **不动** `src/**`、`tests/**`

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线：服务端 **85/0**、客户端 **288/0**。

## 实施口径

- 产物形态沿用 v0.1.0：**框架依赖**发布（构建机离线拿不到 self-contained 需要的 runtime pack），
  README「运行前提」已写明 .NET 8 运行时要求。
- Release notes 沿用 CHANGELOG 的 `[0.2.0]` 段，并把仍在挂账的项（C15 UI、D1 空清单语义、I4 债务）列进"已知限制"。
