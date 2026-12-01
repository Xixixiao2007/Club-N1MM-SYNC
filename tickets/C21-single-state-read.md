# C21 — 一次周期不再读三次 `/api/state`（I4-TICKET-2）

- **阻塞边**：C11、C12、C14（均收口）、**C20**（同一批文件先稳定）
- **规模**：M（要设计一个入口，不是机械修改）
- **来源**：`.scratch/issues/I4-c14-followups.md` 的 **TICKET-2**

## 现状（为什么疼）

C14 让配置/数据两步共用一次 `/api/state`（懒取 + 缓存），但 `ApiClient.DownloadConfigPackageAsync`
内部为了拿"服务器当前 sha256"**又拉一次**；配置缓存未命中时，一次周期共 **3 次**状态读取。
接常驻/高频驱动（D8 未决）后是纯浪费，弱网下就是三次超时风险。

## AC（可判定）

1. **计数可测**：`Server.Tests` 的 `LoopbackHttpServer`（或客户端测试侧等价物）记录 `/api/state` 命中次数；
   一条端到端用例断言：**一次完整更新周期（配置缓存未命中 + 数据落地）`/api/state` 请求次数 = 1**。
2. **不得靠"传旧 sha"作弊**：调用方传入的必须是它**刚读到的那次** state 里的 option（同一快照），
   服务内部**仍按 sha 校验**；校验不符时 fail-closed（`FailedDownload` 或既有对应结局）。
3. C11 的 AC1/AC3 相关用例按新入口更新，证据里**逐条列出**改了什么、为什么（这是 C11 语义的显式变更，D__ 尚无决策，故须在票内写清取舍）。
4. 配置缓存**命中**时同样不额外读 state（断言 = 1）。
5. 三条命令全绿（强制 `-t:Rebuild`）；客户端用例数只增不减，服务端 85/0 不变。

## 触摸集

- `src/Client/Api/ApiClient.cs`（`DownloadConfigPackageAsync` 增加"已知 option"入口）
- `src/Client/Config/ConfigApplyService.cs`（接受并校验传入 option）
- `src/Client/Update/**`（C14 的懒取缓存把 option 递下去）
- `tests/Client.Tests/**`（C11 相关 + 一条计数用例）

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

## 实施口径与理由

- **C11 特意否掉了"用调用方手里的 sha"**（防过期快照）。本票的解法不是退回那个做法，而是：
  **把"读 state"的责任上移给已经读过 state 的调用方**，并把"那次读取的快照"显式传下来 ——
  服务仍以服务器声明的 sha 为准做校验，只是不再**重复 HTTP 往返**。
- 若实测发现"去掉那次读取"无法在不破坏 fail-closed 的前提下成立 —— **停工上报**，
  不要为了凑 AC1 的数字放宽校验。
- 这条 AC1 的计数断言请用**真 Kestrel**（`LoopbackHttpServer`），不要 mock HTTP —— 计数必须来自真实请求。

### 实施口径（2026-12-01 实施追加，AC3 要求的显式语义变更记录）

**入口形状**：`ApiClient.DownloadConfigPackageAsync(ConfigOption option, string destinationPath, CancellationToken ct)`
（原 `(Guid packageId, …)`）。入参是**完整的 `ConfigOption`**（id / 版本 / 名字 / 声明 sha256 一起下来），
出处必须是调用方本周期刚读到的那次 `/api/state` 快照 —— 生产路径上就是 `ConfigDataSteps` 懒取那次
`configs[]` 里的那个条目。传结构体而非裸 sha 的作用是：**下载目标与校验源出自同一个对象**，
不会出现"下 A 却按 B 的 sha 校验"这种两个来源拼起来的组合。
**但"这个对象确实出自本周期快照"是调用契约，类型系统不保证**（`ConfigOption` 是公开 record，谁都能构造任意组合）；
生产路径上它由唯一调用方 `ConfigDataSteps.ApplyConfigAsync` 保证 —— 将来若多一个调用方，这条契约要重新审。

**C11 那条被替掉的取舍（这是本票唯一的语义变更）**：C11 的 `ApiClient` 会**自己**回查一次 `/api/state`，
原因是"校验源只能是服务器当前状态"。C21 之后，**那次回查不再发生**：
- 校验源仍是"服务器声明的 sha256"（`configs[].sha256`），只是取自**快照**而非**重复往返**；
- 代价（**缓存未命中**时）：若快照比服务器当前状态旧（读完之后服务器换了包），校验会**失败**
  （`ConfigPackageChecksumException` → `FailedChecksum`），而不是"悄悄用新 sha 装上"——**这是 fail-closed，不是放宽**；
- **缓存命中**时不下载、因此也不会校验失败：按快照声明的那版内容生效（内容寻址缓存里就是那一版的字节），
  下一周期重新读到服务器当前状态后自然追平 —— 生效的不是"没校验过的字节"，而是"上次已校验过的那一版"；
- "配置包已下架"的判定从 `ApiClient` 上移到 `ConfigDataSteps`（调用前 → `NotOffered`，比原来更靠前），
  结论不变：不下载、不落盘、不改选别的配置；服务器真没这个包时仍由 HTTP 404 → `ApiException` 兜住。

**AC1 的计数口径（写清，不在数字上含糊）**：`一次完整更新周期（配置缓存未命中 + 数据落地）` 在本票里指
**配置 + 数据两步**（与 C14 `AC1_the_state_is_read_once_for_both_steps` 同口径）。含**真安装步**的整周期从
**3 → 2**：安装步自己那一次读取没动（`src/Client/Installer/**` 不在本票触摸集内，且它是冻结/程序包判定的
唯一出处）。本票交付的是"下载层不再重复读"。

**被改动的既有用例（5 处，逐条见 `.scratch/evidence/C21.md` §4）**：
1. `ConfigApplyTests.AC1_…`：入口换签名 + **改名**（`…_verifies_against_state_configs_sha256` →
   `…_verifies_against_the_given_snapshot_sha256`）；断言 `Requests.Count 2 → 1`、`[0]` 由 `/api/state` 变 `/download`、
   新增"0 次 `/api/state`"。
2. `ConfigApplyTests.AC2_apply_maps_http_failure_to_failed_download`：**只追加**"请求目标集合逐字相等"（更严）。
3. `ConfigApplyTests.AC3_checksum_mismatch_…`：`Requests.Count 2 → 1`（仍是精确值）。
4. `ConfigApplyTests.AC5_second_apply_with_same_sha256_sends_no_http`：`>= 2 → == 1`（从"至少"变"恰好"）。
5. `ConfigApplyTests.AC6_checksum_failure_leaves_no_partial_file`：**只换入口签名**，断言未变。

方向：3 处变成更精确/更强，1 处只换签名，**没有一处从"精确"退成"宽松"**。
