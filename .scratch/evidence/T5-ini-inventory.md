# T5 前置调查 — N1MMLogger.ini 真实清单（第一轮，2026-11-03）

> 票面第一步要求：把真实 ini 的 **section / key 清单** dump 到这里，白名单**据此定稿**。
> SPEC 5.6.1 明文：**做到这一步之前，白名单以实测 ini 的 section 清单为准，不猜。**
>
> **本轮结论（先说）：这一轮 dump 不足以定稿白名单。** 理由见 §3 —— 候选人三类键
> （呼号/操作员、串口与电台型号、音频设备）在这份 ini 里**一个都不存在**。
> 需要人工在 N1MM 里做一次最小配置后重跑本调查，见 §5。

## 0. 环境事实（机械核对，非推测）

| 项 | 观测值 |
| --- | --- |
| 注册表 `HKCU\Software\N1MM Logger+\UserDir` | `C:\Users\BH4GZK\Documents\N1MM Logger+`（**键存在**） |
| ini 路径 | `C:\Users\BH4GZK\Documents\N1MM Logger+\N1MM Logger.ini`（注意文件名**带空格**） |
| 大小 / 行数 / 修改时间 | 2352 B / 165 行 / 2026-11-03 12:38:06 |
| 编码 | 纯 ASCII（`read` 工具直读无乱码、无 BOM 迹象） |
| N1MM 进程 | `Get-Process *N1MM*` → **无**（已退出） |
| 安装目录是否有 ini | `C:\Program Files (x86)\N1MM Logger+` 递归 `-Depth 2` → **无 .ini** |
| 同目录其它 ini | `n1mm logger.ini.Tuesday.bak`（570 B，只有 section 头，无键值）、`realtimescorereport.ini`（261 B） |
| N1MM 版本足迹 | `[Other]LastVersionExecuted=1.0.11469.0` |

同目录的 `n1mm logger.ini.Tuesday.bak` 只含 34 个 section 头（含 `[PTT]` / `[Packet]` / `[PSK]` /
`[Digital]` / `[MessageWindow]` / `[BandMap]` 等本 ini 里尚未出现的段名），**但同样没有**任何键值，
且**没有** `[Station]` / `[Radio*]` / `[Audio*]`。它是一份"section 骨架"，不能当白名单依据。

## 1. 机械统计

```
SECTIONS=43  KEYS=79
```

## 2. 全量清单（按文件顺序；`(空)` = 只有段头）

| # | section | keys |
| --- | --- | --- |
| 1 | `[AdditionalCountyMults]` | `IsOpen` |
| 2 | `[ApplicationColors]` | `ButtonBackColor`, `CQColor`, `CWColor`, `DIGIColor`, `DiRxBackColor`, `DiRxForeColor`, `DupeBackColor`, `DupeColor`, `FormBackColor`, `GridAlternateColor`, `GridMainColor`, `HighLightColor`, `InfoColor`, `MultBackColor`, `MultColor`, `MultiMultBackColor`, `MultiMultColor`, `MyCallSignColor`, `OutOfBandColor`, `QBackColor`, `QColor`, `QTCColor`, `SSBColor`, `XmitColor`（24） |
| 3 | `[ApplicationFonts]` | `FixedFont`, `LargeFont`, `MediumFont`, `SmallFont`, `SmallFont2` |
| 4 | `[AvailableMultsAndQs 1]` | `IsOpen` |
| 5 | `[AvailableMultsAndQs 2]` | `IsOpen` |
| 6 | `[Configurer]` | (空) |
| 7 | `[CountryMults]` | `IsOpen` |
| 8 | `[CountyMults]` | `IsOpen` |
| 9 | `[CustomMessageBox]` | `Left`, `Top` |
| 10 | `[DigitalInterface1]` | `IsOpen` |
| 11 | `[DigitalInterface2]` | `IsOpen` |
| 12–19 | `[DigitalMultiRXWindow11]` … `[DigitalMultiRXWindow14]`、`[DigitalMultiRXWindow21]` … `[DigitalMultiRXWindow24]` | 每段仅 `IsOpen`（8 段） |
| 20 | `[EntryWindow]` | (空) |
| 21 | `[EntryWindow1]` | `Height`, `Left`, `Top`, `Width`, `WindowState` |
| 22 | `[Function Keys]` | `AHKSettingSetOnce` |
| 23 | `[GraphicalBandmap 1]` | `IsOpen` |
| 24 | `[GraphicalBandmap 2]` | `IsOpen` |
| 25 | `[Grayline]` | `IsOpen` |
| 26 | `[GridField]` | `IsOpen` |
| 27 | `[GridSquareMap]` | `IsOpen` |
| 28 | `[GridSquareMults]` | `IsOpen` |
| 29 | `[InfoWindow]` | `IsOpen` |
| 30 | `[Log]` | `Height`, `IsOpen`, `Left`, `Top`, `Width`, `WindowState` |
| 31 | `[MoveMultipliers]` | `IsOpen` |
| 32 | `[NetworkStatus]` | `IsOpen` |
| 33 | `[Other]` | `IngorePacketSpotsBefore`（原文拼写如此）, `LastVersionExecuted` |
| 34 | `[ScoreSummary]` | `IsOpen` |
| 35 | `[SectionMults]` | `IsOpen` |
| 36 | `[Spectrum]` | `IsReverseFrequencyScale` |
| 37 | `[StatsGrid]` | `IsOpen` |
| 38 | `[SuperCheckPartial]` | `IsOpen` |
| 39 | `[Talk]` | `IsOpen` |
| 40 | `[TelnetClient]` | `IsOpen` |
| 41 | `[VisibleDupesheet 1]` | `IsOpen` |
| 42 | `[VisibleDupesheet 2]` | `IsOpen` |
| 43 | `[ZoneMults]` | `IsOpen` |

## 3. 为什么不能定稿白名单（本轮的核心结论）

SPEC 5.6.1 给的三个候选族，在实测 ini 里逐条核对：

| 候选族 | 实测 | 判据 |
| --- | --- | --- |
| 呼号 / 操作员（`[Station]` 类） | **不存在** | 全文没有 `[Station]` 段，也没有 `Call` / `Operator` 键（唯一命中 `MyCallSignColor` 是**颜色**，不是呼号） |
| 串口与电台型号（`[Radio*]` 类） | **不存在** | 没有 `[Radio*]` 段，没有 `COM*` / `Baud` / `RadioName` 等键 |
| 音频设备（`[Audio*]` 类） | **不存在** | 没有 `[Audio*]` 段，没有 `SoundCard` / `Mixer` / 设备名等键 |

原因（可解释、非猜测）：这份 ini 是 **N1MM 首次启动的默认骨架** —— 只有窗口位置/尺寸、
颜色、字体、各子窗口 `IsOpen=False`、以及 `[Other]LastVersionExecuted` 这类机器足迹。
操作员从未打开过配置对话框、也从未建立日志/选过比赛，所以电台、串口、音频、呼号这些
**只有配置后才写盘的段**尚未生成。

**按 SPEC 5.6.1，"猜"是被明文禁止的**，所以本轮**不产出白名单**。这不是拖延：白名单一旦猜错，
合成方向就反了 —— 该保留的被共享层冲掉，该统一的却被本机值覆盖。

## 4. 现有 79 个键的归类（供下一轮讨论，不是定稿）

| 归类 | 现存键 | 备注 |
| --- | --- | --- |
| **机器足迹**（不该进共享层，也不像"个人配置"） | `[Other]LastVersionExecuted`、`[Other]IngorePacketSpotsBefore`、`[Function Keys]AHKSettingSetOnce` | 客户端/程序自己写的历史状态 |
| **界面偏好**（每台机器的显示习惯） | `[ApplicationColors]` 24 键、`[ApplicationFonts]` 5 键、`[EntryWindow1]` 5 键、`[Log]` 6 键、`[CustomMessageBox]` 2 键、`[Spectrum]` 1 键 | **是否算"个人层"是一个产品决策**：算 → 每人保留自己的配色/布局；不算 → 俱乐部统一界面。D7 列举的私有项只有呼号/串口/电台/音频/功率，**没提界面** |
| **子窗口开关** | 33 个 `IsOpen` | 同上，属显示习惯 |
| **D7 列举的私有项** | **无** | 这正是本次缺口 |

## 5. 待补：最小配置动作（可由人工在 N1MM 里完成，约 1 分钟）

目标只是"让 N1MM 把配置类段写进 ini"，不要求真连电台：

1. 启动 `N1MM Logger+`，进入主界面（若弹 Configurer 向导，关掉即可）。
2. `Config` → `Configure Ports, Mode Control, Winkey, ...`：在 Hardware 页**随便选一个**
   电台型号（如 `None`/`Kenwood TS-590`），并给一个串口编号（无硬件也可选 `COM1`）→ `OK`。
3. `Config` → `Configure Soundcard`：Audio 页选一个播放/录音设备 → `OK`。
4. 主窗口 `Callsign` 框输入呼号（如 `BH4GZK`）后回车。
5. `File` → `Exit` 正常退出（让 ini 落盘）。

完成后重跑本调查（命令见 §6），预期会出现 `[Station]`、`[Radio…]`、`[Audio…]`、
`[Digital…]` 等带**值**的段。白名单据此定稿，并同时定下 §4 里那个"界面偏好算不算个人项"的产品决策。

## 6. 复现命令（纯 ASCII，PowerShell 5.1）

```powershell
$p = "$env:USERPROFILE\Documents\N1MM Logger+\N1MM Logger.ini"
$lines = [System.IO.File]::ReadAllLines($p)
"SECTIONS=" + @($lines | Where-Object { $_ -match '^\[' }).Count
"KEYS=" + @($lines | Where-Object { $_ -match '=' }).Count
$lines | Select-String -Pattern 'Call|Operator|Radio|COM\d|SoundCard|Audio|Mixer|Port|Baud|PTT|Station|Power'
```

## 7. 边界（本轮明确没做的事）

- **没有**产出/生效任何白名单（按 SPEC 5.6.1，无实测依据不猜）。
- **没有**写任何实现代码；`src/Client/Config/**` 仍不存在。
- **没有**改动人工的 N1MM 配置、没有启动/强杀 N1MM 进程。
- **没有**改动 `N1MM Logger.ini` 本身（只读）。

---

# 第二轮：来自「另一台已配置」机器的真实 ini（2026-11-03）

## 8. 来源身份（可复核，非推测）

| 项 | 观测值 |
| --- | --- |
| 文件名 | `N1MM Logger.ini`（带空格，标准名） |
| 大小 / 行数 | **5123 B / 330 行**（对比本机骨架 2352 B / 165 行） |
| sha256 | `9306e267211552fdc08ad2d14488e7605de3734fde9b08621943c33633c28dd5` |
| N1MM 版本足迹 | `[Other]LastVersionExecuted=` **1.0.11031.0** ← **比本机 1.0.11469 旧**（版本漂移，见 §13） |
| 来源机线索 | `[Configurer]RecentContest *` 里的绝对路径是 `C:\Users\Lenovo\Documents\N1MM Logger+\...` → 另一台机器、另一个用户名 |
| 同时提供的其它文件 | `N1MMRotor.ini`（57 B，只有 `[RotorForm]` 窗口位置）、`realtimescorereport.ini`（261 B，`[ExternalBroadcast]` + cqcontest.ru 上报 URL）、`N1MMGrayLine.ini`（**0 B**）、`NetworkStatus.ini`（1085 B，**二进制文件**，不是文本 ini）、`DX grd_log.ini` / `OCEANIASSB grd_log.ini`（各 1313 B，**每场比赛一份的 grid log 产物**，属比赛数据、不进配置层，本轮未读取内容） |

## 9. 相对本机骨架「新增」的 section（只在配置后才出现）

`[BandMap]`、`[Configurer]`（骨架里是空的）、`[EditContact]`、`[EntryWindow]`（骨架空）、`[ExternalBroadcast]`、
`[FontSizeAdjustments]`、`[Graphing]`、`[LogTypeSelectionDialog]`、`[Lpt1]`/`[Lpt2]`/`[Lpt3]`、
`[Multi User]`、`[Port1]`…`[Port8]`、`[RTC]`、`[StationDialog]`、`[Winkey]`。

## 10. SPEC 5.6.1 三个候选族的实测落点（**这是白名单的唯一依据**）

| 候选族 | 真实键 | 结论 |
| --- | --- | --- |
| **呼号 / 操作员** | `[EntryWindow] Operator=`（有值） | ✅ **有一个落点**。注意**没有 `[Station]` 段**——SPEC 里写的"`[Station]` 类"在实测里不成立，真名是 `[EntryWindow]Operator` |
| **串口 + 电台型号** | `[Port1]`：`ComPortNum1`、`PortSpeed1`、`PortStopBits1`、`DTRFunction1`、`RTSFunction1`、`RadioName1`、`RadioType1`、`IcomCode1`、`IsRadioPort1`、`AssociatedDigWndNr1`；`[Port2]`–`[Port8]` 同型（编号后缀 2–8）；`[Lpt1]`–`[Lpt3]` 同型（后缀 9–11）；`[Winkey]`：`Winkey UsePot`、`Winkey2RTTYPort` | ✅ **落点最多**，且**没有 `[Radio*]` 段**——真名是 `[Port1..8]` / `[Lpt1..3]` |
| **音频设备** | **不存在** —— 全文没有 `[Audio*]` 段，也没有 `SoundCard` / `Mixer` / 设备名类键 | ❌ **在 ini 层面无落点**。见 §11，这是本轮最重要的发现 |

## 11. 关键缺口：音频设备不在 `N1MMLogger.ini` 里

327 行全文 + 同时给的另外 6 个文件里，**都没有任何音频设备键**。可能原因（**均未验证，不得据此写代码**）：
音频设置可能按比赛日志存在 `.s3db` 数据库里、存在注册表、或存在更新版本才有的段。

**对 T5 的影响**：D7 列举的"音频设备"这一类**当前没有可写的白名单条目**。所以：
- 白名单**首版只能覆盖"呼号/操作员 + 串口/电台型号（含 LPT/Winkey）"两族**；
- 音频族**必须挂账**（要么另找证据来源，要么明确不在首版范围）。这属于 AC 之外的口径，需 human 拍板（见票尾）。

## 12. 必须单独对待的键（安全与"机器相关"）

| 键 | 性质 | 处置 |
| --- | --- | --- |
| `[Other] Score Reporting Password=`（**有值，本文件已隐去**） | **凭据**（比赛比分上报密码） | **永不进共享层、永不写日志、永不进仓库**。合成时必须当作个人层原样保留 |
| `[Configurer] RecentContest 1..3` | 含**绝对路径**（`C:\Users\Lenovo\...`）+ 时间戳 | 机器相关 → 归个人层（共享层的路径在别人机器上必然是错的） |
| `[ExternalBroadcast] *` | `127.0.0.1:120xx` 端口 | 机器相关 → 归个人层 |
| `[Multi User] MultiOp Mode` | 多机模式 | 待定（俱乐部若统一多机则属共享） |
| `[Configurer] Contest Type / Contest NR / DXLog Name / CW Speed 1` | 比赛选择与日志库名 | 建议归**共享层**（俱乐部的统一参赛配置），但 `DXLog Name` 涉及每人的 DB 文件名，需注意 |

## 13. 版本漂移（必须记进实现口径）

证据来源是 **1.0.11031.0**，本机/俱乐部目标版是 **1.0.11469.0**。两版之间键可能增删改名。
因此实现时**不能**假设"键名一定存在"，必须：
1. 白名单用**段+键的模式匹配**（如 `[Port*] ComPortNum*`），而不是硬编码 8 份固定字符串；
2. 合成后**校验匹配数**：白名单键在真实 ini 里**一个都没匹配上 → 拒绝合成并报错**（fail-closed），把"静默冲掉个人项"变成"响亮失败"。这条与我在选项 C 里说的安全网同型，但**现在有了真实键名，它只是防御版本漂移，不是替代证据**。

## 14. 白名单草案（待 human 确认后再进代码）

**个人层（白名单）——取本机值**
- `[EntryWindow] Operator`
- `[Port1]`–`[Port8]`：`ComPortNum*`、`PortSpeed*`、`PortStopBits*`、`DTRFunction*`、`RTSFunction*`、`RadioName*`、`RadioType*`、`IcomCode*`、`IsRadioPort*`、`AssociatedDigWndNr*`
- `[Lpt1]`–`[Lpt3]`：同上族（后缀 9–11）
- `[Winkey]` 全段
- `[Other] Score Reporting Password`（凭据，且永不外发）
- `[Configurer] RecentContest 1..3`
- `[ExternalBroadcast]` 全段
- **界面偏好（颜色/字体/窗口位置/`IsOpen`/`FontSizeAdjustments`/`Graphing`）** → **待 human 决策**，见 §15

**共享层（取服务器下发值）**
- 其余全部：`[Configurer]` 的 Contest Type/NR、`DXLog Name`、`CW Speed 1`、`[Multi User]`、`[RTC]`、以及（若决策为"界面统一"）界面偏好。

**音频族**：**留空 + 挂账**（§11）。

## 15. ~~待 human 拍板~~ → **已拍板（2026-11-03 晚）**

1. **界面偏好算个人层 —— human 选 A「全部归个人」**。白名单因此包含：`[ApplicationColors]` 24 键、
   `[ApplicationFonts]` 5 键、各窗口的 `Left/Top/Width/Height/WindowState`、全部 `IsOpen`、
   `[FontSizeAdjustments]`、`[Graphing]`、以及机器足迹（`[Other] LastVersionExecuted` / `IngorePacketSpotsBefore`、
   `[Function Keys] AHKSettingSetOnce`）。
   **记账**：共享层实际只剩 `[Configurer]` 的参赛设置（`Contest Type`/`Contest NR`/`DXLog Name`/`CW Speed 1`）
   + `[Multi User]` + `[RTC]`。俱乐部将来若要下发更多，那些键未知、需另票取证。
2. **音频设备 —— human 选 B「首版不含，挂新票」**。T5 白名单**不含任何音频键**；
   新票题面：先查清 N1MM 声卡配置落在哪（ini / s3db / 注册表），再实现。在此期间音频设置既不被保护也不被覆盖。

**据此定稿的白名单（首版）**：
- `[EntryWindow] Operator`
- `[Port1]`–`[Port8]`：`ComPortNum*`、`PortSpeed*`、`PortStopBits*`、`DTRFunction*`、`RTSFunction*`、`RadioName*`、`RadioType*`、`IcomCode*`、`IsRadioPort*`、`AssociatedDigWndNr*`
- `[Lpt1]`–`[Lpt3]`：同族（后缀 9–11）
- `[Winkey]` 全段
- `[Other] Score Reporting Password`（凭据；永不外发、永不写日志）
- `[Configurer] RecentContest 1..3`
- `[ExternalBroadcast]` 全段
- 界面偏好全量（见上面第 1 条清单）
- 机器足迹三项
- **音频：无条目（挂账）**

## 16. 本轮明确没做的事

- **没有**把这份 ini 拷进仓库或工作区（它含凭据与私人值）；只记录了 sha256 与**键名**。
- **没有**把 `Score Reporting Password` 的值写进任何文件（本文件里已隐去）。
- **没有**读 `DX grd_log.ini` / `OCEANIASSB grd_log.ini` 的内容（属比赛数据，与配置层无关）。
- **没有**写实现代码；`src/Client/Config/**` 仍不存在。
