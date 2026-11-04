# 进度快照（供会话中断/交接恢复）

## 明天开工第一件事（下一会话照此执行）

1. **开新会话**，先读本文件 + `CONTEXT.md` + **`AGENTS.md`**（权威环境约定）+ `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是本文件快照提交，**其下一条是 `212212f`（C1）**。
2. **新会话角色 = 纯指挥**：`spawn_teammate` 派票，自己只做「独立复算 + code-review + 本地提交 + 更新本文件」，**不亲手改实现代码**。
3. **派活前先跑票面体检**：`powershell -File dsh\tools\check-ticket.ps1 -Ticket tickets\<票>.md`（要新建的路径用 `-ExpectNew` —— **传单个通配符**，这个 bash 包装层传逗号数组不可靠）。
4. **正式票已清零**（T0–T15 + C1 全部收口）。队列里剩下的都是候选/挂账项，**开工前要 human 指派**。
   最顺的一条下一步 = **客户端消费数据包**（C1 已把端点备好，见「其余候选」表第一行）。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch <票>.md -MaxMinutes 45`（**只看日志里 `WATCHDOG_EXIT=` 那行**）。

**更新时间**：2026-11-03（C1 收口）

**阶段**：Implement（指挥模式）　**HEAD**：`212212f`（C1）

## 已完成（19 项，服务端 85 + 客户端 206 = 291 条测试全绿）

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
| T5 | 配置合成（共享层 + 个人层 → 生效 ini） | `3255806` | 70 | 206 |
| **C1** | **数据包逐文件下载契约** | **`212212f`** | **85** | **206** |
| R1 | 数据源调研 | — | — | — |
| 决策 | T5 两轮前置调查 + 三个产品决策定稿；四条后续决策 | `7c8d89f` `516e157` `523e6ce` `7024d5d` | — | — |

## 指挥模式交付的 8 张票，全部经 Lead 独立复算

| 票 | 强制全量重建 | 服务端 | 客户端 |
|---|---|---|---|
| T11 | 0 警 0 错 | 50/0 | — |
| T6 | 0 警 0 错 | 67/0 | 116/0 |
| T12 | 0 警 0 错 | 67/0 | 130/0（+ 真进程 `--check` 退出码 2 实测） |
| T13 | 0 警 0 错 | 67/0 | 155/0 |
| T14 | 0 警 0 错 | 70/0 | 162/0 |
| T15 | 0 警 0 错 | 70/0 | 178/0 |
| T5 | 0 警 0 错 | 70/0 | 206/0（两次复算：修缺陷前 204，收口 206） |
| **C1** | **0 警 0 错** | **85/0** | **206/0** |

## C1 已收口（`212212f`）—— 数据包现在能逐文件下载

根因：数据包的 `sha256` 是**单元摘要**（对两份文件的 `filename:sha256` 做域分隔哈希），
`/download` 拿它去 `BlobStore.PathFor` 找字节 → 永远找不到 → 500「包体文件缺失」（是条**撒谎**的消息）。

- `GET /api/packages/{id}/files` → `[{filename, sha256}]`（filename 序；未知包 404；非数据包空数组）
- `GET /api/packages/{id}/files/{sha256}` → 成员字节（Range 206；**非成员 404**；成员缺 blob 500）
- `GET /api/packages/{id}/download` 对 `kind=data` → **409** + `{error}` 指向 `/files`（program/config 一字不变）
- `DataPackageRef.Files` 从 `"<filename> <sha256>"` 字符串收敛为 `IReadOnlyList<PackageFileInfo>`
- **成员校验是安全边界**：用例先上传一个"形状合法、字节真实存在"的非成员 blob，天真实现会 200
- **形状校验先行 + Ordinal 严格匹配**：非 64 位小写 hex 直接 404（不查库不碰盘）；大写同值 404，规范形式 200
- 服务端 **70 → 85**（15 条新用例，AC1–AC6），客户端 206 不变；红阶段实测 `72 通过 / 13 失败` 并复现旧 500
- 证据：`.scratch/evidence/C1.md`（AC 逐条 + 四处服务端断言/三处客户端断言改名清单 + 5 条残留风险）

## T5 已收口（`3255806`）—— 配置合成有了实现，但**还没接界面**

交付：`src/Client/Config/**`（8 个文件：行模型 / 白名单数据 / 文件系统边界 / UserDir 定位 / 结局 / 编排）
+ `tests/Client.Tests/Config{IniTestKit,SynthesisTests}.cs`（**28 条**用例，客户端 178 → 206，纯新增）。

- 白名单是数据即模式匹配（`Port*`+`ComPortNum*` 这类）；**命中数 = 0 → 拒绝合成**（fail-closed）
- 对真实参考 ini 实测：64 段 / 202 键 → **命中 192**，共享层实际只控 **10 个键**
- 本机 `ReplaceFile` 被拒 → `Copy` 备份 + `Move(overwrite)`；真机文件名**带空格**
- code-review 修掉 2 个真缺陷（备份被误删、固定临时名并发互踩）
- 证据：`.scratch/evidence/T5.md`

## human 已定（2026-11-03，五条，全部落地）

1. **T5 的 3 个疑似界面偏好键 → 维持现状**（仍归共享层；改主意只需加 3 条白名单规则）。
2. **C1 契约方向 → 逐文件端点** —— **已实现**（`212212f`）。
3. **白名单探针 → 并入体检**：`check-ticket.ps1 -IniProbe <真实 ini>`，独立脚本已删。
4. **补 flow skill → 已落地**：`implement` / `code-review` / `retro` 三份 `SKILL.md` 已写进 preset 技能目录。
5. **"都做" = 起草 C1 票 + 实现 C1** —— 两者都在 `212212f` 之前完成（票 `tickets/C1-data-package-download.md`）。

## 其余候选（都诊断好了，**未开票，需 human 指派**）

| # | 缺口 | 严重度 |
|---|---|---|
| **C7** | **客户端消费数据包**：C1 已把端点备好，但 `src/Client/**` 仍然零引用 —— 拿到 `files[]` 后把两个文件下载到 `UserDir` 并做 sha 校验，这张是"数据包真正生效"的最后一段 | **高（现在是队列最顺的一张）** |
| C4 | 数据刷新无定时检查（`RefreshAllAsync` 无调用方；只能管理员手动打端点） | 中 |
| C6 | UI 弹窗/文案未做（T6/T12/T15 的消息文案已备好；T5 的合成结局也待接） | 中 |
| 新 | **音频配置取证**（T5 挂账）：先查清 N1MM 声卡配置落在 ini / `.s3db` / 注册表哪一处，再实现 | 中 |
| 新 | **共享层制作链路**：T5 只保证密码不传播/不记录，不保证**共享层文件本身干净**（管理员导出时仍可能带密码）→ 与 C1/配置包域相邻 | 中 |
| 新 | **T5 残留风险 1**：版本漂移只护"全灭"不护"部分改名"——建议加"命中数低于历史均值告警" | 低 |
| 新 | **C1 残留风险**：`/download` 对 `kind=data` 从 500 变 409 是**契约变更**；外部集成若有需改走 `/files` | 低 |

## 未开始 / 阻塞

| 项 | 状态 |
|---|---|
| 正式票 | **全部完成**（T0–T15 + C1）。 |
| 环境悬空引用 | `docs/adr/` 与 `docs/agents/issue-tracker.md` 都不存在，但 `AGENTS.md`/`CONTEXT.md` 指向它们——建议建空目录或改指针（未开票）。 |
| 真机合成（T5） | 需 human 在场；本机 ini 仍是首运行骨架，会被 fail-closed 拒绝（预期）。 |

## 环境资产（retro 落地）

- **`AGENTS.md`**：本机验证命令唯一形态、三条硬禁令、票的纪律（含"计划门先做原语探针"、"交接校验节填实数"）、
  以及 T5 新增三条硬事实（`ReplaceFile` 被拒 / PS 5.1 是 .NET Framework / 真机 ini 名带空格）。
- **`dsh/tools/check-ticket.ps1`**（`dsh/` 不入 git）：票面体检；`dotnet test` 行在同票给出正确三条命令时降为 WARN；
  `-IniProbe <真实 ini>` 跑白名单覆盖率（只输出计数，规则副本须与 `N1mmIniWhitelist.cs` 同步）。
- **`dsh/tools/watch-agents.ps1`**：看门狗（盯 `.scratch/evidence/<票>.md` + storm + idle + 超时）。
- **`.scratch/retro/2026-11-03.md`** / **`2026-11-03-T5.md`**：两轮复盘，P1–P6 已落地，只剩 P7（看门狗监护面）挂账。

## API 契约要点（改之前先看）

1. `GET /api/state` 的 `data.files[]` 是**对象数组** `{filename, sha256}`（C1 收敛，不再是空格拼接字符串）。
2. `kind=data` 的包**没有单一包体**：`/download` 返 409，字节走 `/files/{sha256}`；`/files` 给清单。
3. 清单来自 `package_files`（**跟着包走**），所以 pin/回退到旧一代后给出的仍是那一代的 sha。
4. 成员校验用 **Ordinal 精确匹配**，路径只用库内 sha —— 这两条是安全边界，不是风格。

## 环境硬事实（完整在 `AGENTS.md`；★ = T5 新增）

1. 禁 `dotnet test`（vstest testhost 崩 `Win32Exception 5`）→ `dotnet <测试dll>`。
2. `dotnet build` 必须 `-m:1`；命令 180s 无输出即判失败。
3. NuGet 不可达，不加包/不建工程。
4. bash 工具是 PowerShell 5.1：禁 `&&`、`$变量` 会被吞、退出码看工具返回。
5. PS 脚本纯 ASCII；`.scratch/evidence/*.log` 不入 git。
6. ★ **Win32 `ReplaceFile` 在本机被拒**（`UnauthorizedAccessException`）；同卷原子替换只能用 `File.Move(overwrite:true)`。
7. ★ **PS 5.1 跑在 .NET Framework 上**：.NET 8 的文件/编码 API 结论不能由 PS 探针背书，要写测试。
8. ★ **N1MM 真实 ini 文件名带空格**（`N1MM Logger.ini`）；本机 ini 仍是首运行骨架（43 段/79 键，无个人项）。
9. ★ **flow skill 已补上**：`implement` / `code-review` / `retro` 的 `SKILL.md` 已在 preset 技能目录。
