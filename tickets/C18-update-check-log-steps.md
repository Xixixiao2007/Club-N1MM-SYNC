# C18 — `update-check.log` 记上配置/数据两步（D24）

- **阻塞边**：C14（已收口）、C17（同一处结局映射，先落 C17 再动这里）
- **规模**：S
- **来源**：`.scratch/issues/I4-c14-followups.md` 的 **TICKET-1**；决定见 `CONTEXT.md` **D24**
- **human 已拍**：**同行追加**两项，不另起一行

## AC（可判定）

1. `UpdateCheckLog.TryAppend` 接受配置/数据两步的标识，输出**仍是每次周期一行**：
   ```
   <UTC> status=<status> reason=<reason> exit=<n> config=<name> data=<name>
   ```
   UTC 时间戳、`status`、`reason`、`exit` 四个既有字段的**顺序与拼写不变**。
2. `<name>` 值域**固定、纯 ASCII、不含空格**（建议：`applied` / `skipped(no-selection)` / `refused-n1mm-running` / `refused-empty-package` / `failed-download` / `failed-write` / `not-wired`），与 C17 的映射表**同源**（一个函数产出，不得两处各拼一份）。
3. T15 里逐字断言行格式的用例按新格式更新；证据中**逐条列出被改的断言**（D24 已授权改这一处）。
4. 新增至少 2 条用例：① 三步全为常态时**恰好一行**且五个字段齐全；② 配置/数据任一为异常结局时，该行仍是一行且标识正确。
5. 三条命令全绿（强制 `-t:Rebuild`）；客户端用例数只增不减。

## 触摸集

- `src/Client/Update/UpdateCheckLog.cs`
- `src/Client/Update/UpdateCycle.cs`（调用点；若 `UpdateCycleOutcome` 已携带两字段，这里只做透传）
- `tests/Client.Tests/UpdateCheckLogTests.cs`

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

## 实施口径与理由

- **一周期一行**是这条日志的可用性前提（无人值守时 grep 一行看全貌），任何"多写几行更清楚"的改动都违背 D24。
- 标识必须是**机器可 grep 的固定词表**：不要自由文本、不要中文、不要带空格（后续 UI/告警要解析它）。
- 不要为了兼容旧格式而写两种分支 —— 日志是本地文件，格式升级直接覆盖，不存在兼容义务。
