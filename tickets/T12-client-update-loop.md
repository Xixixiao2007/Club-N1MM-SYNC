# T12 — 客户端更新循环接线（让"检查并安装推荐版"真的能被触发）

- **阻塞边**：T4（安装链）、T6（冻结门禁）
- **阻塞谁**：无（但它是 D8「更新触发」真正生效的前提）
- **规模**：M
- **由来**：T4 交付了 `ProgramInstallService.EnsureRecommendedInstalledAsync`（含 T6 的冻结门禁与 D12 的不自动降级），
  但**全仓没有任何生产代码调用它**；`Program.Main` 只跑 `FirstRunForm` 就退出，也没有托盘常驻。
  净效果：**客户端装上之后永远不会自己检查更新**，D8 的"启动时检查 + 定时检查"一条都没落地。

## 本票的范围边界（重要）

D8 里有一条**明确未决**：「是否常驻托盘 或 仅计划任务」。这是产品决策，**本票不替它做**。

因此本票只交付**两种模型都能驱动**的能力：一个可复用的一次性更新周期 + 一个 `--check` 命令行入口。
**不**注册计划任务、**不**加托盘、**不**起常驻定时器、**不**做开机自启 —— 这些依赖上面那个未决项，属下一票。

## AC（可判定）

1. **`UpdateCycle.RunOnceAsync`**：一次完整周期 = 读本地设置 → 若已注册则构造带令牌的 `ApiClient` →
   调既有 `ProgramInstallService.EnsureRecommendedInstalledAsync` → 返回结局。
   **不得复制**冻结判定、版本比较、降级判定（那些在 `ProgramInstallService` / T6，本票只调用）。
2. **未注册时不发任何网络请求**：无 `settings.json` 或缺少服务器地址/令牌 → 返回"未注册"结局，
   **不构造 ApiClient、不发 HTTP**，并给出可读原因。
3. **`--check` 命令行入口**：`ClubN1MM.Client.exe --check` 跑**一次**上述周期，把结局打到 stdout，然后退出。
   **不弹任何窗体**（不得走到 `Application.Run`）。
4. **退出码可判**（供计划任务/脚本用）：
   - `0` = `Succeeded` / `Skipped`（含"已是最新""冻结中""无推荐版""降级需确认"）/ `Busy`
   - `1` = `Failed`（下载/校验/安装失败）
   - `2` = 未注册（没配置，不是失败，也不是崩溃）
5. **`Program.Main` 仅在参数含 `--check` 时走命令行分支**；其余情况行为与今天完全一致（仍然开 `FirstRunForm`）。
6. **既有 116 条客户端测试全绿、断言不改**；新增用例叠加。全解决方案构建 0 错。

## 触摸集

- `src/Client/Update/**`（新建：更新周期 + `--check` 执行器，纯逻辑、可注入依赖）
- `src/Client/Program.cs`（只加一个 `--check` 分支）
- `tests/Client.Tests/**`（新增用例）

## 禁止

- 加托盘 `NotifyIcon`、注册 Windows 计划任务、起常驻 `PeriodicTimer`、开机自启（都等 D8 未决项拍板）
- 改 `src/Shared/**`、`src/Client/Ui/**`、`ProgramInstallService` 的既有判定逻辑、`AdminFlowsTests`
- 改任何既有断言
- 真实外网请求（测试用既有 `LoopbackHttpServer`）
- 执行 git 命令

## 验证命令

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线下限：服务端 **67**、客户端 **116**；三条退出码都必须 0。

**测试分层**：③ 全高风险套件（动了客户端安装/入口面：全解决方案构建 + 两个模块完整套件）。

---

## 实施口径与理由（实现时追加，**不改上方 AC 原文**）

> 完整证据：`.scratch/evidence/T12.md`（AC 逐条对照 + 命令与真实退出码 + 取舍 + 没做的事 + 残留风险）。
> 计划：`.scratch/plans/T12.md`。

### 落点（实际交付的文件）

| 文件 | 作用 |
|---|---|
| `src/Client/Update/UpdateCycle.cs` | 一次性更新周期：读设置 → 未注册早退 → 装配会话 → 调既有 `EnsureRecommendedInstalledAsync` → 翻译结局；`CreateProductionSession` 是生产装配 |
| `src/Client/Update/UpdateSession.cs` | 会话对象 + `UpdateSessionFactory` 委托（**AC2 的可判定点**：未注册时它一次都不会被调用） |
| `src/Client/Update/UpdateCycleOutcome.cs` | `UpdateCycleStatus`（六态）+ `FromInstall`（只映射状态，不重判） |
| `src/Client/Update/UpdateCheckRunner.cs` | `--check`：参数判定、stdout 三行、退出码映射；**不引用任何 WinForms 类型** |
| `src/Client/Program.cs` | `Main()` → `Main(string[] args)`；新增 `--check` 分支；其余逐行保持原样 |
| `tests/Client.Tests/UpdateCycleTests.cs` | 14 条新用例（新文件，既有测试文件一个字节未动） |

### 口径 1：`UpdateCycleOutcome` 这层外壳是必需的

`ProgramInstallOutcome` 表达不了"未注册"，也没有"这次检查没做成"这一态；而它的枚举在 `src/Client/Installer/**`（本票禁区）。
所以加一层薄外壳：`FromInstall` 只做 `ProgramInstallStatus` → `UpdateCycleStatus` 的一一映射，`Message` 原样透传。
**冻结/版本比较/降级/幂等判定一行都没复制** —— 三种不同原因的 `Skipped` 在映射里走同一个分支，用例
`AC1_all_four_install_statuses_map_one_to_one_and_never_rejudge_the_reason` 用八行表把这一点锁住；
端到端用例再用**真** `ApiClient` + **真** `ProgramInstallService` 证明冻结门禁确实来自安装链。

### 口径 2：退出码多出的一态 —— 网络/协议失败归 `1`

AC4 只定义了 `0/1/2` 三档，没写"检查没做成"（`ApiException`）。取值理由按**运维动作**分：
归 `0` 会让计划任务静默以为"一切正常"（最危险的假绿）；归 `2` 会把人引去重新注册（2 的语义是配置缺失）；
所以归 `1`，并新增 `CheckFailed` 态让 message 明写"本次检查未完成（…可稍后重试）"。
`ProgramInstallService` 的类注释明确把这件事留给调用方定策略，本票就是那个调用方。
**其它异常不吞**（只捕 `ApiException`）：bug 要炸响，不许装成成功。

### 口径 3：坏配置（`ServerUrl` 解析失败）归 `2` 未注册，而不是 `1`

坏配置的下一步动作是"重跑首次运行把它改对"，与"未注册"同一种运维动作；归 `1` 会让人去查服务端。

### 口径 4：`--check` 的判据是**精确**匹配

`IsRequested` 用 `StringComparison.Ordinal` 比 `--check`：不做前缀、不改大小写。这是接线开关，
放宽会让未来的 `--check-xxx` 被悄悄当成"跑一次周期"（代价：`--CHECK` 不生效，用例显式锁住）。

### 口径 5：「未注册零网络」是怎么被证明的（两路独立证据）

1. **客户端侧**：会话工厂是被注入的探针，断言 `Calls == 0` —— 即 `ApiClient` **根本没被构造**（AC2 的字面要求）；
2. **对端侧**：用例 4 故意把 `settings.json` 的服务器地址写成**该回环服务器的真实地址**（只缺令牌），
   断言 `server.Requests.Count == 0`。若实现"缺令牌也匿名试一下"，这一条会红。
3. **反向对照**（排除假阴性）：端到端用例走同一装配路径时 `Requests.Count == 1` 且 `Authorization: Bearer token-e2e` 正确，
   说明同一探针能记到 1 就说明 0 是真 0。
4. **真进程旁证**：本机无 `settings.json` 时跑 `ClubN1MM.Client.exe --check` → 退出码 **2**、stderr 空、
   且运行后 `%LOCALAPPDATA%\ClubN1MM` 仍不存在（未注册路径只读、零副作用）。

### 口径 6：D8 的未决项仍然留白（本票没有替它拍板）

**没做**托盘 `NotifyIcon`、**没注册**计划任务、**没起**常驻 `PeriodicTimer`、**没做**开机自启、**没做**启动时自动检查。
本票只交付"跑一次"的能力（`UpdateCycle` + `--check`），上述任何一种驱动模型都能直接接上 —— 由下一票或部署者选。

### 口径 7：stdout 的形状

三行定长、键名纯 ASCII：`status: <状态>` / `reason: <原因或 ->` / `message: <可读中文>`。
键名用 ASCII 是刻意的：本机控制台代码页是 936，中文 message 在 GBK 终端里正常，但按 UTF-8 读会乱码；
脚本只读前两行即可判定，退出码本身是主判据。**未**去改 `Console.OutputEncoding`（属票面没要求的行为变更）。

### 验证结论

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild      → 退出码 0，0 警告 0 错误（88s）
dotnet tests/Server.Tests/.../Server.Tests.dll  → 退出码 0，通过 67 / 失败 0
dotnet tests/Client.Tests/.../Client.Tests.dll  → 退出码 0，通过 130 / 失败 0（116 基线 + 14 新增）
真进程 ClubN1MM.Client.exe --check（未注册）    → 退出码 2，stdout 三行，stderr 空
```
