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
- **本批未推送提交（8 个，全部本地）**：`00f4a24` docs(progress) / `a608724` docs(tickets) / `e695dc9` docs(batch) /
  `fe92b93` C17 / `80db612` C18 / `cf0b64e` C19 / `0b8de7e` C20 / **C21 收口提交（本票，见 `git log -1`）**
- **批末动作（未执行，等 human）**：一次推送 `f86fe02..HEAD` → 核远程 CI 绿

## 批末状态（2026-12-01，C21 收口后）

- **五票全部收口**：C17 / C18 / C19 / C20 / C21（各自本地 commit，均未 push）。**批还没结束** —— 还差一次推送 + CI 绿。
- **待 human 拍板的一条账**：C21 的 AC1 字面写"完整更新周期 `/api/state` = 1"，实测**配置 + 数据两步 = 1**，
  含**真安装步**的整周期 **3 → 2**（安装步那次读取在 `src/Client/Installer/**`，**不在 C21 触摸集内**，
  且它是冻结/程序包判定的唯一出处；在票面自己的触摸集内，"2"就是下界）。
  **选项**：(a) 接受这个收窄（推荐 —— 病根是那次重复往返，已消除）；(b) 要求"必须含安装步 = 1" → **开新票**
  （把 state 快照喂给安装步），不在 C21 硬凑。
- **AC 检查**：五票的 AC 逐条对照见 `.scratch/evidence/C17.md` … `C21.md`。
- **CI 预算**：批末一次推送（9 个提交），只跑一轮 CI；`docs` 提交与代码同批推，不单独触发。
  `.github/workflows/ci.yml` 已有 `paths-ignore`（第 6 行）→ 纯文本推送不触发 CI。

## 批末汇总（2026-12-01，等 human 确认后才推送）

### 每票三要素（命令 / 退出码 / 证据路径）

| 票 | 命令 | 退出码 | 结果 | 证据 |
|---|---|---|---|---|
| C17 | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` | **0** | 0 错 0 警 | `.scratch/evidence/C17-closure2-build.log` |
| C17 | `dotnet …Server.Tests.dll` | **0** | 85/0 | `.scratch/evidence/C17-closure2-server.log` |
| C17 | `dotnet …Client.Tests.dll` | **0** | 291/0（基线 288 → +3） | `.scratch/evidence/C17-closure2-client.log`、`.scratch/evidence/C17.md` |
| C18 | 三条同上 | **0/0/0** | 0 警 0 错 / 85-0 / 294-0（+3） | `.scratch/evidence/C18-closure2-*.log`、`C18.md` |
| C19 | 三条同上 | **0/0/0** | 0 警 0 错 / 85-0 / 299-0（+5） | `.scratch/evidence/C19-closure2-*.log`、`C19.md` |
| C20 | 三条同上 | **0/0/0** | 0 警 0 错 / 85-0 / 311-0（+12） | `.scratch/evidence/C20-closure3-*.log`、`C20.md` |
| C21 | 三条同上 | **0/0/0** | 0 警 0 错 / 85-0 / **316-0**（+5） | `.scratch/evidence/C21-closure3-*.log`、`C21.md` |

### issue 账（A/B/C，创建与更新）

| 类 | 条目 | 处置 |
|---|---|---|
| A（阻断本批） | **无** | —— |
| B（本批外、不阻断） | **I4 TICKET-3（候选）= 安装步也共用 state 快照**（C21 审查发现） | 已落 `.scratch/issues/I4-c14-followups.md`（commit `558f75e`）；**只有 human 要求"整周期必须 = 1"时才开票**，不进本批 |
| B（本批外、不阻断） | C19 / C20 审查的 must-fix / SHOULD-FIX | **已在本票内修掉**（属"当前 diff 必须修"，不是外溢债务） |
| C（批末验证如红 CI） | **无**（批内未推送，尚未跑 CI） | —— |
| 更新（非新建） | `.scratch/issues/I4-c14-followups.md` | 追加 TICKET-3 节（`558f75e`） |

> 本批**没有新建 issue 文件**；五票分别消化的是既有 issue 文件里的债务：
> `I2-c12-followups.md` 的 D2/D4/D5（→C19）、D3/D6（→C20）、空包语义 D1（→C17，human 已拍 D23）、
> `I4-c14-followups.md` 的 TICKET-1（→C18，human 已拍 D24）与 TICKET-2（→C21）。
> **仍是 human 待决的旧账（不在本批）**：`I3` TICKET-1（导出侧无下限闸）、`I2` 的 D1 之外条目、`I4` TICKET-1 的"要不要动 T15 断言"。

### 推送计划（未执行）

`git push origin main`：`f86fe02..HEAD` 共 **9 个提交**（3 docs + C17/C18/C19/C20/C21 + 1 docs/issues），
推完立即核远程 CI run 绿（红 = 批未做完，按 Bucket C 处置）。工作树当前**干净**。

## 进度

| 票 | 状态 | 证据（命令 / 退出码 / 路径） |
|---|---|---|
| C17 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**291/0**，基线 288）；证据 `.scratch/evidence/C17.md`，原始输出 `.scratch/evidence/C17-closure2-*.log` |
| C18 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**294/0**，基线 291 → +3）；证据 `.scratch/evidence/C18.md`，原始输出 `.scratch/evidence/C18-closure2-*.log` |
| C19 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（85/0）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**299/0**，基线 294 → +5）；证据 `.scratch/evidence/C19.md`，原始输出 `.scratch/evidence/C19-closure2-*.log` |
| C20 | **已收口**（本地 commit，未 push） | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（**85/0**，一分不差）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**311/0**，基线 299 → +12）；证据 `.scratch/evidence/C20.md`，原始输出 `.scratch/evidence/C20-closure3-*.log`（`closure2-*` 同数复跑） |
| C21 | **已收口（本地 commit，未 push）= 批末点** | `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0**（0 错 0 警）；`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **0**（**85/0**，一分不差）；`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → **0**（**316/0**，基线 311 → +5）；证据 `.scratch/evidence/C21.md`，原始输出 `.scratch/evidence/C21-closure3-*.log`（`closure`/`closure2` 同数复跑） |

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
