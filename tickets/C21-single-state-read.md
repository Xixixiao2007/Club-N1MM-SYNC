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
