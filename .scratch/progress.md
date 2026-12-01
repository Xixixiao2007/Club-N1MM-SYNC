# 进度快照（供会话中断/交接恢复）

## 运维风险（human 已接受，**后续会话不要再提**）

- **GitHub PAT 未轮换**：该令牌在 v0.1.0 推送那轮被脚本明文打印进过会话日志（40 位 classic token）。
  2026-12-01 human 原话「**pat这事不管了**」→ 知情并选择不处理。
  **后续会话不得再提示、不得再索取、不得在任何对外文档/Release 里复述令牌细节。**
  代价自知：令牌若被读取，等价于该账号的 GitHub 写权限（建/删仓库、推送、发 Release），直到自然过期或吊销。

## v0.2.0 已发布（C16，2026-12-01）—— **批次已收尾，仓库与远程一致**

| 项 | 值 |
|---|---|
| Release | https://github.com/Xixixiao2007/Club-N1MM-SYNC/releases/tag/v0.2.0（tag `v0.2.0`，非 draft） |
| 远程 CI | **success** — run [46599747406](https://github.com/Xixixiao2007/Club-N1MM-SYNC/actions/runs/46599747406)，job `build-and-test` 绿，head `f86fe02` |
| 资产 | `ClubN1MM-server-v0.2.0-win-x64.zip`（172283 B, `8f9b11e0…`）、`ClubN1MM-client-v0.2.0-win-x64.zip`（226372 B, `13d6160c…`）、`SHA256SUMS.txt` —— 回读 digest 与本地逐个一致 |
| 版本号 | 全局 `Directory.Build.props` **0.2.0**；`src/Client` 的 csproj 原来写死 `0.1.0` **盖过全局**（首包 `FileVersion=0.1.0.0`），已改 0.2.0 并复验 `0.2.0.0` |
| 推送范围 | `c90a2a8..f86fe02` 共 11 个提交 + tag `v0.2.0`；推完 `git status` 为空、本地 = 远程 |

## 当前批（BATCH-1，2026-12-01 声明）—— 先读 `.scratch/batch-state.md`

**遗留问题修复批**：`C17 → C18 → C19 → C20 → C21`，**末点 C21**。批内**不逐票推送**，批末一次推 + 核一次 CI。

- 当前位置：**C21 已收口 = 批的五票全部收口，批末闸门待 human 确认**（C17 / C18 / C19 / C20 / C21 分别由 BATCH-1 第 1 / 2 / 3 / 4 / 5 票会话收口）
- 推送检查点：最后一次推送 = `f86fe02`（v0.2.0）；`f86fe02` 之后的本地提交**全部待推**（8 个：3 个 docs + C17–C21 各 1 个）
- **每票收口的定义**：三条命令全绿（强制 `-t:Rebuild`）+ `/code-review` 干净 + 本地 commit
  + 更新 `batch-state.md` 进度行（**命令 + 退出码 + 证据路径**三要素）+ 更新本文件
- **本批任一会话读到这里就该知道**：C17–C20 完成后各自自动交接下一票（fresh + `skill=implement` + 定向节）；
  **C21 收口 = 批末 → 已停，正在做汇总闸门等 human 确认推送**，不得自行 push

## C17 已收口（BATCH-1 第 1 票，空数据包 → `RefusedEmptyPackage`）

- **病**：`kind=data` 但清单零成员时返回 `Applied` → UI/`--check` 显示"已是最新"，磁盘一个字节没写。**D23**。
- **改了 3 个源文件**：`DataPackageApplyOutcome.cs`（+第 7 个结局 `RefusedEmptyPackage`）、
  `DataPackageApplyService.cs`（零成员分支的结局）、`UpdateStepOutcome.cs`（该结局的 `data:` 稳定名
  `refused-empty-package`，其余六个仍是枚举名）。
- **既有断言只改 2 条**（逐条点名在证据 §3）：空清单那条的期望结局（AC3 授权）+ AC7 词表加一个名字（D23 明文）。
- **证据**：`.scratch/evidence/C17.md`；收口命令与退出码：
  `dotnet build … -t:Rebuild` → 0（0 错 0 警）、`Server.Tests.dll` → 0（**85/0**）、
  `Client.Tests.dll` → 0（**291/0**，基线 288 → +3）；原始输出 `C17-closure2-*.log`。
- **变异检验**：M1（撤映射）290/1、M2（空包报 Applied）288/3，红的正是该红的用例。
- **没做**：C18（`update-check.log` 的 `config=`/`data=`，D24）留给下一会话；本批**仍未 push**。

## C18 已收口（BATCH-1 第 2 票，`update-check.log` 同行追加两步标识，D24）

- **病**：T15 的日志每周期只记 `status/reason/exit` 三项结局 —— 配置步与数据步发生了什么事，落盘后无从查起。
- **改 2 个源文件**（票面触摸集 3 个，实测收紧 2 个）：
  `src/Client/Update/UpdateCheckLog.cs`（新增**唯一**产出点 `StepName`：枚举名 → kebab 机械变换 + 形状护栏；
  `FormatLine` 四参 → 六参，行尾追加 `config=`/`data=`；注册行同样六参、占位 `-`，全文件一种行格式）；
  `tests/Client.Tests/UpdateCheckLogTests.cs`（+3 条用例、**改 1 条**既有断言）。
  票面列的 `UpdateCycle.cs` **不需要改**（`TryAppend` 已收到带 `Config`/`Data` 的 `UpdateCycleOutcome`）。
- **既有断言只改 1 条**（逐条点名在证据 §3）：`AC3_append_writes_one_utc_status_reason_exit_line` 的
  逐字期望串追加 ` config=- data=-`（D24 授权）。其余 `Contains`/`StartsWith` 类断言逐个判过，全是行为断言，未动。
- **证据**：`.scratch/evidence/C18.md`；收口命令与退出码：
  `dotnet build … -t:Rebuild` → 0（0 错 0 警）、`Server.Tests.dll` → 0（**85/0**）、
  `Client.Tests.dll` → 0（**294/0**，基线 291 → +3）；原始输出 `C18-closure2-*.log`。
- **变异检验**：M1（去掉 `config=` 段）291/3、M2（`StepName` 退化成恒等）291/3，红的正是该红的用例。
- **设计选择**（票面唯一需要判断处）：机械 kebab 变换而非手工词表 —— 与 C17 的 `refused-empty-package`
  同构收敛（变换幂等），词表完备性由 `AC2_…` 用例**逐枚举**钉住；建议词表里 `skipped(no-selection)`
  改成 `skipped`（data 侧的 `Skipped` 是"没下发数据包"，加括号会撒谎），偏离已在证据 §7 记账。
- **没做**：C19（`data-landing-debt`）留给下一会话；本批**仍未 push**。

## C19 已收口（BATCH-1 第 3 票，数据落地三条债务：D2 / D4 / D5）

- **三条病**（都是 C12 的审查债务，口径在本票前已拍）：①**D2** 首次落地（落点文件本来不存在）这条分支
  一条用例都没走过 —— 有人把"旧文件存在才备份"改成"总是算备份路径"，`File.Copy` 会对不存在的来源抛异常，
  每次首次落地都 `FailedWrite`，而**其余用例全绿**；②**D4** "不留半个文件"的断言只认 `*.staged`，
  看不见 `ApiClient` 下载中途留的 `*.part`；③**D5** 清单里同一落点出现两条（`MASTER.SCP` / `master.scp`，
  白名单大小写不敏感）时，两条抢同一个备份名 → "文件已更新、却报 `FailedWrite`"的确定性假失败。
- **改 2 个文件**（= 票面触摸集）：
  `src/Client/Data/DataPackageApplyService.cs`（+39 行，只在阶段 ③ 之后插入「③.5 同落点去重」：
  按 `PathFor` 的**规范落点路径**去重、保留清单第一条；sha 相同 → 只落一次，`Sha256Hex.Matches` 判等；
  sha 不同 → 整包 `FailedDownload`，**拒绝点排在建目录之前**，所以是真正的"不写盘"；结局消息带上"跳过 N 条重复成员"）；
  `tests/Client.Tests/DataPackageApplyTests.cs`（助手 `StagedFiles` → `JunkFiles`（`*.staged` ∪ `*.part`，
  6 处调用点全换）+ **5 条新用例**）。
- **既有断言只改一个对象**（逐条点名在证据 §3）：6 处 `StagedFiles(...)` → `JunkFiles(...)`，**断言文本一字未动**。
- **证据**：`.scratch/evidence/C19.md`；收口命令与退出码：
  `dotnet build … -t:Rebuild` → 0（0 错 0 警）、`Server.Tests.dll` → 0（**85/0**）、
  `Client.Tests.dll` → 0（**299/0**，基线 294 → **+5**）；原始输出 `C19-closure2-*.log`。
- **变异检验（4 条，其中 1 条存活并如实记账）**：M1c（去重整段移除）296/**3**、M2（`*.part` 拿掉）297/**1**、
  M3（总是算备份路径）297/**1** —— 红的正是该红的用例；**M1b（落点比较改大小写敏感）299/0 存活** ——
  因为去重 key 取的是规范落点名，两条重复项 key 字面相同，字典比较器根本没参与判定。
  结论：`OrdinalIgnoreCase` 是纵深防御，判据是"按落点路径去重"这个动作本身。这条存活变异**比一个假红更有信息量**。
- **独立 code-review（fresh eyes）**：ready after fixes；2 条 must-fix 已修 ——
  ①D5 冲突用例原先的 `SupportFiles` 是预建的，证明不了"没有新建"（把 ③.5 挪到 ④ 之后仍 298 全绿）→
  改 `TrackingDataFileSystem{RejectMutations}` + 新增"只建 UserDir"现场用例；
  ②sha 判等另起了一套 → 改用仓库唯一的 `Sha256Hex.Matches`。note 一条升级为修复（去重不再静默丢弃）。
- **没做**：C20（抽原子替换 + 取消异常）、C21；本批**仍未 push**（批末一次推 + 核 CI）。

## C20 已收口（BATCH-1 第 4 票，抽公共原子替换 D3 + 取消异常不再穿出 D6）

- **两条病**：①**D3** "备份 + 原子替换"在 `PhysicalDataFileSystem` / `PhysicalConfigFileSystem` 里逐字同源，
  `.bak-<yyyyMMddHHmmss>` 命名又在数据/配置两个编排层各一份 —— 将来任何修补都得两地各改一次，
  漏一处就是"C11 修好了、C12 还带着"；②**D6** `ApiClient` 只包装了"收响应头"那一相位的取消，
  **正文复制 / 字符串读取**相位的 `TaskCanceledException` 裸奔穿出 → 违反"永不抛应用失败式异常"，
  服务层看不见、不走 `CleanupStaged`，`SupportFiles` 里留下 `*.staged`。
- **改 5 个源文件 + 2 个新增**：新增 `src/Client/Storage/AtomicReplace.cs`（**唯一**的
  `BackupName` / `ResolveBackupPath` / `ReplaceWithBackup` / `TryDeleteFile` + `BackupCollision` 枚举）；
  两个物理实现各自缩成一行转发；`DataPackageApplyService.BackupInfix` 变转发常量、备份名解析**挪进 try**
  （策略 `Fail` 在这里抛 IO，放 try 外就会重演 D6 那类"穿出 ApplyAsync"）；
  `ConfigSynthesisService.NextBackupPath` 委托（策略 `Suffix`）；`ApiClient` 抽出 `CopyResponseBodyAsync`
  给两个下载方法共用，正文相位的取消归一成 `ApiException`，消费者取消仍原样上抛。
- **策略差异一字未改**（故意的）：数据落地 `BackupCollision.Fail`（响亮失败、绝不覆盖/删别人的备份）、
  配置合成 `BackupCollision.Suffix`（顺延 `-2`/`-3`）。策略是**必填参数**（无默认值），两处调用点各自显式传值。
- **既有断言一条未动**：`git diff -U0` 对测试文件的删除行 = **0**（236 增 / 0 删），13 条新用例纯追加。
- **证据**：`.scratch/evidence/C20.md`；收口命令与退出码：
  `dotnet build … -t:Rebuild` → 0（0 错 0 警）、`Server.Tests.dll` → 0（**85/0**，一分不差）、
  `Client.Tests.dll` → 0（**311/0**，基线 299 → **+12**）；原始输出 `C20-closure3-*.log`
  （`closure2-*` 是审查第 1 轮后的同数复跑：85/0、311/0 —— 两个相同数字）。
- **变异检验（3 条，全部命中）**：M1（数据策略改 `Suffix`）→ C12 的
  `AC5_backup_name_collision_fails_loudly_and_keeps_the_existing_backup` 红（`Expected FailedWrite, Actual Applied`）；
  M2（配置策略改 `Fail`）→ 3 条 T5 用例红（`FailedSynthesis` 而非 `Applied`）；
  M3（摘掉正文相位的"调用方取消"filter）→ `AC3_caller_cancellation_still_propagates_unchanged` 红（`实得 ApiException`）。
- **独立 code-review（fresh eyes）**：**0 条 MUST-FIX**，2 条 SHOULD-FIX + 3 条 NIT **全部修掉并复跑**。
  最有价值的一条：`ApiClient` 里仍有**第三份** `TryDeleteFile`，而且比抽出来的那份**更弱**（不清只读属性），
  而我的源码守卫只扫两个物理实现 —— 等于"守卫在一条假陈述上是绿的"。另一条：`SendAsync` 仍是窄 filter，
  而它被 `ResponseContentRead` 调用（正文读取在它内部）→ 清单/状态路径仍留着 D6 同一个洞。
  **两条都不是运行时 bug，都是"抽取没抽干净 / 守卫谎报"** —— 正是本票要治的病本身。
- **一条方法学教训（写进证据 §9 残留风险 2）**：新增用例的第一版有三条是"看着绿、其实钉不住"
  （断言被无关路径满足 / 分不清异常来自哪个相位 / 消息挂错断言）。其中 M3 那条是**先被审查者指出、
  补强用例之后**才拦住的 —— 与 C19 那条 must-fix 同源，说明"变异检验"必须对**新用例**也跑一遍。
- **没做**：C21（`single-state-read`，批的**末点**）留给下一会话；本批**仍未 push**（批末一次推 + 核 CI）。

## C21 已收口（BATCH-1 第 5 票 **= 批末**，一周期不再读三次 `/api/state`）

- **病**：一次更新周期读 **3 次** `GET /api/state` —— 安装步 1 + 配置/数据两步共用 1（C14）+ 配置包下载
  **内部又 1**（C11 的设计：期望 sha 只能来自"服务器当前状态"）。弱网下是三次超时风险。
- **解法（票面口径，不是退回"用调用方手里的 sha"）**：把"读 state"的责任上移给**已经读过 state 的调用方** ——
  `ApiClient.DownloadConfigPackageAsync` 的入参由 `Guid packageId` 改成 **`ConfigOption option`**（id + 名字 +
  声明 sha256 整份下来 = 同一快照里那个条目），**删除内部那次 `GetStateAsync`**；`ConfigApplyService` 把
  `selected` 原样递下去（签名不变）。校验源仍是"服务器声明的 sha256"，只是不再多一次 HTTP 往返。
- **改 2 个源文件 + 3 个测试文件**：`ApiClient.cs`（入口 + 文档）、`ConfigApplyService.cs`（转发 + 调用契约文档）；
  `ConfigApplyTests.cs`（5 处）、`UpdateCycleWiringTests.cs`（+2 条）、**新增** `SingleStateReadTests.cs`（3 条）。
  `CopyResponseBodyAsync`（C20 的正文相位）**一字未动** —— 不许把 C20 的抽取拆回两份。
- **既有断言改 5 处，方向全部更严或仅换签名**（逐条点名在证据 §4）：`== 2 → == 1`、`>= 2 → == 1`、
  新增"请求目标集合逐字相等"、AC1 用例改名（`…state_configs…` → `…given_snapshot…`）。
  **没有一条从精确退成宽松。**
- **证据**：`.scratch/evidence/C21.md`；计划 `.scratch/plans/C21.md`；收口命令与退出码：
  `dotnet build … -t:Rebuild` → 0（0 错 0 警）、`Server.Tests.dll` → 0（**85/0**，一分不差）、
  `Client.Tests.dll` → 0（**316/0**，基线 311 → **+5**）；原始输出 `C21-closure3-*.log`
  （`closure`/`closure2` 是前两轮同数复跑：85/0、316/0 —— 三个相同数字）。
- **红相与变异检验**：改前先写 AC1/AC4 用例 → **311 过 2 败**（`Actual:<2>`，日志直接打出
  `实得请求：/api/state, /api/state, …`）；**M1**（插回一次多余 state 读取）→ **9 条红**；
  **M2**（校验源换回"重新查一次状态"）→ **8 条红**，钉子用例的失败原话是
  `No exception thrown. ConfigPackageChecksumException exception was expected`（= 旧快照该失败却静默通过）。
  两次变异均已回退。
- **独立 code-review（fresh eyes）**：`ready after fixes`，**0 must-fix**、2 should-fix、3 note。
  两条 should-fix 都不在代码里：①AC1 的口径收窄**必须由 human 拍板**；②证据文件当时还不存在、票面清单漏了 2 项 ——
  **均已补**（本文件 + `.scratch/evidence/C21.md` + `tickets/README.md` 的 C17–C21 状态一并改成真实状态）。
  三条 note 全是我**文档写过了头**（"本层仍拒 `configs[]` 不在的包" / "调用方无法只换 sha" / "快照旧必失败"），
  已按真实边界改写 —— 与 C19/C20 同一类病：**守卫/陈述写在假前提上**。
- **须 human 拍板的一条账（批末闸门要问）**：AC1 字面写"完整周期 = 1"，实测**配置+数据两步 = 1**，
  含真安装步的整周期 **3 → 2**（安装步那次读取在 `src/Client/Installer/**`，**不在本票触摸集内**，
  且它是冻结/程序包判定的唯一出处）。**在票面自己的触摸集内，"2"就是下界**。若 human 要求必须含安装步，
  正解是**开新票**（把 state 快照喂给安装步），不是在本票硬凑数字。
- **没做**：不碰 `Installer/**`、`Storage/AtomicReplace.cs`、C19 去重块、`Data/**`、`Shared/**`、`Server/**`；
  不改任何结局词表与 `--check` 行；不加包。**本批仍未 push**（等批末汇总确认后一次推）。

## 明天开工第一件事（下一会话照此执行）

0. **先处理批末闸门（本批唯一未完成动作）**：BATCH-1 五票已全部收口，**等 human 确认 `.scratch/batch-state.md`
   的批末汇总**，然后**一次推送** `f86fe02..HEAD`（8 个提交：3 个 docs + C17/C18/C19/C20/C21）并核远程 CI 绿。
   还有一条**要 human 拍板的账**：C21 的 AC1 口径收窄（配置+数据两步 = 1；含真安装步整周期 3 → 2）——
   若 human 要求"完整周期必须 = 1"，正解是**开新票**（把 state 快照喂给安装步），不是改 C21。
1. **开新会话**，先读本文件 + `CONTEXT.md` + **`AGENTS.md`**（权威环境约定）+ `tickets/README.md`，再核对 `git log --oneline -3` 与工作区是否干净。
   正确快照：`git status` **为空**；`git log` 顶部是 C21 的收口提交（批末推送后会变成 `f86fe02..HEAD` 已推、本地 = 远程）。
2. **下一步候选**（都要 human 指派）：**C15（主窗配置下拉 + 状态呈现，D22 留给它）**；
   另有 `.scratch/issues/I4-c14-followups.md` 的 TICKET-1（需 human 拍板日志行格式）与**可能的 TICKET-3**
   （= C21 的 AC1 口径缺口：让安装步也共用 state 快照 —— 只有 human 要求时开票）；
   与 `.scratch/issues/I2-c12-followups.md` 的 D1–D6（**D1 需 human 拍板**：空数据包清单该算成功还是失败）。
3. **派活前先跑票面体检**：`powershell -File dsh\tools\check-ticket.ps1 -Ticket tickets\<票>.md`（要新建的路径用 `-ExpectNew` —— **传单个通配符**，这个 bash 包装层传逗号数组不可靠）。
4. **正式票**：T0–T15 + C1 + C8 + C9 + C11 + C12 + C13 + C14 + C16 全部收口。
5. 看门狗：`powershell -File dsh\tools\watch-agents.ps1 -Watch <票>.md -MaxMinutes 45`（**只看日志里 `WATCHDOG_EXIT=` 那行**）。

**更新时间**：2026-12-01（BATCH-1 五票全部收口；**批末闸门待 human 确认后一次推送**）

**阶段**：v0.2 完成 / v0.3 未开　**HEAD**：本批本地提交（C17/C18/C19/C20/C21 全部收口，**均未推送**）；**最后一次推送** = `f86fe02`

## v0.1.0 已发布（C10）—— 源码 + GitHub Release

| 项 | 值 |
|---|---|
| 仓库 | https://github.com/Xixixiao2007/Club-N1MM-SYNC（public，MIT） |
| Release | https://github.com/Xixixiao2007/Club-N1MM-SYNC/releases/tag/v0.1.0 |
| 资产 | `ClubN1MM-server-v0.1.0-win-x64.zip`(172290 B, `d32fc114…4c162`)、`ClubN1MM-client-v0.1.0-win-x64.zip`(199108 B, `b28c98ce…5863b`)、`SHA256SUMS.txt` —— 回读 digest 与本地逐个一致 |
| 形态 | **框架依赖**发布（构建机离线拿不到 self-contained 的 runtime pack）：服务器需 .NET 8 ASP.NET Core Runtime，客户端需 .NET 8 Desktop Runtime |
| 冒烟 | 本机实测：起服务端 → 打印管理员邀请码 → `POST /api/enroll` 201/200（role=admin, can_upload=true）→ 带令牌 `GET /api/state` 200 |

**本机网络事实（下次发版直接用，别再试错）**：
- `api.github.com` **直连通**（走代理反而失败）；`github.com:443` **只有走代理才通**（本机代理端口 22545，由注册表 `ProxyServer` 现查）。
- **Git Data API 不能在空仓库建 blob/tree/commit**（409 `Git Repository is empty`）→ 新仓库首次推送只能走 `git push`。
- git 的 `http.https://github.com/.proxy`（**url 作用域**）优先级高于 `http.proxy`；全局 `.gitconfig` 里钉的是旧端口 9876，直接改 `http.proxy` 不生效。
- 沙箱内凭据助手（manager/wincred）必失败（`sh -c` 建命名管道被拒）→ 用 `http.extraHeader` 注入 Basic（`x-access-token:<PAT>`）。
- 脚本：`dsh/tools/gh_push_git.py`（推送）、`gh_release.py`（建 Release + 上传资产 + 回读）、`gh_ci_wait.py`（等 CI 结论）。

## 下一步（v0.2 待办，按阻塞顺序）

1. ~~**配置包下载 + 合成接线**~~ → **已收口（C11）**。
2. ~~**客户端消费数据包**（C7）~~ → **已收口（C12）**：`DataPackageApplyService` 把 `MASTER.SCP`/`wl_cty.dat` 落到 `UserDir\SupportFiles\`。
3. ~~**共享层制作链路**~~ → **已收口（C13）**：`--export-shared` 导出时按白名单剥离个人项与凭据。
4. 界面文案（C6）与定时数据刷新（C4）
5. **数据包/配置包的 UI 与 `--check` 接线**（C11 与 C12 都只交付了"可被调用的能力"，两个服务目前生产端零调用方 —— 与 C11 之前合成器的病同形）
6. `.scratch/issues/I2-c12-followups.md` 的 D1–D6（C12 审查债务；D1 需 human 拍板）

## 已完成（27 项，服务端 85 + 客户端 316 = 401 条测试全绿）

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
| **C8** | **音频/设备类键归个人层（模式匹配）** | **`8af4225`** | **85** | **214** |
| **C9** | **音频键按实测键名归个人层（决策 A）** | **见 git log** | **85** | **216** |
| **C11** | **配置包下载 + 合成接线（v0.2 第一票）** | **`25eac30`** | **85** | **229** |
| **C12** | **客户端消费数据包（cty / MASTER.SCP 落地）** | **`8c1d589`** | **85** | **245** |
| **C13** | **共享层导出（剥离个人项与凭据）** | **见 git log（未 push）** | **85** | **271** |
| **C14** | **更新周期接线（配置/数据落地真正被调用）** | **见 git log（未 push）** | **85** | **288** |
| **C17** | **空数据包 → `RefusedEmptyPackage`（D23）** | **`fe92b93`（未 push）** | **85** | **291** |
| **C18** | **`update-check.log` 同行追加两步（D24）** | **`80db612`（未 push）** | **85** | **294** |
| **C19** | **数据落地三条债务（D2/D4/D5）** | **`cf0b64e`（未 push）** | **85** | **299** |
| **C20** | **抽公共原子替换（D3）+ 取消异常（D6）** | **`0b8de7e`（未 push）** | **85** | **311** |
| **C21** | **一周期不再读三次 `/api/state`（批末点）** | **本批末票（未 push）** | **85** | **316** |
| R1 | 数据源调研 | — | — | — |
| 决策 | T5 两轮前置调查 + 三个产品决策定稿；四条后续决策 | `7c8d89f` `516e157` `523e6ce` `7024d5d` | — | — |

## 指挥模式交付的 9 张票，全部经 Lead 独立复算

| 票 | 强制全量重建 | 服务端 | 客户端 |
|---|---|---|---|
| T11 | 0 警 0 错 | 50/0 | — |
| T6 | 0 警 0 错 | 67/0 | 116/0 |
| T12 | 0 警 0 错 | 67/0 | 130/0（+ 真进程 `--check` 退出码 2 实测） |
| T13 | 0 警 0 错 | 67/0 | 155/0 |
| T14 | 0 警 0 错 | 70/0 | 162/0 |
| T15 | 0 警 0 错 | 70/0 | 178/0 |
| T5 | 0 警 0 错 | 70/0 | 206/0（两次复算：修缺陷前 204，收口 206） |
| C1 | 0 警 0 错 | 85/0 | 206/0 |
| **C8** | **0 警 0 错** | **85/0** | **214/0**（红相 210/4，缺规则该红的 4 条确实红） |

## C14 已收口 —— 更新周期接线（**v0.2 第四票，未 push**）

C11 与 C12 交付的是"可被调用的完整能力"，但**生产端零调用方** —— 与 C11 之前配置合成器同一个病。
本票把两步接进真实更新周期，于是"配置与数据自动保持最新"在成员机上第一次真的会发生。

- 接线：`UpdateCycle` 里加 `install → config → data` 三步编排；两步经新类 `ConfigDataSteps`
  接到**同一个** `ApiClient`（令牌/地址只装配一次）。两步**共用一次** `/api/state`（懒取 + 失败缓存）。
- 步骤注入点：`UpdateSession` **追加**两个可选委托（既有 2 参调用点零改动）；
  `UpdateCycleOutcome` 追加 `Config` / `Data` 两个字段（3 参构造仍可用 → `UpdateCheckLogTests` 未被牵连）。
- **冻结边界是结构性的**：`UpdateCycle` 里**没有任何 freeze 分支**（D21）。冻结仍只由
  `ProgramInstallService` 判；它返回 `Skipped/Frozen` 之后两步照常执行 —— 由一条真端到端用例钉住
  （真冻结状态 + 真安装链 + 断言本机 ini 与 `SupportFiles\master.scp` 真被写）。
- **结局词表不新造**：服务跑了的名字原样借自 `ConfigApplyStatus`/`DataPackageApplyStatus`；
  只有"没跑"这一态用 `UpdateStepSkipReason`（`Skipped`/`NotOffered`/`NotEnrolled`/`CheckFailed`/`NotWired`），
  并有一条用例钉死**两套词表不相交**（否则 `config: Skipped` 分不清来源）。
- `ClientSettings` 加 `Guid? SelectedConfigPackageId`（落盘 `selected_config_package_id`）。
- `--check` stdout 末尾追加 `config: <name>` / `data: <name>`；**既有三行与退出码语义一字不动**。
- 客户端 **271 → 288**（+17），服务端 85 不变；强制全量重建 0 警 0 错；两遍 288/0。
- **变异检验**：M1（让冻结去阻断两步）→ 只有 AC2 那条红（285/1）；
  M2（已下架时改选服务器给的配置）→ AC3 + 依赖它的共用 state 那条红（284/2）。
- **两条须 human 知道的账**：①AC1 × AC5 在"检查没做成"角落的收窄（AC5 不许改既有断言，见证据 §偏离 2）；
  ②`SelectedConfigPackageId` 生产端暂无写入方 → 生产上配置步会一直是 `config: Skipped`，等 C15 接 UI。
- 审查 0 must-fix，2 条本票外债务 → `.scratch/issues/I4-c14-followups.md`（TICKET-1 需 human 拍板日志行格式）。
- 证据：`.scratch/evidence/C14.md`；计划 `.scratch/plans/C14.md`；原始输出 `C14-*.log`（10 份）。

## C13 已收口 —— 共享层导出（**v0.2 第三票，未 push**）

T5 只保证"密码不传播、不记录"，**不保证共享层文件本身干净**。本票让"传出去的那份"天然干净。

- 新增 `src/Client/Config/{SharedLayerExporter,SharedLayerExportResult,SharedLayerExportRunner}.cs`
  + `Program.cs` 一支（排在 WinForms 之前）+ `tests/Client.Tests/SharedLayerExportTests.cs`（26 条）。
- **剥离判据唯一**：只问 `N1mmIniWhitelist.IsPersonal || IsCredential`，**没有第二份黑名单**。
  用例为白名单**每一条规则**造 witness（`*`→`Z`）证明"自动跟随"，不是手抄名单。
- **逐字节保真**靠 `IniDocument` 行模型：段序/键序/注释/空行/`=` 两侧空格原样；期望文本**手写**。
  段内键全剥离 → 段头一并删除；**本来 0 键的段原样保留**（AC5 字面读法，真机上就有这种段）。
- **输出已存在 → 响亮拒绝**（不覆盖、不删除）；落地 = 同目录临时文件 + 原子改名。
- 客户端 **245 → 271**（+26），服务端 85 不变；强制全量重建 0 警 0 错；两遍 271/0（两个相同数字）。
- 真机冒烟：`--export-shared` 退出码 0，`KEPT=1 STRIPPED=78`（真机 ini 实测 43 段/79 键，算术自洽）。
- 独立 code-review：**ready / 0 must-fix**，4 条 ticket → `.scratch/issues/I3-c13-followups.md`。
  **TICKET-1 需 human 拍板**（导出侧没有"下限闸"：本机产物只有 1 个键，而成员侧合成会把缺的键删掉）。
- 证据：`.scratch/evidence/C13.md`；计划 `.scratch/plans/C13.md`；原始输出 `C13-*.log`（含红相/变异体/探针）。

## C12 已收口 —— 客户端消费数据包（`8c1d589`，**v0.2 第二票，未 push**）

服务端从 C1 起就能按版本下发数据，但客户端**零引用** —— 本票把"数据包真正生效"的最后一段接上。

- **第零步（先取证再动手）**：`wl_cty.dat` / `master.scp` 的落点是 **`<UserDir>\SupportFiles\`**，
  三条独立证据（真目录各恰好一份 / exe 内置帮助文本写死 `...\N1MM Logger+\SupportFiles` +
  专用属性 `get_FolderPathUserSupportFiles` / RevisionHistory 记载 N1MM 自己"new master.scp is downloaded"），
  两文件时间戳 = 本机首运行 N1MM 的时刻。证据 `.scratch/evidence/C12-data-landing.md`。
- 新增 `src/Client/Data/**` 5 个文件：落点表（数据即事实）、结局枚举、文件边界 `IDataFileSystem` 与真实现、
  编排服务。`ApiClient` 加 `GetDataPackageFilesAsync` / `DownloadPackageFileAsync`（流式 + `<dest>.<guid>.part` + 校验后 `Move`）。
- **两阶段**：先全部下到暂存位并校验，再逐个备份 + `Move(overwrite:true)` 原子替换 → 任何下载/校验失败都不动落点。
- 白名单外文件名整包拒绝并报"未知数据文件"（上传通道 = 不可信输入，这是安全边界）。
- **客户端 229 → 245**（+16），服务端 85 不变；强制全量重建 0 警 0 错。
- 独立 code-review 抓到 3 条 must-fix：**最有价值的一条**是"AC4 用例只篡改第一个成员，抓不到边下边替"
  → 补用例 + **外科变异证明它能红**（变异体下旧用例仍 PASS、新用例 FAIL）。
- 审查另有 6 条本票外债务 → `.scratch/issues/I2-c12-followups.md`（D1 空清单语义需 human 拍板）。
- 证据：`.scratch/evidence/C12.md`；计划 `.scratch/plans/C12.md`；原始输出 `C12-*.log`。

## C11 已收口 —— 配置包下载 + 合成接线（**v0.2 第一票，未 push**）

合成器第一次有了生产调用方：`ConfigSynthesisService` 从 T5 起**零调用方**，本票把"下载 → 校验 → 合成"接成一条线。

- 新增 `ApiClient.DownloadConfigPackageAsync(packageId, dest, ct)`：流式写 `<dest>.<guid>.part`，按
  **`/api/state` 的 `configs[].sha256`** 校验（票面签名没给 sha 参数，所以期望值只能取自服务器当前状态），
  通过才 `File.Move(overwrite:true)`；失败/取消都删临时文件。
- 新增 `ConfigApplyService` + 七个结局（`Applied` / `RefusedNotInstalled` / `RefusedN1mmRunning` /
  `RefusedSynthesis`（带合成器原因）/ `FailedDownload` / `FailedChecksum` / `FailedSynthesis`）。
- **顺序即纪律**：无 UserDir、N1MM 运行中两项判定都排在**下载之前** → 被拒绝时连缓存目录都不会被建（AC4）。
- 缓存 `<sha256>.ini` 在 `%LOCALAPPDATA%\ClubN1MM\cache\config`；命中也要**重算哈希**，第二次调用 **0 次 HTTP**。
- 客户端 **216 → 229**（+13），服务端 85 不变；强制全量重建 0 警 0 错。
- 代价：缓存未命中时多一次 `/api/state` 往返；正文读取无客户端超时（残留风险，见证据）。
- **仍未接 UI / `--check`**：本票交付"可被调用的完整能力 + 证明它对的用例"，按钮要等 C13。
- 证据：`.scratch/evidence/C11.md`；计划 `.scratch/plans/C11.md`；原始输出 `C11-*.log`（8 份）。

## C9 已收口 —— 音频取证翻了案（**键名一直在程序里**）

human 一句「网上查查呢」触发的复核：**C8 的「取证不可得」是方法漏洞，不是客观限制**。

- 真源：`N1MMLogger.net.exe` 内嵌 `段,键, 默认值` **配置目录 1831 条**，音频/设备 **55 个 (段,键)**。
  抽取脚本 `dsh/tools/n1mm-catalog-dump.py`（不入 git）；**交叉验证**：目录有 `Other,LastVersionExecuted, 0.0.0`，
  真机 ini 正是 `[Other]LastVersionExecuted=1.0.11469.0`。
- 决策（human Q21 = **A**）：**全部音频/设备键归个人层**（含 `Audio Type Option` 的 SO1V/SO2V 拓扑、音量、录音电平、`API String`）。
- 实现：新增 **4 条模式规则**（`*Sound*` / `*Volume*` / `*Recording*` / `[Other] API *String*`）—— C8 漏掉的正是
  带空格的 `TX Sound Card`、`Sound Level`、`Volume Level`、`Recording Mic* Level`、`SO2R Sound Control` 等。
- 客户端 **214 → 216**（+2：`Audio_AC7_*` 55 项清单驱动 + `Audio_AC8_*` 大小写）；服务端 85 不变；强制全量重建 0 警 0 错。
- 证据：`.scratch/evidence/C9.md`；清单 `.scratch/evidence/C9-catalog-audio-keys.txt`；
  `audio-config-inventory.md` 已加「结论作废」头（原文保留）。

## C8 已收口 —— 音频键归个人层（**只圈类、不猜键名**）

human 决策：「音频键按道理应该归个人」；同日确认取证不可得（「音频取证取不了」「我没有用过」）。

- 白名单 +7 条规则：`*`+`*Audio*`/`*MuteMic*`/`*Codec*`/`*Mixer*`/`*Soundcard*`/`*DeviceNumber*`，
  以及显式 `Configurer`+`Letters File Path`（机器路径）。规则数 **38 → 45**。
- **没有猜任何具体键名**：靠模式圈类（T5 的抗漂移机制），因为键名没有实测依据。
- **反例钉住误吞**：`Contest Type`/`DXLog Name`/`MultiOpMode`/`RTCEnable`/`DigitalMode`/`Digiwindowfont`
  以及哨兵 `Digiwindowfontsize`/`DigiRXBackcolor` **仍归共享层**。
- 客户端 **206 → 214**（+8），服务端 85 不变；探针 `RULES=45 / WHITELIST_MATCHED=192`（后者不变是对的：
  参考机本来就没有音频类键）。
- 证据：`.scratch/evidence/C8.md`；取证经过与"为什么不可得"：`.scratch/evidence/audio-config-inventory.md`。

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
6. **音频键归个人层**（2026-11-03，本会话）—— **已实现为 C8**：`*Audio*`/`*MuteMic*`/`*Codec*`/`*Mixer*`/
   `*Soundcard*`/`*DeviceNumber*` + `[Configurer] Letters File Path`；只圈类、不猜键名（取证不可得）。

## 其余候选（都诊断好了，**未开票，需 human 指派**）

| # | 缺口 | 严重度 |
|---|---|---|
| ~~**C7**~~ | ~~客户端消费数据包~~ → **已由 C12 关闭**（服务层 + 白名单 + 备份/原子替换 + 16 条用例；**仍未接 UI/`--check`**） | 已关闭 |
| C4 | 数据刷新无定时检查（`RefreshAllAsync` 无调用方；只能管理员手动打端点） | 中 |
| C6 | UI 弹窗/文案未做（T6/T12/T15 的消息文案已备好；T5 的合成结局也待接） | 中 |
| 新 | **配置包下载 + 合成接线**：T5 的合成器**生产端零调用**，配置包也没有下载方法 —— 没有这张，`D6/D7` 的承诺在成员机器上等于不存在 | **高** |
| 新 | **共享层制作链路**：T5 只保证密码不传播/不记录，不保证**共享层文件本身干净**（管理员导出时仍可能带密码）；**音频键剥离**（C8 已让本机不被覆盖，但导出侧仍可能带上去）也归这张 | 中 |
| 新 | **T5 残留风险 1**：版本漂移只护"全灭"不护"部分改名"——建议加"命中数低于历史均值告警" | 低 |
| 新 | **C1 残留风险**：`/download` 对 `kind=data` 从 500 变 409 是**契约变更**；外部集成若有需改走 `/files` | 低 |
| 新 | ~~**C8 覆盖上限**~~ → **已由 C9 关闭**（键名实测可读，不再依赖"配过声卡的机器"） | 已关闭 |

## 未开始 / 阻塞

| 项 | 状态 |
|---|---|
| 正式票 | **全部完成**（T0–T15 + C1 + C8 + C9）。 |
| **真机验收的统一前置** | human 2026-11-03 确认「**我没用过 N1MM**」→ 本机 ini 仍是首运行骨架。**任何真机判断（T5 合成验收、C8 音频键名复查）都先需要有人真的用一次 N1MM**（选一次声卡/串口/电台、输一次呼号、正常退出）。这一步只有 human 能做。 |
| `docs/adr/` | **已建**（`docs/adr/README.md`：说明什么该写成 ADR）。 |
| `docs/agents/issue-tracker.md` | 仍不存在（engineering-skill setup 未跑）。**不阻塞**：票落在 `tickets/` 够用；AGENTS.md 已如实说明由 setup 在首次使用时生成。 |
| 音频键名取证 | **已结案（不可得）**：`.scratch/evidence/audio-config-inventory.md`。这不是待办，是当前条件下不可解。 |

## 环境资产（retro 落地）

- **`AGENTS.md`**：本机验证命令唯一形态、三条硬禁令、票的纪律（含"计划门先做原语探针"、"交接校验节填实数"）、
  以及 T5 新增三条硬事实（`ReplaceFile` 被拒 / PS 5.1 是 .NET Framework / 真机 ini 名带空格）。
- **`dsh/tools/check-ticket.ps1`**（`dsh/` 不入 git）：票面体检；`dotnet test` 行在同票给出正确三条命令时降为 WARN；
  `-IniProbe <真实 ini>` 跑白名单覆盖率（只输出计数，规则副本须与 `N1mmIniWhitelist.cs` 同步）。
- **`dsh/tools/watch-agents.ps1`**：看门狗（盯 `.scratch/evidence/<票>.md` + storm + idle + 超时）。
- **`dsh/tools/n1mm-audio-strings.ps1`** / **`n1mm-config-catalog-probe.ps1`**（不入 git）：只读二进制扫描 ——
  能把 N1MM 内嵌的 `段,键, 默认值` 配置目录打出来。**下次要查"这个配置项叫什么"，先跑它，不要先猜**。
- **`.scratch/evidence/audio-config-inventory.md`**：音频取证结案（已确知什么 / 明确不可得什么 / 复现命令）。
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
10. ★★ **别用 PowerShell 往返改 UTF-8 源码**：`Get-Content -Raw` + `Set-Content` 会按 GBK 读坏中文注释（实测把一条
    Python 注释变成乱码、还吞掉换行 → `IndentationError`）。改文件只用 read/write/edit 工具。
11. ★★ `Select-Object -First N` 会**提前终止上游管道** → 同一命令里 `Tee-Object` 写的日志被截断
    （实测：测试日志只到第 12 条失败，尾部"合计"行消失，于是总数凭空少了）。抓日志先 `| Out-File <log>`，
    再单独读文件取摘要。
12. ★★ **仅大小写不同的 `File.Move(src, dst, overwrite:true)` 会成功，并把目录项改成 dst 的拼写**
    （`MoveFileEx(REPLACE_EXISTING)`，本机探针实测）。要"不改用户文件名"，就先按大小写不敏感找到既有路径再替换。
13. ★ `File.Copy(dst, overwrite:false)` 走 Win32 `CopyFileW(bFailIfExists=TRUE)`：目标存在时返回 0（ERROR_FILE_EXISTS=80），
    且**不动既有文件**。而 Python 的 `shutil.copyfile` **不是**同一原语（会截断）—— 拿它当探针会得出相反结论。
14. ★★ **同一个 `File.Copy(..., overwrite:false)` 在两个运行时行为不同**（C13 探针实测，`.scratch/evidence/C13-probe.log`）：
    .NET 8 返回 `false` 且保留目标；PS 5.1（.NET Framework）**抛 `IOException`**（"Cannot create a file when that file already exists"）。
    两参 `File.Move(src, dst)` 在两个运行时都**响亮失败且不动目标**。
    → 再次印证第 7 条：PS 探针不能给 .NET 8 背书；要看 .NET 8 真实行为，**写一条测试**。
