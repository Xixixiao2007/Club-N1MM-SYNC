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
