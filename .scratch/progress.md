# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，先读本文件 + `CONTEXT.md` + **`AGENTS.md`**（权威环境约定）+ `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是本文件快照提交，**其下一条是 `3255806`（T5）**。
2. **新会话角色 = 纯指挥**：`spawn_teammate` 派票，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. **派活前先跑票面体检**：`powershell -File dsh\tools\check-ticket.ps1 -Ticket tickets\T<n>-*.md`（本票要新建的路径用 `-ExpectNew` —— **传单个通配符**，这个 bash 包装层传逗号数组不可靠）。
4. **T5 已完成**，所以"配置合成"这条链现在有实现（库式接缝，未接 UI）。
   **下一张要 human 拍板的仍是 C1（数据包下载契约，见下）**：开工前必须跟 human 过一句（它要定"逐文件端点 vs 打归档"）。
   另一个待 human 一句话的：T5 发现 **3 个疑似界面偏好键**是否纳入个人层（见「待 human 一句话」节）。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch T<n>.md -MaxMinutes 40`（**只看日志里 `WATCHDOG_EXIT=` 那行**）。

**更新时间**：2026-11-03（T5 收口）

**阶段**：Implement（指挥模式）　**HEAD**：`3255806`（T5）

## 已完成（17 项，服务端 70 + 客户端 206 = 276 条测试全绿）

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
| T15 | enroll 后自动注册计划任务 + `--check` 结局有界落盘 | `bd5c6ef` | 70 | 178 |
| **T5** | **配置合成（共享层 + 个人层 → 生效 ini）** | **`3255806`** | **70** | **206** |
| R1 | 数据源调研 | — | — | — |
| 决策 | T5 两轮前置调查 + 三个产品决策定稿 | `7c8d89f` `516e157` `523e6ce` | — | — |

## 指挥模式交付的 7 张票（T5、T11–T15，跨三个会话），全部经 Lead 独立复算

| 票 | 强制全量重建 | 服务端 | 客户端 |
|---|---|---|---|
| T11 | 0 警 0 错 | 50/0 | — |
| T6 | 0 警 0 错 | 67/0 | 116/0 |
| T12 | 0 警 0 错 | 67/0 | 130/0（+ 真进程 `--check` 退出码 2 实测） |
| T13 | 0 警 0 错 | 67/0 | 155/0 |
| T14 | 0 警 0 错 | 70/0 | 162/0 |
| T15 | 0 警 0 错 | 70/0 | 178/0 |
| **T5** | **0 警 0 错** | **70/0** | **206/0**（两次复算：修缺陷前 204，收口 206） |

## T5 已收口（`3255806`）—— 配置合成有了实现，但**还没接界面**

交付：`src/Client/Config/**`（8 个文件：行模型 / 白名单数据 / 文件系统边界 / UserDir 定位 / 结局 / 编排）
+ `tests/Client.Tests/Config{IniTestKit,SynthesisTests}.cs`（**28 条**用例，客户端 178 → 206，纯新增）。

- **白名单是数据即模式匹配**（`Port*`+`ComPortNum*` 这类，不硬编码 8 份）；**命中数 = 0 → 拒绝合成**（fail-closed，防版本漂移静默冲掉个人项）。
- **对真实参考 ini 实测**：64 段 / 202 键 → **白名单命中 192**，共享层实际只控 **10 个键**
  （`Configurer` 的 Contest Type/NR/CW Speed 1/DXLog Name/EmailCabrilloToSuperCheckPartial、`Multi User|MultiOp Mode`、
  `RTC|RTCEnable`、`EntryWindow|EntryWinLayout_1`、`Log|Log Sizing Bar Top`、`Spectrum|IsReverseFrequencyScale`）。
- **两条环境事实进了实现**：① 本机 Win32 `ReplaceFile` 被拒（`UnauthorizedAccessException`）→ 物理实现改
  `Copy` 备份 + `Move(overwrite)`，原子性实质不变，由真文件系统用例兜底；② 真机文件名**带空格**（`N1MM Logger.ini`），探测优先它、备份名由实际命中名推导。
- **code-review 修掉 2 个真缺陷**：备份 copy 失败分支会删掉既有备份；固定临时文件名让并发互相踩。
- 证据：`.scratch/evidence/T5.md`（AC 逐条 + 真实退出码 + 取舍 + 没做的事 + 9 条残留风险）。

## human 已定（2026-11-03 本轮四条，全部落地）

1. **T5 遗留的 3 个疑似界面偏好键 → 维持现状**（`EntryWinLayout_1` / `Log Sizing Bar Top` / `Spectrum IsReverseFrequencyScale`）。
   不纳入个人层，仍归共享层。改主意只需在 `N1mmIniWhitelist` 加 3 条规则（白名单是数据）。
   已记进 `tickets/T5-config-synthesis.md` 的收口节。
2. **C1 契约方向 → 逐文件端点**：用 `state.files[]` 已给的 `filename` + `sha256` 逐文件下载，不打包归档。
   **下一张票按这个方向写 AC**（本会话不实现，一票一会话）。
3. **白名单探针 → 并入体检**：`check-ticket.ps1 -IniProbe <真实 ini>`，独立脚本 `t5-whitelist-probe.ps1` 已删。
   实测复现旧数字：`SECTIONS=64 KEYS=202 RULES=38 WHITELIST_MATCHED=192 SHARED_LAYER_KEYS=10`。
4. **补 flow skill → 已批准并落地**：`implement` / `code-review` / `retro` 三份 `SKILL.md` 已写进
   `~/.dsh/.agent-presets/matt/skills/`（与 `ponytail` / `ticket-audit` 并列）。"开始 flow 前先读 SKILL.md" 这条门禁不再是空转。

## 其余候选（都诊断好了）

| # | 缺口 | 严重度 |
|---|---|---|
| C1 | **数据包无下载契约**：对 `kind=data` 调 `/packages/{id}/download` 会 **500**（单元摘要不是任何 blob 的 sha）。需定：逐文件端点 or 打归档 —— **也要你一次确认** | 高 |
| C4 | 数据刷新无定时检查（`RefreshAllAsync` 无调用方；现在只能管理员手动打端点） | 中 |
| C6 | UI 弹窗/文案未做（T6/T12/T15 的消息文案已备好） | 中 |
| 新 | **音频配置取证**（T5 挂账）：先查清 N1MM 声卡配置落在 ini / `.s3db` / 注册表哪一处，再实现。题面已定，未开票 | 中 |
| 新 | **T5 残留风险 1**：版本漂移只护"全灭"不护"部分改名"——建议加"命中数低于历史均值告警" | 低 |
| 新 | **共享层制作链路**：T5 只保证密码不传播/不记录，不保证共享层文件本身干净（管理员导出时仍可能带密码）→ 与 C1 同域，另票 | 中 |

## 未开始 / 阻塞

| 票 | 状态 |
|---|---|
| T5 | **已完成**（`3255806`）。**未做**：接 UI/CLI、真机合成（需 human 在场）。 |
| 其余正式票 | 无。T5 是全仓最后一张正式票，剩下的都是上面表里的候选/挂账项。 |

## 环境资产（retro 落地，T11–T15 会话产出）

- **`AGENTS.md`**（`f44aa19` + 后续补充）：本机验证命令唯一形态、三条硬禁令、票的纪律，以及四条硬事实——
  ① 取 WinExe 退出码必须 `cmd /d /v:on` + `!ERRORLEVEL!`；② 计划任务 XML 可在本机做真 schema 校验（COM `NewTask` + `XmlText`，不注册）；
  ③ 该 XML **不要写 `encoding="UTF-8"`** 声明；④ `DisallowStartIfOnBatteries`/`StopIfGoingOnBatteries` 默认是 **true**，必须显式 false；`CalendarTrigger` 必须有 `StartBoundary`。
- **`dsh/tools/check-ticket.ps1`**（**不入 git**）：票面机械体检。T5 体检现在是 **0 FAIL / 1 WARN**
  （唯一 WARN 是"票面引用了过期的 `dotnet test`，但同时给出了正确三条命令"→ 按历史记载处理；
  2026-11-03 把这条从 FAIL 降级为 WARN，理由是 FAIL 的稀缺性才是它值得被读的原因）。
- **`dsh/tools/check-ticket.ps1 -IniProbe <真实 ini>`**（`dsh/` 不入 git）：白名单对真实 ini 的覆盖率探针
  **已并入体检脚本**（独立的 `t5-whitelist-probe.ps1` 已删，2026-11-03 human 定「并入」）。
  只输出计数（`SECTIONS` / `KEYS` / `RULES` / `WHITELIST_MATCHED` / `SHARED_LAYER_KEYS`），**不输出任何值**。
  规则副本必须与 `src/Client/Config/N1mmIniWhitelist.cs` 同步（脚本会打印这句提醒）。
- **`.scratch/retro/2026-11-03.md`**：7 条摩擦点 + 5 条环境建议（P1/P2 已落地）。
- **`.scratch/retro/2026-11-03-T5.md`**（T5 收口后）：8 条摩擦点 + 7 条建议，**P1–P6 全部已落地**
  （AGENTS.md 三条新事实 + 原语探针纪律 + 交接校验节纪律；体检脚本 FAIL→WARN 降级；
  探针并入体检；三份 flow `SKILL.md` 补进 preset）。只剩 P7（看门狗监护面）低优先挂账。

## 环境硬事实（完整在 `AGENTS.md`；★ = T5 新增）

1. 禁 `dotnet test`（vstest testhost 崩 `Win32Exception 5`）→ `dotnet <测试dll>`。
2. `dotnet build` 必须 `-m:1`；命令 180s 无输出即判失败。
3. NuGet 不可达，不加包/不建工程。
4. bash 工具是 PowerShell 5.1：禁 `&&`、`$变量` 会被吞、退出码看工具返回。
5. PS 脚本纯 ASCII；`.scratch/evidence/*.log` 不入 git。
6. ★ **Win32 `ReplaceFile`（`File.Replace`）在本机被拒**（`UnauthorizedAccessException`，工作区与 `%TEMP%` 都一样，失败干净）；
   同卷原子替换只能用 `File.Move(src, dst, overwrite: true)`（即 `MoveFileEx REPLACE_EXISTING`）。
7. ★ **PowerShell 5.1 跑在 .NET Framework 上，没有 `File.Move` 的三参重载** —— 想验证 .NET 8 的文件 API 必须写测试，不能用 PS 探针下结论。
8. ★ **N1MM 的真实 ini 文件名带空格**（`N1MM Logger.ini`）；本机 `UserDir` 键存在但 ini 仍是首运行骨架
   （43 段 / 79 键，无个人项）→ 本机跑真机合成会被 fail-closed **拒绝**，这是预期而非缺陷。
9. ★ **flow skill 曾缺失，现已补上**：`implement` / `code-review` / `retro` 的 `SKILL.md` 原本在本机不存在
   （matt preset 只装了 `ponytail` 与 `ticket-audit`）；2026-11-03 human 批准后已写入
   `~/.dsh/.agent-presets/matt/skills/`。"开始 flow 前先读 SKILL.md" 这条门禁现在会真的读到东西。
   （教训：门禁文件缺失时，正确的做法是"按正文执行 + 记账 + 提议补文件"，不是停工、也不是假装读过。）
