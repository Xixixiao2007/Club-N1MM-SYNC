# 批状态（BATCH STATE）

> 规则：批内**不逐票推送**；每票收口 = 本地验证（三条命令全绿）+ code-review + 本地 commit + 本文件更新。
> **远程 CI 只在批末推一次、核一次。** 一票一会话不变：每张票各自一个 implement 会话，靠本文件交接。
> 本文件是批位置的**权威**；`.scratch/progress.md` 是会话快照；交接文档只管它自己那一票。

## 批：遗留问题修复批（BATCH-1）

- **声明时间**：2026-12-01，human 原话「先修遗留问题」+「按批」
- **成员与顺序**（顺序即执行顺序，有依赖，不许跳）：
  1. **C17** `tickets/C17-empty-data-manifest.md` —— 空数据包 → `RefusedEmptyPackage`（D23）
  2. **C18** `tickets/C18-update-check-log-steps.md` —— `update-check.log` 同行追加两步（D24）
  3. **C19** `tickets/C19-data-landing-debt.md` —— 首次落地 / `*.part` / 重复成员
  4. **C20** `tickets/C20-atomic-replace-and-cancellation.md` —— 抽原子替换 + 取消异常
  5. **C21** `tickets/C21-single-state-read.md` —— 一周期只读一次 `/api/state`
- **末点（终票）**：**C21**。C21 收口后由该会话做**批末收尾**：全量汇总 → human 确认 → 一次推送 → 核 CI。
- **AC 检查**：每票收口前跑票面 AC 逐条对照，证据落 `.scratch/evidence/<票>.md`。

## 推送检查点

- **最后一次推送**：`f86fe02`（v0.2.0 发布，CI run 46599747406 success）
- **本批未推送提交**：从 `f86fe02` 之后的全部本地提交（含票、决策、文档）——**批末一次性推**

## 进度

| 票 | 状态 | 证据（命令 / 退出码 / 路径） |
|---|---|---|
| C17 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**291/0**，基线 288）；证据 `.scratch/evidence/C17.md`，原始输出 `.scratch/evidence/C17-closure2-*.log` |
| C18 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**294/0**，基线 291 → +3）；证据 `.scratch/evidence/C18.md`，原始输出 `.scratch/evidence/C18-closure2-*.log` |
| C19 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**299/0**，基线 294 → +5）；证据 `.scratch/evidence/C19.md`，原始输出 `.scratch/evidence/C19-closure2-*.log` |
| C20 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（**85/0**，一分不差）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**311/0**，基线 299 → +12）；证据 `.scratch/evidence/C20.md`，原始输出 `.scratch/evidence/C20-closure3-*.log`（`closure2-*` 同数复跑） |
| C21 | 未开工 | — |

> 每行收口时必须写全三要素：**证明命令 + 退出码 + 证据路径**（测试输出本身就是证据）。
> 缺任一要素 = 该票 **BLOCKED**，不算完成。

## 批内硬约束（每票都适用）

- **禁 `dotnet test`** → `dotnet <测试dll>`；build **必须 `-m:1`**；收口强制 `-t:Rebuild`；180 秒无输出判失败。
- **NuGet 不可达**：不加包、不新建工程。
- **改文件只用编辑工具**（`Get-Content`/`Set-Content` 往返会把 UTF-8 按 GBK 读坏）。
- **`File.Replace` 本机被拒** → 原子替换只用 `File.Move(overwrite:true)`。
- 基线（批前独立复算）：服务端 **85/0**、客户端 **288/0**；**每票只增不减**。
- 工人**只 commit，不 push**。
- 发现本票外问题 → 记 `.scratch/issues/`，**不就地修**（Bucket B 规则）。

## 交接约定

- 每票收口：更新本文件「进度」行 + `.scratch/progress.md` → 然后**自动交接下一票**（fresh 模式 + `skill=implement` + 定向节）。
- 交接文档必须含：本票 AC 摘要、已拍口径（引用本文件）、证据与命令、sha256 校验清单。
- 到 **C21** 收口 = 批末：**停**，做汇总闸门（见上），不要自行推送。
