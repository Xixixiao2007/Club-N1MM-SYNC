# T6 — 冻结窗口与回退

- **阻塞边**：`blocked_by = T2, T3`
- **阻塞谁**：无
- **规模**：S

## AC（可判定）

1. **周末窗口**判定：从 UTC **周五 10:00** 到 **周一 12:00** 之间返回冻结。边界明确：
   - `周五 09:59:59Z` → 不冻结
   - `周五 10:00:00Z` → 冻结
   - `周一 11:59:59Z` → 冻结
   - `周一 12:00:00Z` → 不冻结
2. 自定义窗口（任意 `start/end`）与之叠加，任一命中即冻结
3. 冻结判定**只在服务器侧**发生，客户端只消费 `/state` 的 `freeze` 字段；客户端时钟若与服务器差 10 分钟，结果不变
4. 冻结期内：客户端**只提示不安装**，且不进入下载后的安装步骤
5. 本机版本 **高于**推荐版 → 弹确认"是否降级"，**永不自动降级**
6. 开关 `weekend_freeze_enabled=false` 时，周末不冻结

## 触摸集

- `src/Shared/Freeze/**`（新建）
- `tests/Shared.Tests/Freeze*`（新建）
- `src/Client/Update/**`（新建：更新判定状态机）

## 验证命令

```powershell
dotnet test tests/Shared.Tests/Shared.Tests.csproj --filter "FullyQualifiedName~Freeze"
```

**测试分层**：L1（纯逻辑，四段边界各一条断言）。

---

## 实施口径与理由（T6 实施后追加，AC 原文未改）

本节记录**实际怎么做的**，以及票面那两块的失效说明。完整证据见 `.scratch/evidence/T6.md`。

### 1. 票面的「验证命令」与「触摸集」已过期 —— 实际做法

| 票面写的（过期） | 实际（本机事实决定的） | 为什么 |
| --- | --- | --- |
| `dotnet test tests/Shared.Tests/Shared.Tests.csproj --filter "FullyQualifiedName~Freeze"` | `dotnet build ClubN1MM.sln -m:1` → `dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → `dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` | `tests/Shared.Tests` **工程不存在**；且本机 `dotnet test` 必崩（vstest testhost `Win32Exception 5`）。两个测试工程都是**普通可执行程序**（自托管 `TestRunner`），用 `dotnet <dll>` 跑。另：`dotnet build` 必须带 `-m:1`，默认多进程会死锁 |
| 触摸集 `tests/Shared.Tests/Freeze*`（新建） | `tests/Server.Tests/FreezeTests.cs`（17 条）+ `tests/Client.Tests/FreezeGateTests.cs`（4 条） | 不新建工程、不加 NuGet 包（NuGet 不可达，离线源只有 MSTest 3.1.1） |
| 触摸集 `src/Client/Update/**`（新建：更新判定状态机） | **未新建**。插入点是既有 `ProgramInstallService.EnsureRecommendedInstalledAsync` | T4 的 `RunLockedAsync` 已经是"该不该装"的唯一判定处；另建状态机 = **两个事实来源** |

### 2. 六条 AC 各自的实施口径

- **AC1 周末窗口**：纯函数 `ClubN1MM.Shared.Freeze.FreezeEvaluator`，UTC 周五 10:00（**含**）→ 周一 12:00（**不含**），
  长 74 小时。无 IO、无 `DateTimeOffset.Now` —— "现在几点"由调用方以 UTC 参数传入，所以四段边界可精确钉死。
- **AC2 自定义窗口**：半开区间 `[start, end)`，**start 含、end 不含** —— 与周末窗口同一套约定，
  避免两套区间语义并存；首尾相接的窗口在边界上不重不漏。非法区间（`end <= start`）静默忽略（纵深防御）。
  叠加规则：任一命中即冻结。
- **AC3 只在服务器侧判定**：`GET /api/state` 用注入的 `TimeProvider` 算完再下发 `freeze`；窗口来源 =
  管理员设的 `freeze_windows`（**复用既有的 `AdminFreezeWindowStore.List()`，未复制 SQL、未改该文件**）
  ∪ 周末窗口（受开关控制）。客户端**不读本地时钟**做此判定（它只消费 `state.Freeze`），
  所以"客户端钟差 10 分钟"构造不出改变结论的路径 —— 判定入口唯一，是本条的实现方式。
- **AC4 冻结期只提示不安装**：闸门插在 `EnsureRecommendedInstalledAsync` 里、**在 `EnsureInstalledAsync` 之前**，
  且排在"有没有推荐版"之前（冻结是**时间闸门**，先于一切安装判断，避免将来分支变动时被绕过）。
  命中时返回 `Skipped / ProgramInstallReason.Frozen`，**不下载、不调安装器、连版本探测都不做**，
  消息里带"预计最早 <until_utc> 解冻"。UI 弹窗/文案渲染**不在本票**（`src/Client/Ui/**` 是禁区，属另一票）——
  `ProgramInstallOutcome.Message` 已备好人话。
- **AC5 永不自动降级**：T4 已实现（`RunLockedAsync` → `Skipped / NewerVersionRequiresConfirmation` 且不安装）。
  本票**零代码改动**，只加用例锁住它 —— 并且特意从 `/api/state` 入口（而不是直调 `EnsureInstalledAsync`）测，
  这样冻结闸门与降级判定的**共存**也被锁住。
- **AC6 开关**：`weekend_freeze_enabled=false` 只关掉周末规则，自定义窗口照旧生效。
  **默认值已由 human（2026-11-03）定为 `true`**，`SettingsRepository` 的默认值与注释已同步。

### 3. `until_utc` 的语义（本票的实质取舍）

**取命中窗口里最晚的那个 `end`。** 客户端要回答的是"**最早**什么时候可能解冻"；
只要还有**任何一个**窗口拦着它，它就解不了冻 —— 所以取最后一个拦着它的窗口的 end。
取最早的 end 会给出假承诺（周末拦到周一 12:00 + 一个拖到周二的窗口 → 客户端以为周一 12:00 就解冻，
于是重试、失败、再重试）。两个方向（自定义更晚 / 周末更晚）都有用例钉住。

### 4. 默认值翻 `true` 的机械后果（只有一条）

`tests/Server.Tests/AdminFlowsTests.cs:234` 的 `Assert.IsFalse(initial.WeekendFreezeEnabled)`
当年断言的是"未决时的占位默认值"，已按授权翻成 `Assert.IsTrue`，其上方那句已失效的注释
（"默认关，本票不替 D13 改默认"）同步改为"默认开（human 2026-11-03 定）"。
**除此之外没有第二条既有断言被改动** —— 全量套件 67/0 通过即为证据。

### 5. 交付时的实际数字

- `dotnet build ClubN1MM.sln -m:1` → 退出码 0，0 警告 0 错误
- `dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll` → 退出码 0，**通过 67 / 失败 0**（基线 50 + 新增 17）
- `dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll` → 退出码 0，**通过 116 / 失败 0**（基线 112 + 新增 4）

