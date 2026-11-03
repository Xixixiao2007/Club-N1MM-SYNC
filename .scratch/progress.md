# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，先读本文件 + `CONTEXT.md` + **`AGENTS.md`**（现在是权威环境约定）+ `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是本文件快照提交，**其下一条是 `3365595`（T14）**。
2. **新会话角色 = 纯指挥**：`spawn_teammate` 派票，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. **派活前先跑票面体检**：`powershell -File dsh\tools\check-ticket.ps1 -Ticket tickets\T<n>-*.md`（本票要新建的路径用 `-ExpectNew ".scratch\*T15.md"` —— **传单个通配符**，这个 bash 包装层传逗号数组不可靠）。
4. **唯一还差的"能真用"的一票 = T15（见下）**，它需要 human 做一次需求确认；其余候选票见下。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch T15.md -MaxMinutes 40`（**只看日志里 `WATCHDOG_EXIT=` 那行**）。

**更新时间**：2026-11-03 11:35

**阶段**：Implement（指挥模式）　**HEAD**：`3365595`（T14）

## 已完成（15 项，服务端 70 + 客户端 162 = 232 条测试全绿）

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
| **T14** | **小债务清理（C2/C5/C7/C8）** | **`3365595`** | **70** | **162** |
| R1 | 数据源调研 | — | — | — |

## 本会话（指挥模式）交付的 4 张票，全部经 Lead 独立复算

| 票 | 强制全量重建 | 服务端 | 客户端 |
|---|---|---|---|
| T11 | 0 警 0 错 | 50/0 | — |
| T6 | 0 警 0 错 | 67/0 | 116/0 |
| T12 | 0 警 0 错 | 67/0 | 130/0（+ 真进程 `--check` 退出码 2 实测） |
| T13 | 0 警 0 错 | 67/0 | 155/0 |
| T14 | 0 警 0 错 | 70/0 | 162/0 |

## 下一张票 = **T15**（human 2026-11-03 已拍板，票面已就绪）

**决策 = 方案 A**（human 原话"按你的规划来"，采纳我此前的建议）：

- **enroll 成功后自动注册**那个 per-user 计划任务（复用 T13 的 `ScheduledTaskRegistrar`，不新写一套）；
- **`--register-task` 保留为手动兜底**（部署者仍可单独跑，行为不变）；
- **配套并入 T15**：`--check` 的结局落盘到 `%LOCALAPPDATA%\ClubN1MM\update-check.log`
  （每轮一行：UTC 时间 / status / reason / 退出码；**必须有界**，滚动或截断；写日志失败不影响退出码）。
  原因：计划任务在后台跑，失败目前是**静默**的，运维只能靠猜。

**为什么这是"真能自动更新"的最后一块**：T12 给了 `--check`（跑一次），T13 给了 `--register-task`（登录时 + 每小时，当前用户 + 最小权限），
但**装完之后没有任何生产代码调用注册** —— 机制齐了，真机上自动更新仍不会发生。

票面：`tickets/T15-auto-register.md`（已用 `check-ticket.ps1` 体检：0 FAIL / 2 WARN，WARN 是它自己要新建的 plans/evidence 文件）。

## 其余候选（都诊断好了，**未开票**）

| # | 缺口 | 严重度 |
|---|---|---|
| C1 | **数据包无下载契约**：对 `kind=data` 调 `/packages/{id}/download` 会 **500**（单元摘要不是任何 blob 的 sha）。需定：逐文件端点 or 打归档 —— **也要你一次确认** | 高 |
| C4 | 数据刷新无定时检查（`RefreshAllAsync` 无调用方；现在只能管理员手动打端点） | 中 |
| C6 | UI 弹窗/文案未做（T6/T12 的消息文案已备好） | 中 |

## 未开始 / 阻塞

| 票 | 状态 |
|---|---|
| **T5** | **被 human 阻塞**（唯一剩余正式票）：需把 N1MM 启动一次生成 `N1MMLogger.ini` |

## 本会话新增的环境资产（retro 落地）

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
