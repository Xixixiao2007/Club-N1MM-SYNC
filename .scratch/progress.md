# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，第一句让会话先读本文件 + `CONTEXT.md` + `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净（今天收工时 HEAD=`f7174c8`，`git status` 应为空）。
2. **新会话的角色 = 纯指挥**：用 `spawn_teammate` 把票派给子代理去写代码，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. **下一张票 = T6（冻结与回退，M）**。T11 已收口，数据包接线不再挡路。T5 仍被 human 阻塞。
4. 派活时**必须**把这 9 条环境硬事实塞进 worker 的任务里（尤其 `-m:1` 与禁 `dotnet test`），否则 worker 会重踩。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch <票号>.md -MaxMinutes 40`（**只看日志里 `WATCHDOG_EXIT=` 那行，别信退出码**）。

**更新时间**：2026-11-03 10:20

**阶段**：Implement（指挥模式：Lead 派活 + 独立复算 + code-review + 本地提交，不写实现代码）
**HEAD**：`f7174c8`

## 已完成（11 项，服务端 50 + 客户端 112 = 162 条测试全绿）

| 票 | 内容 | 提交 | 服务端测试 |
|---|---|---|---|
| T0 | 官方安装包 3 个入 `.scratch/vendor/` | — | — |
| T1 | 静默安装实测（`/S` 生效；**退出码会说谎**） | — | — |
| T2 | 服务端骨架 | `e9b4231` | 22 |
| T9 | SQLite 访问抽象（跨平台就绪） | `cd5e5d7` | 22 |
| T3 | 客户端 enroll + 版本检测 | `54e1a85` | 59 |
| T7 | 管理流程（11 端点 + 审计） | `f8c6f58` `2b19293` | 30 |
| T4 | 安装链 + 真机验收 | `c6b2cf5` `5925c6b` | 99 |
| T10 | 主窗体管理入口 | `5553a9f` | 112 |
| T8 | 数据包抓取引擎 | `d8170a1` | 38 |
| **T11** | **数据包接线（DI + 管理员触发端点 + packages 行 + state.files[]）** | **`f7174c8`** | **50**（38 基线断言未改 + 12 新增） |
| R1 | 数据源调研 | — | — |

注：服务端列是同一套件累加（22→30→38→50）；客户端 59→99→112。客户端本轮未动。

## T11 收口时 Lead 的独立复算（不是 worker 自报）

- `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → **0 警告 / 0 错误**（强制全量重建，87s）
- `dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → **通过 50 / 失败 0**，11 个测试类
- 逐文件看过 diff：禁区（`src/Shared/**`、`src/Client/**`、`CONTEXT.md`、`SPEC.md`、`.sln`）**零改动**；`tests/` 里只改了 `ServerHarness.cs`（+20/−2 纯追加，既有断言未动）

## T11 的两处裁决（human 复核时重点看这两条）

1. **数据包 = 「两份文件组成的一个分发单元」→ 落一条 `kind=data` 行**，不按文件各落一行。
   理由：`kind=data` 只有一个推荐指针（SPEC §3.1），拆两行会让另一份文件在 `state` 里彻底不可见（D16 / SPEC §3.2 的「一个 data 包 + files[]」；T8 证据 §6 第 2 条也把组装留给接线票）。
2. **`uploaded_by` 用固定哨兵 GUID** `11111111-1111-4111-8111-111111111111`（`PackageRepository.SystemUploaderId`），语义 = 「本服务端自己」。
   不建 `devices` 行（会被设备列表列出、且**会打破既有断言** `AdminFlowsTests`「2 台设备」）、不放宽 NOT NULL（本票不引迁移框架，改约束会与既有库不一致）、不用 `Guid.Empty`（T8 已判会污染语义）。

**发现的一处真实设计缺陷（已修）**：`state.files[]` 若从实时 `data_sources` 派生，会出现「pin 了 P（sha=S1）→ 刷新出 P2 → state 说 P 却列 P2 的 sha」，客户端会装错字节。已改为新表 `package_files` 随包同事务落清单、`files[]` 由**被 pin 的那一代包**派生，并加了守卫用例 `Pinned_data_package_keeps_its_own_files_after_a_newer_generation`（故意多刷一代才抓得到）。

## T11 的已知偏离（worker 已在证据 §4.4 与票面显式记录）

- **AC3 偏离**：票面「内容有变即落一条 packages 行」→ 实现「**两份都齐才落一条**」（半套数据包 = 指向残缺单元的指针）。补齐第二份时一次性组装。

## 未开始 / 阻塞

| 票 | 状态 |
|---|---|
| **T6** | **下一张票**：冻结/回滚；D13 周末窗口（UTC 周五 10:00 → 周一 12:00）判定未写，`/api/state.freeze` 恒 `null` |
| T5 | **被 human 阻塞**：需把 N1MM 启动一次生成 `N1MMLogger.ini`；D7 明令禁止猜私有键白名单 |

## 需要 human 定夺：T11 暴露的 3 个新缺口（**我没有自行开票**，开不开、什么优先级是你的决定）

1. **数据包没有下载契约**（最该补）。`/packages/{id}/download` 对 `kind=data` 包会 **500** —— 单元摘要不是任何 blob 的 sha。`state.files[]` 已给出每份文件各自的 sha256，但客户端仍无法按包下载。需定：逐文件下载端点，还是打成一个归档。
2. **定时检查**（T8 的 `RefreshAllAsync` 目前无调用方）。T11 只做了管理员手动触发端点。
3. **并发触发刷新有竞态**：两个管理员同时触发时 `FindBySha256` 后 `Insert` 非原子，后者会撞 `UNIQUE(sha256)` → 500（概率低；修法 `INSERT ... ON CONFLICT DO NOTHING` 再读回，或进程内互斥）。

## 环境硬事实（违反必踩坑）

1. **`dotnet test` 不可用**：vstest testhost 启动即崩 `Win32Exception 5`
2. **`dotnet build` 必须带 `-m:1`**：默认多进程死锁（30 僵死进程、零输出）
3. 命令 **180 秒无输出即判失败**，禁止原样重试
4. **NuGet 不可达**；离线源 `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages`（有 MSTest 3.1.1，无 xUnit、无 Microsoft.Data.Sqlite）
5. HTTPS 只能用 **Python + OpenSSL**（Schannel 坏）；代理 `127.0.0.1:7890`
6. **UAC**：`EnableLUA=1` + `ConsentPromptBehaviorAdmin=0` → 提权**静默不弹框**；N1MM 安装器 manifest 是 `asInvoker`，**必须提权运行**
7. **PowerShell 5.1 是 GBK 陷阱**：`Get-Content` 读无 BOM 的 UTF-8 源码会**显示**乱码（文件本身没坏，用 read 工具复核）；给 PS 执行的脚本必须**纯 ASCII**
8. `new HttpListener()` 在 PS 5.1 抛 `PlatformNotSupportedException` → 测试 stub 用 `TcpListener`
9. 本机 N1MM 已升到 `1.0.11469`；**从未运行过**（ini 未生成）

**本轮新增一条（T11 实测）**：bash 工具实际是 PowerShell 5.1 —— 命令里 **不能用 `&&`**（用 `;`），且 `$变量` 经这层包装会被吞，取退出码看工具返回的 `[exit code: N]` 即可。

## 未决决策（等 human）

- T4 提的「`DisplayVersion` 与 `FileVersion` 交叉确认」要不要补
- 安装成功后要不要写服务端审计事件（需新端点）
- T7 留的两个口径：3 个 SPEC 表外读端点是否保留；要不要拦"撤销最后一个管理员"

## 仓库惯例（本轮踩到并遵守的）

- `.gitignore` 里 `.scratch/evidence/*.log` → **原始测试输出不入 git**，只提交 `.md` 证据。T11 的原始输出已按此改名为 `T11-test-output.log`（本地保留，可重跑再生）。

## 看门狗工具

`dsh/tools/watch-agents.ps1`（纯 ASCII）：
`powershell -File dsh\tools\watch-agents.ps1 -Watch T6.md -MaxMinutes 40`
命中任一即退出并叫醒 Lead：evidence 文件落地 / dotnet 进程 ≥15 / 12 分钟无产出 / 40 分钟上限。
