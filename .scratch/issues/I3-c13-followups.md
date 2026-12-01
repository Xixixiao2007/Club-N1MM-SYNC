# I3 —— C13 审查留下的本票外债务

> 来源：C13 的独立 code-review（2026-12-01）。结论 **ready / 0 条 must-fix**，
> 以下 4 条 ticket + 4 条 note 都**不在 C13 触摸集内**，按票的纪律不就地修。
> 严重度按"什么时候会咬人"排序，不按代码行数。

---

## TICKET-1（最高优先，**需 human 拍板**）—— 导出侧没有"下限闸"，本机实测产物 `KEPT=1`

- **现状**：`SharedLayerExporter.Export` 只要剥离走完就一律 `Exported`，**没有任何下限**
  （既没有 `KeptKeys == 0` 拒绝，也没有"剥离比例过高"告警）。
- **为什么危险**：下游 `ConfigSynthesisService` 的语义是"**本机独有的非白名单键直接丢弃**"。
  所以"共享层里没有的键" = "成员 ini 里删掉这个键"。
  而本机实测导出正是 `KEPT=1 STRIPPED=78`（`.scratch/evidence/C13.md` §4）——
  这份文件发下去，等于让每个成员的合成"成功丢弃 78 个键"。合成器只拦 `KeyValueCount == 0`，
  1 个键照样过关。
- **这是 spec 决定，不是代码决定**：可选方案（human 选一条）
  1. `KeptKeys == 0` → 拒绝（新增 `Reason.EmptySharedLayer`，镜像合成器的 `WhitelistNotMatched` fail-closed）；
  2. 再加一条"剥离比例 > N%"的告警/确认；
  3. 维持现状，但在 CLI 输出里显式告警"共享层只含 N 个键"。
- **落点**：`SharedLayerExporter.cs`（5 行）+ 1 个 `Reason` 值 + 2 条用例。
- **为什么必须在 C11 分发演示之前有决定**：否则演示本身会演示出"分发即删键"。

## TICKET-2 —— 证据 R3 的措辞错了，且导出没有"N1MM 未运行"的闸

- **措辞错**：C13 证据原写"读到半份的后果是被剥离判定为'无个人项'的键原样留下"。
  真实后果是**键整个不在输出里**（半份读 → 那半段的键根本没被读进 `IniDocument`）→
  按 TICKET-1 的机制同样是"分发即删键"。已在证据里改正（本次一并修）。
- **闸**：`SharedLayerExportRunner` 全程不看 N1MM 是否在运行；`IN1mmProcessChecker` 仓库里现成
  （`ConfigSynthesisService` 就在用）。加不加是决定项，实现是 runner 里 5 行。
- **先要一条证据**：N1MM 写 ini 是"原地截断重写"还是"写临时再改名"，决定半份读是否可能。
  探针：N1MM 运行时反复读 + 算 hash，同时改一个设置触发落盘，看是否出现"键数变少但不是 0"的中间态。

## TICKET-3 —— AC6 的"绝不覆盖"由**检查**承担，不由**原语**承担（1 行可修）

- `SharedLayerExporter.cs` 的存在性检查与 `Replace`（= `File.Move(..., overwrite: true)`）之间，
  隔着**一次完整的临时文件写**（毫秒级），不是"一瞬"。
- 具体会坏：脚本连跑两次同一命令 → 两个进程都过检查、都写自己的临时文件、都 `Move(overwrite:true)` →
  后完成的静默替换前一个，**两个都报 `Exported` / 退出码 0**。AC6 的原话是"绝不覆盖既有文件"。
- **最小修法**：`PhysicalConfigFileSystem.Replace` 里 `backupPath is null` 那一支改用**两参**
  `File.Move(source, destination)` —— 目标存在时它**响亮失败且不动目标**（C13 探针已证，
  `.scratch/evidence/C13-probe.log`）。全仓只有导出器传 `null` 备份，故对合成器零影响；
  顺手在 `IConfigFileSystem` 的契约注释里写明"`backupPath: null` = 纯原子新建/改名"。
- **为什么没并进 C13**：落点在触摸集之外（共用原语），且改的是别人依赖的契约。
- **能定案的证据**（先证明再修）：在 `TrackingConfigFileSystem` 上派生一个包装，在 `Replace` 里
  先替测试造出目标文件再委托，断言 `Status != Exported` 且既有内容不变 —— 10 行、确定性、不靠并发。

## TICKET-4 —— "哪份是本机 ini"被编码了两遍

- `SharedLayerExportRunner.FindLocalIni` 与 `ConfigSynthesisService.FindLocalIni` 是同一套探测顺序
  （带空格的 `N1MM Logger.ini` 优先 → `N1MMLogger.ini` 兜底）的两份实现（常量是复用的，**顺序是抄的**）。
- 会坏：将来某票改了合成器的优先级，导出会继续读另一份 → 管理员从陈旧的那份导出，两边静默不同源。
- **修法**：提成静态 helper（或抽 `N1mmIniLocator`），两处都调它。

---

## NOTE（真但无害，各一行）

1. **已在本票处理**：`N1MMLogger.ini` 兜底分支原本无用例 → 已补
   `AC7_cli_reads_the_unspaced_ini_name_when_it_is_the_only_one_present`。
2. **已在本票处理**："白名单改了导出自动跟随"原本是同表达式自证 → 已换成
   `AC2_every_whitelist_rule_strips_its_own_witness_key`（为每条规则造 witness）。
3. **已在本票处理**：段头前出现 `=` 的行（`Section == null`）原本不计入 `KeptKeys`
   → 会让 `KEPT+STRIPPED ≠ 源键数`（证据里"1+78=79 自洽"就假了）。已修 + 用例
   `AC1_key_value_lines_before_any_section_are_kept_and_counted`。
4. **已在本票处理**：`SharedLayerExporter.CreateDefault()` 是死 API → 已删。
5. **不采纳（附理由）**：临时文件后缀用 `.exporting` 而非仓库既有的 `.tmp`。
   审查理由"既有扫描器 `ConfigFileInspection.TempFiles` 只匹配 `*.tmp*`，残留看不见"——
   但那个扫描器只扫 **N1MM 用户目录**（合成场景），导出的临时文件落在**管理员自己选的输出目录**旁，
   两者不是同一个地方；`.exporting` 自解释，且失败路径必清理（`AC1_write_failure_cleans_up_temporary_file` 钉住）。
6. **留作 ticket**：`IConfigFileSystem` 的契约没写 `backupPath: null` 的语义 —— 并入 TICKET-3。
7. **不改，记录**：`Program.Main` 里 `--export-shared out.ini --check` 会**静默跑更新检查**、把导出忽略掉。
   既有分派形态如此、开关本身精确匹配、正路已端到端验过；将来要支持组合开关时这里会咬人。
8. **不改，记录**：凭据规则绑定在 `[Other]` 段名上。若某版 N1MM 把 `Score Reporting Password` 挪段，
   合成器与导出器会**同时**看不见它（同一个权威 = 同一个盲点）。AC2 明令不许写第二份名单，
   所以这是白名单数据的事，不是导出的 bug。
