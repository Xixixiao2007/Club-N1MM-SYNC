# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，第一句让会话先读本文件 + `CONTEXT.md` + `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是本文件的快照提交，**其下一条是 `fd4417a`（T6）**，再下面是 `e90ac27`（T11 后的快照）、`f7174c8`（T11）。
2. **新会话的角色 = 纯指挥**：用 `spawn_teammate` 把票派给子代理去写代码，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. ⚠ **主线现在卡在 human 手上**：剩下的正式票只有 **T5（配置合成）**，它需要你先把 N1MM 启动一次生成 `N1MMLogger.ini`（D7 明令禁止猜私有键白名单）。**T5 不解除，主线无票可开。**
4. 如果不想等 T5，下面「候选票（等 human 拍板）」列了 6 个已诊断好、可直接开工的缺口；**开哪些、什么优先，由你定**。
5. 派活必带环境硬事实（见下），尤其 `-m:1`、禁 `dotnet test`、PowerShell 5.1 的 `&&`/`$` 陷阱。
6. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch <票号>.md -MaxMinutes 40`（**只看日志里 `WATCHDOG_EXIT=` 那行，别信退出码**）。

**更新时间**：2026-11-03 11:05

**阶段**：Implement（指挥模式：Lead 派活 + 独立复算 + code-review + 本地提交，不写实现代码）
**T6 提交**：`fd4417a`　**T11 提交**：`f7174c8`

## 已完成（12 项，服务端 67 + 客户端 116 = 183 条测试全绿）

| 票 | 内容 | 提交 | 服务端 | 客户端 |
|---|---|---|---|---|
| T0 | 官方安装包 3 个入 `.scratch/vendor/` | — | — | — |
| T1 | 静默安装实测（`/S` 生效；**退出码会说谎**） | — | — | — |
| T2 | 服务端骨架 | `e9b4231` | 22 | — |
| T9 | SQLite 访问抽象（跨平台就绪） | `cd5e5d7` | 22 | — |
| T3 | 客户端 enroll + 版本检测 | `54e1a85` | 59 | — |
| T7 | 管理流程（11 端点 + 审计） | `f8c6f58` `2b19293` | 30 | — |
| T4 | 安装链 + 真机验收 | `c6b2cf5` `5925c6b` | 99 | — |
| T10 | 主窗体管理入口 | `5553a9f` | 112 | — |
| T8 | 数据包抓取引擎 | `d8170a1` | 38 | — |
| T11 | 数据包接线（DI + 管理员触发端点 + packages 行 + state.files[]） | `f7174c8` | 50 | 112 |
| **T6** | **冻结与回退（周末窗口 + `/state.freeze` 接线 + 冻结期不安装）** | **`fd4417a`** | **67** | **116** |
| R1 | 数据源调研 | — | — | — |

注：服务端是同一套件累加（22→30→38→50→67）；客户端 59→99→112→116。

## 本会话两张票的独立复算（都是 Lead 自己跑的，不是子代理自报）

**T11**：`dotnet build ClubN1MM.sln -m:1 -t:Rebuild` → 0 警告 0 错误；服务端 50/0。
**T6**：同样强制全量重建 → 0 警告 0 错误（108s）；服务端 **67/0**、客户端 **116/0**；`FreezeGateTests` 的 AC4 三条 + AC5 一条肉眼确认在跑。

## human 已拍板的决策（本会话新增）

- **`weekend_freeze_enabled` 默认值 = 开**（2026-11-03）。原先 CONTEXT.md D13 的「待定」项、SPEC §8 开放问题 3 至此关闭。
  - 代价（已发生）：`tests/Server.Tests/AdminFlowsTests.cs:234` 的 `Assert.IsFalse` 必须翻成 `Assert.IsTrue`（它断言的是当年未决的默认值）。**这是唯一被改动的既有断言**，全量 67/0 证明没有第二条。
  - 行为影响：部署后比赛周末默认就冻结；管理员想在周末推安装需先手动关掉这个开关。

## T6 的口径（human 复核时可看这两条）

1. **`until_utc` 取命中窗口里最晚的 end**。客户端用它回答"最早什么时候可能解冻"；取最早会在「周末窗口 + 一个拖到下周的自定义窗口」同时命中时给出"周一就解冻"的假承诺 → 客户端重试失败循环。两个方向都有用例。
2. **冻结闸门排在「有没有推荐版」之前**（`EnsureRecommendedInstalledAsync` 里）：冻结是时间闸门，先于一切安装判断，避免将来分支变动绕过。命中 → `Skipped/Frozen`，不下载、不调安装器、连版本探测都不做。

## 需要 human 定夺：6 个候选票（**我都没有自行开票**，开不开/优先级是你的决定）

| # | 缺口 | 严重度 | 一句话 |
|---|---|---|---|
| **C1** | **数据包没有下载契约** | 高 | `/packages/{id}/download` 对 `kind=data` 会 **500**（单元摘要不是任何 blob 的 sha）。`state.files[]` 已给出每份文件各自 sha256，但客户端仍无法按包下载。要定：逐文件端点，还是打成归档。 |
| **C2** | **`EnsureInstalledAsync` 是 public 且不带冻结闸门** | 中 | T6 只把闸门加在 `EnsureRecommendedInstalledAsync`。当前无别的生产调用方（不构成漏洞），但任何人直调就等于跳过 D13。修法：降 internal/private，或让它自身也查冻结（签名会变）。 |
| **C3** | **客户端更新循环没接线** | 高 | 全仓**没有任何生产代码调用** `EnsureRecommendedInstalledAsync`；也没有托盘/启动检查去驱动它。D8（启动时检查 + 定时检查）实际还没落地。 |
| **C4** | **数据刷新无定时检查** | 中 | T8 的 `RefreshAllAsync` 至今无调用方；现在只能管理员手动打 `POST /api/admin/data/refresh`。 |
| **C5** | **并发刷新竞态** | 低 | 两个管理员同时触发时 `FindBySha256` 后 `Insert` 非原子，后者撞 `UNIQUE(sha256)` → 500。修法 `INSERT ... ON CONFLICT DO NOTHING` 再读回，或进程内互斥。 |
| **C6** | **UI 弹窗/文案未做** | 中 | T6 只交付判定与门禁；`ProgramInstallOutcome.Message` 已备好"预计最早 <UTC> 解冻"给 UI 票直接用。 |

## 未开始 / 阻塞

| 票 | 状态 |
|---|---|
| **T5** | **被 human 阻塞**（唯一剩余正式票）：需把 N1MM 启动一次生成 `N1MMLogger.ini`；D7 明令禁止猜私有键白名单。 |

## 未决决策（等 human）

- T4 提的「`DisplayVersion` 与 `FileVersion` 交叉确认」要不要补
- 安装成功后要不要写服务端审计事件（需新端点）
- T7 留的两个口径：3 个 SPEC 表外读端点是否保留；要不要拦"撤销最后一个管理员"

## 环境硬事实（违反必踩坑）

1. **`dotnet test` 不可用**：vstest testhost 启动即崩 `Win32Exception 5`。测试是普通可执行程序 → `dotnet <测试dll>`。
   服务端：`dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll`
   客户端：`dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll`
2. **`dotnet build` 必须带 `-m:1`**：默认多进程死锁（曾 30 僵死进程、零输出）。
3. 命令 **180 秒无输出即判失败**，禁止原样重试。
4. **NuGet 不可达**；离线源 `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages`（有 MSTest 3.1.1，无 xUnit、无 Microsoft.Data.Sqlite）。**不许加包、不许新建工程**。
5. HTTPS 只能用 **Python + OpenSSL**（Schannel 坏）；代理 `127.0.0.1:7890`。
6. **UAC**：`EnableLUA=1` + `ConsentPromptBehaviorAdmin=0` → 提权**静默不弹框**；N1MM 安装器 manifest 是 `asInvoker`，**必须提权运行**。
7. **PowerShell 5.1 是 GBK 陷阱**：`Get-Content` 读无 BOM 的 UTF-8 源码会**显示**乱码（文件本身没坏，用 read 工具复核）；给 PS 执行的脚本必须**纯 ASCII**。
8. `new HttpListener()` 在 PS 5.1 抛 `PlatformNotSupportedException` → 测试 stub 用 `TcpListener` / `LoopbackHttpServer`。
9. 本机 N1MM 已升到 `1.0.11469`；**从未运行过**（ini 未生成 → T5 卡在这）。
10. **bash 工具实为 PowerShell 5.1**：命令里**不能用 `&&`**（用 `;`），`$变量` 会被这层包装吞掉；退出码看工具返回的 `[exit code: N]`。
11. dotnet 输出重定向到文件是 GBK；要看摘要行走管道（`Select-String`）。
12. **`.gitignore` 里 `.scratch/evidence/*.log`** → 原始测试输出不入 git，只提交 `.md` 证据。给日志文件起名时用 `.log`。

## 仓库惯例

- 每票一个 commit，票面文件在 `tickets/`；证据在 `.scratch/evidence/T<n>.md`；计划在 `.scratch/plans/T<n>.md`。
- 票面的「验证命令/触摸集」可能过期（T6 就是：写了 `dotnet test` + 一个不存在的 `tests/Shared.Tests` + 漏了 `StateEndpoints`）。**派活前先按仓库现实审一遍票**，把修正写进任务书与票内「实施口径与理由」节。

## 看门狗工具

`dsh/tools/watch-agents.ps1`（纯 ASCII）：
`powershell -File dsh\tools\watch-agents.ps1 -Watch T5.md -MaxMinutes 40`
命中任一即退出并叫醒 Lead：evidence 文件落地 / dotnet 进程 ≥15 / 12 分钟无产出 / 40 分钟上限。
