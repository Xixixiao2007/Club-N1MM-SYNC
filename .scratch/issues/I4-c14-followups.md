# I4 —— C14 审查留下的本票外债务

> 来源：C14 的 code-review（Standards + Spec，2026-12-01）。结论 **ready / 0 条 must-fix**
> （两条审查发现已在票内修掉：步骤词表与服务词表"不相交"的用例、`NotWired` 的可达性用例）。
> 以下 2 条 ticket + 3 条 note **都不在 C14 的触摸集内**，按票的纪律不就地修。
> 严重度按"什么时候会咬人"排序。

---

## TICKET-1（最先咬人）—— `--check` 的落盘日志 `update-check.log` 看不见这两步

- **现状**：C14 把配置/数据两步的结局只打到了 **stdout**（AC4 就是这么写的）。
  而 `UpdateCheckLog.TryAppend(outcome, exitCode)` 的行格式是**恰好四项**
  （`<UTC> status=… reason=… exit=…`），T15 的用例逐字断言了这一行。
- **为什么危险**：这条日志存在的唯一理由就是"后台计划任务跑完没人看 stdout"（T15 AC2 的原话）。
  于是 C14 新接的两步在**唯一的无人值守观测面**上不可见 ——
  "昨晚配置为什么没切/数据为什么没更新"仍然只能靠人手动跑一次 `--check` 看屏。
  **本票交付的承诺（配置/数据自动执行）在观测上是半成品。**
- **这是格式决定，不是代码决定**：可选方案（human 选一条）
  1. 行尾追加两项 `config=<name> data=<name>`（改 T15 那条逐字断言 —— 需 human 点头，因为它是 AC3 的钉子）；
  2. 另起一行（`config=… data=…`），保留原行不动 → 行数语义变化，同样要改断言；
  3. 只在"这一步不是 Applied/Skipped 常态"时追加一行（把噪声压到 0，但行数不再固定）。
- **落点**：`UpdateCheckLog.TryAppend` + `UpdateCheckLogTests` 约 6 条断言 + 2 条新用例。

## TICKET-2 —— 一次完整周期的 `/api/state` 至少 2 次（C11 内部再读一次）

- **现状**：C14 让两步共用一次 `/api/state`（`ConfigDataSteps` 懒取 + 缓存）。
  但 `ApiClient.DownloadConfigPackageAsync` 内部为了拿"当前 sha256"**又拉了一次**
  （C11 的设计：期望值只能来自服务器当前状态，防止调用方拿过期快照）→ 配置缓存未命中时
  **一次周期 3 次状态读取**（步骤 1 + 下载 1 + 数据清单 1）。
- **为什么会疼**：接常驻/高频驱动（D8 未决）后这是纯浪费；弱网下每次都是超时风险。
- **不能就地修的理由**：去掉那次读取就是改 C11 的语义（AC7 明令禁止），
  而且"用调用方手里的 sha"正是 C11 特意否掉的做法。
- **可能的正解**（要设计）：让 `ConfigApplyService` 接受一个"已知且可信的 option"入口
  （由调用方从它刚读过的 state 传入），内部仍按 sha 校验 —— 等于把"读 state"的责任上移给
  已经读过 state 的调用方。会牵动 C11 的 AC1/AC3 用例，需立票。

---

## NOTE-1 —— 冻结 ∩ N1MM 运行中：配置步会被**另一条**规则拒（不是 D21 失效）

D21 说"工具不得因冻结拦配置"，D7 说"N1MM 运行中不改写 ini" —— 两条独立规则。
比赛期间两条同时成立时，配置步返回 `RefusedN1mmRunning`（**不会**写本机 ini），数据步照常。
这是 C11 的既有 fail-closed（**不是**本票缺陷，也**不是** D21 被绕过：
拦它的是 D7 不是冻结）。值得写进运维文档：**比赛期间想换配置，得先关 N1MM。**

## NOTE-2 —— `SelectedConfigPackageId` 生产端暂无写入方

切换配置的主窗下拉是 C15（D22）。在那之前生产上配置步稳定是 `config: Skipped`。
所以本票不等于"成员机会自动换配置" —— 它交付的是"选择一旦存在就生效"的机械可判定路径，
C15 接上 UI 的那天这条路径才开始真的被走。

## NOTE-3 —— `UpdateCycleOutcome` 的 3 参构造仍允许两字段为 null

为不破坏 `UpdateCheckLogTests` 里 `new UpdateCycleOutcome(status, message, install)` 那处构造，
两个新字段是**带默认值的可选参数**。非 null 由三个工厂（`NotEnrolled` / `CheckFailed` /
`FromInstall`）保证，并由 `AC5_*` 三条用例钉住。若将来想让它**类型级**必填，
改动点是那一处测试构造 —— 属于"要不要动 T15 断言"的同一个决定（见 TICKET-1 方案 1）。

## TICKET-3（候选，**只有 human 要求时才开票**）—— 安装步也共用那次 `/api/state` 快照

- **来源**：C21 落地后的**独立 fresh-eyes 审查**（2026-12-01）。审查给出的定论证据：
  C21 的 AC1 字面写"一次**完整**更新周期 `/api/state` = 1"，而 C21 实际交付的是
  **配置 + 数据两步 = 1**；含**真安装步**的整周期是 **2**（`ProgramInstallService.cs:72` 一次 +
  `ConfigDataSteps.cs:128` 一次）。
- **为什么 C21 没做**：安装步那次读取住在 `src/Client/Installer/**`，**不在 C21 的触摸集内**；
  而且它是冻结/程序包判定的唯一出处（D13/T6，`EnsureInstalledAsync` 刻意 internal ——
  公开它就等于给出一条**跳过冻结**的路）。在 C21 票面自己的约束内，"2"就是下界。
- **这条不是 bug**：C21 要治的病（下载层那次重复往返）已经消除；这里剩下的是"整周期还剩两次读取"。
- **若 human 要求"完整周期必须 = 1"**：正解是**开这张票** —— 把本周期那份 `CompositionState` 快照
  也喂给安装步（`EnsureRecommendedInstalledAsync` 增加"已读快照"入口，冻结判定仍只有一份），
  预计牵动 `ProgramInstallService` 的公开入口与十几条既有安装链用例（规模 M）。
- **验收建议**：一条端到端用例断言"含真安装步的整周期 `/api/state` **恰好 1 次**"
  （用真 `LoopbackHttpServer` 计数，与 C21 的 AC1 同口径，但安装步是真的）。
