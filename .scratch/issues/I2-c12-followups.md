# I2 —— C12 代码审查留下的本票外债务（Bucket B）

**发现时间**：2026-12-01（C12 实现会话的独立 code-review）
**级别**：Bucket B（不阻塞 C12 收口；C12 已用 245/0 + 强制全量重建收口）
**来源**：独立审查者（fresh-eyes subagent）对 `src/Client/Data/**` + `ApiClient` 新方法的两轴审查；
三条 must-fix（F1/F2/F3）已在 C12 内修掉并验证，下面是**不在本票触摸集内**的发现。

## D1 —— 空清单返回 `Applied` 的语义（需要 human 拍板）

- **现状**：`kind=data` 却零成员（C1 残留风险 2）时，C12 返回 `Applied` + 消息"清单为空"，
  不建目录、不动盘（`AC2_apply_with_an_empty_manifest_touches_nothing` 钉住）。
- **问题**：`IsApplied` 的语义是"已与数据包一致"，所以返回 true 自洽；但将来接 `--check` / UI 时，
  按 `IsApplied` 分支会显示"已是最新"，而磁盘上一个字节都没写。
- **要拍的是**：(a) 维持 `Applied`（本机确实与这个包一致）；(b) 改为 `FailedDownload`（登记不一致）；
  (c) 新增 `RefusedEmptyPackage`（会改 AC7 钉住的词汇表）。
- **为什么不在 C12 决定**：改词汇表是产品契约变更，不是机械修改。

## D2 —— "首次落地、目标文件不存在"这条分支没有用例

- **位置**：`DataPackageApplyService`（`backupPath` 为 null 的分支）+ `PhysicalDataFileSystem.Replace`。
- **现状**：全部 16 条用例都用 `DataLayout.Create(withExistingFiles: true)`。
- **风险**：若哪天有人把"旧文件存在才备份"改成"总是算备份路径"，`File.Copy` 会对不存在的目标抛异常 →
  每次落地都 `FailedWrite`。**今天没有任何测试会红**，而这条分支是"新机器 / 用户删过数据文件"的必经路。
- **最小修法**：加一条 `AC5_first_landing_has_no_backup`（`withExistingFiles: false` → `Applied`、
  两文件内容正确、`Files.All(f => f.BackupPath is null)`、`*.bak-*` 为 0）。

## D3 —— "备份 + 原子替换"与"备份命名"各被编码了两处

- **位置**：`PhysicalDataFileSystem.Replace` 与 `PhysicalConfigFileSystem.Replace`（逐字同源）；
  备份名格式 `.bak-<yyyyMMddHHmmss>` 在 `DataPackageApplyService` 与 `ConfigSynthesisService` 各一份。
- **风险**：任何未来的修补（只读属性 / UTC 时间戳 / 长路径 / F2 那类"不能删别人的备份"）必须两地各改一次，
  漏一处就是"C11 修好了、C12 还带着"。
- **注意**：**重名策略的差异是故意的且正确** —— T5 顺延 `-2/-3`，C12 响亮失败（AC5 钉住）。要抽的是
  助手函数与命名格式，不是策略。
- **最小修法**：抽 `internal static class AtomicReplace`（`ReplaceWithBackup` + `BackupName` + `TryDeleteFile`），
  命名策略参数化（`onCollision: Fail | Suffix`）。会碰到 T5 的两个文件 → 超出 C12 触摸集。

## D4 —— "不留半个文件"的断言只覆盖 `*.staged`，没覆盖 `*.part`

- **位置**：`DataPackageApplyTests.StagedFiles` 只匹配 `*.staged`；而 `ApiClient` 的临时名是 `<staged>.part`，
  落在同一个 `SupportFiles` 目录里。
- **现状**：`ApiClient` 自己的 catch 会删 `.part`，所以没有现行缺陷；但若那道兜底被改，
  服务层的三条"不留半个文件"用例会**全绿**而目录里多了个 `.part`。
- **最小修法**：助手改成 `JunkFiles(dir)`（`*.staged` + `*.part`），在 AC2/AC4/AC6 处替换。

## D5 —— 清单里出现重复/仅大小写不同的两个成员 → 确定性假失败

- **现状**：白名单按 `OrdinalIgnoreCase` 判定，所以 `MASTER.SCP` 与 `master.scp` 两条都被接受；
  阶段 A 把它们解析到**同一个** `landingPath`，阶段 B 用**同一个**时间戳 → 第二个 `backupPath` 与第一个相同
  → 响亮失败（`FailedWrite`），而文件其实已被第一条更新。
- **当前 C1 契约**只有两个不同的名字，所以还没触发。
- **最小修法**：步骤 ③ 里按 `landingPath` 去重（同目标只保留一条；不同 sha 则整包拒绝）。

## D6 —— 非调用方原因的 `TaskCanceledException` 会穿出 `ApplyAsync`（与 C11 同源）

- **位置**：`ApiClient.DownloadPackageFileAsync` 只在"收响应头"阶段把 `TaskCanceledException` 包成
  `ApiException`；正文复制阶段 / `ReadAsStringAsync` 阶段抛出的取消不包装。服务层只在"我们的令牌已取消"
  时捕获 → 非调用方原因的取消会**直接穿出**（违反"永不抛应用失败式异常"），且不走 `CleanupStaged`，
  在 `SupportFiles` 里留下 `*.staged`。
- **触发面**：`HttpClient.Timeout` 是否伸进正文复制随 .NET 版本而异 —— 我没能给出确定性证据。
- **注意**：`ConfigApplyService`（C11）是同一形状 → 这是共享缺口，不是 C12 的回归。
