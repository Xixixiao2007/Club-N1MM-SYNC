# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，先读本文件 + `CONTEXT.md` + **`AGENTS.md`**（权威环境约定）+ `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是本文件快照提交，**其下一条是 `bd5c6ef`（T15）**。
2. **新会话角色 = 纯指挥**：`spawn_teammate` 派票，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. **派活前先跑票面体检**：`powershell -File dsh\tools\check-ticket.ps1 -Ticket tickets\T<n>-*.md`（本票要新建的路径用 `-ExpectNew ".scratch\*T<n>.md"` —— **传单个通配符**，这个 bash 包装层传逗号数组不可靠）。
4. **T15 已完成**，所以"客户端真能自动更新"这条链现在是通的：enroll 成功 → 自动注册计划任务 → 每小时/登录时跑 `--check` → 结局落 `update-check.log`。
   **下一张要 human 拍板的 = C1（数据包下载契约，见下）**：开工前必须跟 human 过一句（它要定"逐文件端点 vs 打归档"）。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch T<n>.md -MaxMinutes 40`（**只看日志里 `WATCHDOG_EXIT=` 那行**）。

**更新时间**：2026-11-03（T15 收口）

**阶段**：Implement（指挥模式）　**HEAD**：`bd5c6ef`（T15）

## 已完成（16 项，服务端 70 + 客户端 178 = 248 条测试全绿）

| 票 | 内容 | 提交 | 服务端 | 客户端 |
|---|---|---|---|---|
| T0 / T1 | 官方安装包 + 静默安装实测 | — | — | — |
| T2 | 服务端骨架 | `e9b4231` | 22 | — |
| T9 | SQLite 访问抽象 | `cd5e5d7` | 22 | — |
| T3 | 客户端 enroll + 版本检测 | `54e1a85` | 59 | — |
| T7 | 管理流程 | `f8c6f58` `2b19293` | 30 | — |
| T4 | 安装链 + 真机验收 | `c6b2cf5` `5925c6b` | 99 | — |
| T10 | 主窗体管理入口 | `5553a9f` | 112 | — |
| T8 | 数据包抓取引擎 | `d8170a1` | 38 | — |
| T11 | 数据包接线 | `f7174c8` | 50 | 112 |
| T6 | 冻结与回退 | `fd4417a` | 67 | 116 |
| T12 | 客户端更新循环 + `--check` | `083f592` | 67 | 130 |
| T13 | 计划任务驱动自动检查 | `8dbafae` | 67 | 155 |
| T14 | 小债务清理（C2/C5/C7/C8） | `3365595` | 70 | 162 |
| **T15** | **enroll 后自动注册计划任务 + `--check` 结局有界落盘** | **`bd5c6ef`** | **70** | **178** |
| R1 | 数据源调研 | — | — | — |

## 指挥模式交付的 6 张票（T11–T15，跨两个会话），全部经 Lead 独立复算

| 票 | 强制全量重建 | 服务端 | 客户端 |
|---|---|---|---|
| T11 | 0 警 0 错 | 50/0 | — |
| T6 | 0 警 0 错 | 67/0 | 116/0 |
| T12 | 0 警 0 错 | 67/0 | 130/0（+ 真进程 `--check` 退出码 2 实测） |
| T13 | 0 警 0 错 | 67/0 | 155/0 |
| T14 | 0 警 0 错 | 70/0 | 162/0 |
| **T15** | **0 警 0 错** | **70/0** | **178/0** |

## T15 已收口（`bd5c6ef`）—— 客户端"真能自动更新"这条链现在是通的

交付（方案 A，human 2026-11-03 拍板）：

- **enroll 成功后自动注册**那条 per-user 计划任务（复用 T13 的 `ScheduledTaskRegistrar`，没有第二套实现）：
  接缝在 `EnrollmentService.EnrollAsync` 的 `_store.Save(...)` 之后；注册失败**不回滚** enroll（AC2），
  结论落 `EnrollmentOutcome.TaskRegistration` + 日志。
- **`--register-task` 仍是手动兜底**，行为与 T13 一字不变（含 60 s 执行器超时）；
  enroll 路径刻意压到 **15 s**（首次运行窗体会 `await` 这一段，60 s 无响应比失败更伤体验）。
- **`--check` 结局落盘** `%LOCALAPPDATA%\ClubN1MM\update-check.log`：每轮一行（UTC / status / reason / exit），
  单文件 **64 KB** 上限、按行对齐保留尾部；写日志失败一律吞掉，**不影响退出码**。
  写入者与 `settings.json` 同目录 → 测试天然隔离，生产路径正好是 AC 指定的那个。

验证（Lead 独立复算，不采信 worker 自报）：强制全量重建 **0 警 0 错**；服务端 **70/0**、客户端 **178/0**（基线 162 → +16）；
既有测试文件零改动（两个新用例文件），禁区（`Shared`/`Ui`/`Server`/`sln`/`CONTEXT`/`SPEC`）机械核对输出为空。

证据：`.scratch/evidence/T15.md`（AC 逐条 + 真实退出码 + Lead 复算 + 9 条残留风险）。

## 其余候选（都诊断好了，**未开票**）

| # | 缺口 | 严重度 |
|---|---|---|
| C1 | **数据包无下载契约**：对 `kind=data` 调 `/packages/{id}/download` 会 **500**（单元摘要不是任何 blob 的 sha）。需定：逐文件端点 or 打归档 —— **也要你一次确认** | 高 |
| C4 | 数据刷新无定时检查（`RefreshAllAsync` 无调用方；现在只能管理员手动打端点） | 中 |
| C6 | UI 弹窗/文案未做（T6/T12 的消息文案已备好） | 中 |

## 未开始 / 阻塞

| 票 | 状态 |
|---|---|
| **T5** | **白名单证据已到手**（唯一剩余正式票）：本机 ini 是首次运行骨架（43 段/79 键，无个人项）；2026-11-03 晚 human 提供了**另一台已配置机器**的真实 ini（5123 B / 330 行 / `LastVersionExecuted=1.0.11031.0` / sha256 `9306e267…`），实测落点已确认：操作员 = `[EntryWindow]Operator`、串口+电台 = `[Port1]`–`[Port8]`（`ComPortNum*`/`RadioName*`/`RadioType*`/`PortSpeed*`…）+ `[Lpt1]`–`[Lpt3]` + `[Winkey]`。**SPEC 里写的 `[Station]`/`[Radio*]`/`[Audio*]` 三个段名全都不存在**。<br>**剩余两个决策已由 human 拍板（2026-11-03 晚）**：①**界面偏好全部归个人层**（颜色/字体/窗口位置/`IsOpen`/`FontSizeAdjustments`/`Graphing` 一律取本机值；共享层因此只剩 `[Configurer]` 参赛设置 + `[Multi User]` + `[RTC]`）；②**音频设备首版不含，挂新票**（真实 ini 与 6 个同目录文件里都无音频键，SPEC 5.6.1 禁猜）。<br>**T5 现已具备开工条件**：白名单已定稿（`.scratch/evidence/T5-ini-inventory.md` §15）。 |

## T5 前置调查（2026-11-03，已完成第一轮）

- 结论：**这一轮不够定稿白名单**，只交付清单。产物 `.scratch/evidence/T5-ini-inventory.md`（含全量 section/key 表、缺口判据、待补动作、复现命令）。
- 票面已补「实施口径与理由」节：调查结论 + 那个待拍的产品决策 + **验证命令过期修正**（票面原写 `dotnet test --filter`，本机禁用）。
- `src/Client/Config/**` 仍不存在；本票**没有**写任何实现代码。

## 环境资产（retro 落地，T11–T14 会话产出）

- **`AGENTS.md`**（`f44aa19` + 后续补充）：本机验证命令唯一形态、三条硬禁令、票的纪律、以及本轮新增的四条硬事实——
  ① 取 WinExe 退出码必须 `cmd /d /v:on` + `!ERRORLEVEL!`（用 `%ERRORLEVEL%` 会读到旧值）；
  ② **计划任务 XML 可在本机做真 schema 校验**（COM `NewTask` + `XmlText`，不注册）；
  ③ 该 XML **不要写 `encoding="UTF-8"` 声明**（BSTR 通道会拒）；
  ④ `DisallowStartIfOnBatteries`/`StopIfGoingOnBatteries` schema 默认是 **true**（笔记本电池下任务不跑），必须显式 false；`CalendarTrigger` 必须有 `StartBoundary`。
- **`dsh/tools/check-ticket.ps1`**（**不入 git**，`.gitignore` 有 `dsh/`）：票面机械体检，本轮验出 T6 票面 4 处过期、T13/T14 自身文件不存在等。
- **`.scratch/retro/2026-11-03.md`**：7 条摩擦点 + 5 条环境建议（P1/P2 已落地）。

## 环境硬事实（完整在 `AGENTS.md`）

1. 禁 `dotnet test`（vstest testhost 崩 `Win32Exception 5`）→ `dotnet <测试dll>`。
2. `dotnet build` 必须 `-m:1`；命令 180s 无输出即判失败。
3. NuGet 不可达，不加包/不建工程。
4. bash 工具是 PowerShell 5.1：禁 `&&`、`$变量` 会被吞、退出码看工具返回。
5. PS 脚本纯 ASCII；`.scratch/evidence/*.log` 不入 git。
6. N1MM `1.0.11469` **从未运行过**（T5 卡在这）。
