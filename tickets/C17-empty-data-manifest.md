# C17 — 空数据包改为 `RefusedEmptyPackage`（D23）

- **阻塞边**：C12（已收口）
- **规模**：S
- **来源**：`.scratch/issues/I2-c12-followups.md` 的 **D1**；决定见 `CONTEXT.md` **D23**
- **human 已拍**：新增结局枚举，不复用 `Applied`、不改名 `FailedDownload`

## AC（可判定）

1. `DataPackageApplyOutcome` 新增 **`RefusedEmptyPackage`**；`IsApplied` 对它返回 **false**（与 `Applied` 明确分开）。
2. `DataPackageApplyService.ApplyAsync` 在**清单零成员**时返回 `RefusedEmptyPackage`：不建目标目录、不下载任何文件、不写盘。
3. 既有的"空清单什么都不碰"断言**保留其行为断言**，只把期望结局从 `Applied` 换成 `RefusedEmptyPackage`，并在证据里**逐条列出被改的断言**。
4. 更新周期的 `data:` 行（`--check` / `UpdateCycleOutcome`）对该结局输出固定 ASCII 标识（建议 `refused-empty-package`），不得出现空格。
5. 三条命令全绿（强制 `-t:Rebuild`）：服务端 **85/0** 不变；客户端 **288 → ≥289**。

## 触摸集

- `src/Client/Data/DataPackageApplyOutcome.cs`、`src/Client/Data/DataPackageApplyService.cs`
- `src/Client/Update/**`（仅该结局到 `data:` 标识的映射；若已有统一映射表则只改表）
- `tests/Client.Tests/DataPackageApplyTests.cs`、`tests/Client.Tests/UpdateCycleWiringTests.cs`

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

## 实施口径与理由

- **只改这一个结局的语义**，不要顺手调整其它结局的命名或分组（词汇表变更要一次一条，便于回溯）。
- 第 3 条是本票唯一允许改既有断言的地方（C12 AC7 钉住词汇表，D23 已明确要改）；改了必须在证据里点名。
- 若发现 `RefusedEmptyPackage` 会让某个 `switch` 不穷尽编译失败 —— 那是**好事**（编译器帮我们找全调用点），按编译错误逐个补，不要加 `default` 兜底糊过去。
