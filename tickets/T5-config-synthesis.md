# T5 — 配置合成（共享层 + 个人层 → 生效 ini）

- **阻塞边**：`blocked_by = T3`
- **额外前置**：N1MM 在本机**必须已运行过至少一次**（否则 `UserDir` 与 ini 都不存在）
- **阻塞谁**：无
- **规模**：M

## 第一步（必须先做，否则白写）

让 N1MM 跑一次，把生成的 `N1MMLogger.ini` 的 **section / key 清单** dump 到：

```
.scratch/evidence/T5-ini-inventory.md
```

白名单**据此定稿**——`SPEC.md` 5.6.1 明确禁止猜。候选范围：呼号/操作员、串口与电台型号、音频设备。

## AC（可判定）

给定一份共享层 ini 与一份本机 ini：

1. 合成结果里，**白名单键**取本机值（个人项不被覆盖）
2. 合成结果里，**非白名单键**取共享层值
3. 合成前原文件被备份为 `N1MMLogger.ini.bak-<yyyyMMddHHmmss>`
4. 若 `N1MMLogger` 进程在运行 → **拒绝合成**并提示关闭（不得强杀进程）
5. 写入是原子的（临时文件 + 替换），中途失败不留下半个文件
6. `UserDir` 注册表键缺失时，回退 `%USERPROFILE%\Documents\N1MM Logger+` 并提示"N1MM 需先运行一次"

## 触摸集

- `src/Client/Config/**`（新建）
- `tests/Client.Tests/Config*`（新建）
- `.scratch/evidence/T5-ini-inventory.md`（新建）

## 验证命令

```powershell
dotnet test tests/Client.Tests/Client.Tests.csproj --filter "FullyQualifiedName~Config"
```

**测试分层**：L1（用两份构造 ini 做单测）+ 真机一次合成。

## 实施口径与理由（2026-11-03 前置调查后补记；**AC 原文未改**）

### 前置调查第一轮结论：白名单仍不能定稿

2026-11-03 本机已完成"让 N1MM 跑一次"，但产出的是一份**首次运行骨架 ini**
（2352 B / 165 行 / **43 个 section / 79 个 key**）。逐条核对 SPEC 5.6.1 的三个候选族：

| 候选族 | 实测 |
| --- | --- |
| 呼号/操作员（`[Station]`） | **不存在**（唯一命中 `MyCallSignColor` 是颜色键，不是呼号） |
| 串口与电台型号（`[Radio*]`） | **不存在**（无 `[Radio*]`、无 `COM*`/`Baud`） |
| 音频设备（`[Audio*]`） | **不存在**（无 `[Audio*]`、无 `SoundCard`/`Mixer`） |

原因：操作员未打开过配置对话框、未建日志/未选比赛，所以这些"配置后才写盘"的段尚未生成。
全量清单与复现命令见 **`.scratch/evidence/T5-ini-inventory.md`**。

**按 SPEC 5.6.1，无实测依据不猜** —— 白名单一旦猜错，合成方向就反了（该保留的被共享层冲掉、
该统一的被本机值覆盖）。所以本轮只交付清单，不交付白名单。

**待补动作（人工，约 1 分钟）**：启动 N1MM → `Config` → 端口/电台页随便选一个电台型号与串口 →
`Config` → 声卡页选播放/录音设备 → 主窗 Callsign 框输呼号回车 → 正常退出。预期出现
`[Station]` / `[Radio…]` / `[Audio…]` / `[Digital…]` 等带值的段；随后重跑调查命令即可定稿。

### 一个待 human 拍板的产品决策（真实 ini 到手后再定，不影响本轮）

现有 79 个键里有 **33 个 `IsOpen`（子窗口开关）+ 24 个颜色 + 5 个字体 + 窗口位置尺寸**，
即"界面偏好"。**D7 列举的私有项只有呼号/串口/电台/音频/功率，没提界面。**
所以：界面偏好算不算"个人层"是一个产品决策 ——
**算** = 每人保留自己的配色/布局，但俱乐部无法统一界面；**不算** = 俱乐部强制统一，但成员的窗口习惯会被覆盖。
AC 原文对此中性，属于本票 AC 之外的口径，需 human 一句话。

### 票面验证命令已过期（派活前必须替换）

票面写的是 `dotnet test tests/Client.Tests/Client.Tests.csproj --filter "FullyQualifiedName~Config"` ——
**本机禁用 `dotnet test`**（vstest testhost 启动即崩 `Win32Exception 5`，见 `AGENTS.md`）。
开工时按仓库唯一正确形态：

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

`--filter` 的等价能力要靠**用例命名约定**（`Config*` 类里的用例名带 AC 前缀），而不是测试框架的过滤参数。

### 触摸集核对

`src/Client/Config/**` 与 `tests/Client.Tests/Config*` 目前**均不存在**（新建）——
已核对 `src/Client/` 现有目录为 `Admin/Api/Enrollment/Installer/Security/Storage/Ui/Update/Versioning`。
本票不碰既有的 `UpdateCheckLog`/计划任务代码（T15 已收口）。

### 第二轮调查（2026-11-03 晚）：拿到另一台已配置机器的真实 ini → **白名单有了实测依据**

来源：`N1MM Logger.ini`，5123 B / 330 行，sha256 `9306e267…c28dd5`，`[Other]LastVersionExecuted=` **1.0.11031.0**。
全量键名清单与判据见 `.scratch/evidence/T5-ini-inventory.md` §8–§16。

**三个候选族的实测落点（与 SPEC 5.6.1 的措辞不同，按实测为准）**：

| 候选族 | 真名（**SPEC 里写的 `[Station]` / `[Radio*]` / `[Audio*]` 都不存在**） |
| --- | --- |
| 呼号/操作员 | `[EntryWindow] Operator` |
| 串口 + 电台型号 | `[Port1]`–`[Port8]` 的 `ComPortNum*`/`PortSpeed*`/`PortStopBits*`/`DTRFunction*`/`RTSFunction*`/`RadioName*`/`RadioType*`/`IcomCode*`/`IsRadioPort*`/`AssociatedDigWndNr*`；`[Lpt1]`–`[Lpt3]` 同型；`[Winkey]` 全段 |
| 音频设备 | **不存在**：全文与同时提供的另外 6 个文件里都没有任何音频设备键 |

**因此本票实现口径（AC 原文未改）**：

1. **白名单首版只覆盖两族**（操作员 + 串口/电台/LPT/Winkey）。**音频族挂账**：要么另找证据来源（N1MM 的声卡配置可能不在 ini 里），要么明确不在首版范围——需 human 拍板。
2. **凭据纪律**：`[Other] Score Reporting Password` 是比赛上报密码。**永不进共享层、永不写日志、永不进仓库**；合成时按个人层原样保留。证据文件里该值已隐去。
3. **机器相关键归个人层**：`[Configurer] RecentContest 1..3`（含 `C:\Users\<别人>\…` 绝对路径）、`[ExternalBroadcast]`（127.0.0.1 端口）。
4. **版本漂移防护（硬性）**：证据来自 1.0.11031.0，目标版 1.0.11469.0。白名单必须用**段+键模式匹配**（`[Port*] ComPortNum*`），不许硬编码 8 份固定字节串；并且**白名单键在真实 ini 里一个都没匹配上 → 拒绝合成并报错**（fail-closed）。这条把"版本改名导致静默冲掉个人项"变成"响亮失败"。
5. 界面偏好（颜色/字体/窗口位置/`IsOpen`/`FontSizeAdjustments`/`Graphing`）是否算个人层，仍待 human 一句话。

### 三个待定项已由 human 拍板（2026-11-03 晚，**AC 原文未改**）

1. **界面偏好 = 个人层（选 A「全部归个人」）**。
   即 `[ApplicationColors]`(24) / `[ApplicationFonts]`(5) / 所有窗口的 `Left/Top/Width/Height/WindowState` / 全部 `IsOpen` /
   `[FontSizeAdjustments]` / `[Graphing]`（以及机器足迹 `[Other] LastVersionExecuted`、`IngorePacketSpotsBefore`、
   `[Function Keys] AHKSettingSetOnce`）**一律取本机值**，共享层不得覆盖。
   后果（明确记账）：俱乐部可下发的东西变窄了 —— 共享层实际只剩
   `[Configurer]` 的 `Contest Type`/`Contest NR`/`DXLog Name`/`CW Speed 1`、`[Multi User]`、`[RTC]`。
   若将来要下发更多（如集群/波段图设置），那些键当前**未知**，需另立票取证——白名单是数据，扩展成本低。
2. **音频设备 = 首版不含，挂新票**（选 B）。
   理由：真实 ini 与 6 个同目录文件里都没有任何音频键，SPEC 5.6.1 禁猜。新票待开，题面已定：
   「N1MM 的声卡配置到底落在哪（ini / s3db / 注册表）——先取证再实现」。**在它落地前，成员的声卡配置不会被保护也不会被覆盖**（现状：不动它，等于保持原样）。
3. 白名单其余部分按 `.scratch/evidence/T5-ini-inventory.md` §14 定稿：
   `[EntryWindow] Operator`、`[Port1]`–`[Port8]` 的 10 组键、`[Lpt1]`–`[Lpt3]` 同型、`[Winkey]` 全段、
   `[Other] Score Reporting Password`（**凭据，永不外发**）、`[Configurer] RecentContest 1..3`、`[ExternalBroadcast]` 全段。
