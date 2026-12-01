# 音频配置取证 — 结论：**决定性证据不可得，到此封存**

> ## ⚠ 本文件的结论已于 2026-11-04 被推翻（C9）
>
> 原文 §2 断言「选过声卡的机器上到底写哪个键不可得」，真实原因是**取证方法漏了一条路**：
> N1MM 的 exe 内嵌了一张 `段,键, 默认值` 的**配置目录**（1831 条），音频/设备相关 55 个 (段,键)
> 可以直接读出来，不需要任何一台配过声卡的机器。
>
> - 抽取命令：`python dsh/tools/n1mm-catalog-dump.py`
> - 交叉验证：目录含 `Other,LastVersionExecuted, 0.0.0`；真机 ini 正是 `[Other]LastVersionExecuted=1.0.11469.0`
> - 实测键名清单：`.scratch/evidence/C9-catalog-audio-keys.txt`
> - human 决策（Q21 = A）：**全部音频/设备键归个人层**；实现见 `tickets/C9-audio-keys-personal.md`
>
> **以下原文保留不删**（推理链和复现命令仍有价值，§1 的事实 1–5 全部仍然成立）。
> 引用本文件时请只引用 §1 的**事实**，不要引用 §2 的**结论**。

> 状态：**取证终止**（human 2026-11-03：「音频取证取不了」）。
> 结论先行：**音频键不进白名单**（SPEC 5.6.1 禁猜）。本文件只保存"已经确知的"与"明确不可得的"，
> 免得下一个人从零再找一遍、或者把"没找到"误读成"N1MM 不存音频配置"。

## 0. 一句话

N1MM 的音频配置**确定是 ini 里的配置项**（不是注册表、不是 `.s3db`）——
依据是程序内嵌的 `段,键, 默认值` 配置目录里有音频相关条目；
但**"选过声卡之后到底写进哪个键、值长什么样"这一决定性证据在本机拿不到**，
所以白名单维持**零音频条目**。

## 1. 已确知的事实（可复跑，命令见 §5）

| # | 事实 | 证据 |
|---|---|---|
| 1 | **注册表里没有音频配置**：`HKCU\Software\N1MM Logger+` 只有 **一个值** `UserDir`，无子键 | `Get-ItemProperty 'HKCU:\Software\N1MM Logger+'` |
| 2 | **安装目录没有 `.s3db`/音频配置文件**：全目录只有 `N1MMLogger.net.exe.config` 一个 config 类文件；`Wav/` 只有 `Assist.wav`/`Empty.wav` | 递归 `-Include *.s3db,*.ini,*.xml,*.config,*.db` |
| 3 | **本机 `UserDir` 没有 `.s3db`**：只有 `N1MM Logger.ini`（首运行骨架）、`n1mm logger.ini.Tuesday.bak`、`realtimescorereport.ini`、`LogError.txt` | `Get-ChildItem 'C:\Users\BH4GZK\Documents\N1MM Logger+'` |
| 4 | **程序内嵌了配置目录**，格式是 `段,键, 默认值` 三元组。原文样例：<br>`Configurer,Letters File Path,{WAVDIR}\`<br>`Configurer,Use LoggerPlus Audio, False`<br>`Configurer,IsMuteMic, False`<br>`Configurer,IsRadioCodec, False` / `Configurer,IsRadioCodec 1, False`<br>`Configurer,Monitor, True `<br>`Digital,DigitalMode, 5` / `Digital,Digiwindowfont, MS Sans Serif` | ASCII 扫描 `N1MMLogger.net.exe`（sha256 `b43a4e8f…2abc`），锚点 `DXLog Name` 前后的目录窗口 |
| 5 | 程序里存在**设备选择相关的成员名**：`Radio1.InputMixerDevice` / `Radio1.OutputMixerDevice`（按电台各一份）、`WaveOutputDeviceNumber`、`SetInputMixerDevice` / `SetOutputMixerDevice`、`GetDefaultDevice`；UI 字符串有 `DI1 MMVARI SoundCard`、`Soundcard Setup`、`SoundcardType` | 同一二进制，ASCII/UTF-16 双扫描 |
| 6 | 参考机（已配置机）的 ini **没有任何音频键** —— 但那是因为**那台机器从没配过声卡** | `.scratch/evidence/T5-ini-inventory.md` §8–§16 |

**事实 4 是决定性的方向证据**：N1MM 的持久化配置就是 `[段] 键=值` 的 ini，
音频设置属于这个体系，**不要去注册表和 `.s3db` 里找**（本机也确认那儿没有）。

## 2. 明确不可得的（这就是取证终止的原因）

要定稿白名单，只需要一种证据：**一台配过声卡的机器上，那一行/那几行到底叫什么**。具体是：

1. 在 N1MM 的 `Config` → 声卡页真的选一个播放/录音设备；
2. 正常退出；
3. 把 `N1MM Logger.ini` **diff** 出新增/变化的行（键名即可，值可以脱敏）。

本机做不到（N1MM 从未配置过声卡，ini 是首运行骨架），参考机也拿不到。

**human 2026-11-03 原话：「我没有用过」** —— 即**不存在任何一台"选过声卡"的机器**。
所以这条议题在当前条件下**不可解**，不是"待办"：没有输入，就没有证据，也就不写白名单。
**没有这份 diff，就不写白名单** —— 猜错的后果是"该保留的被共享层冲掉"，比不做更糟。

> 附带一个计划层面的事实（不是缺陷）：既然这台机器上的 N1MM **从未被真正使用过**，
> 那么 T5 的「真机合成」验收、以及任何"真机 ini 长什么样"的判断，都**先需要有人真的用一次 N1MM**
> （至少：选一次声卡/串口/电台、输一次呼号，然后正常退出）。这一步只有 human 能做。

## 3. 本次附带发现的一条**新风险**（与本票无关，但要记账）

事实 4/5 表明音频相关键很可能落在 **`[Configurer]`** 或 **`[Radio1]`/`[Radio2]`** 里，
而 T5 的白名单**只把 `[Configurer] RecentContest*` 归个人层** —— 其余 `[Configurer]` 键归共享层。

推论（**推断，非实测**）：如果管理员用来制作共享层的那台机器**配过声卡**，
共享层 ini 就会带上这些音频键，合成时**覆盖成员本机的音频设置**。

今天的实际风险是**零**（参考机的共享层里没有任何音频键），但它是个将来会咬人的坑。两个便宜对策（都**未实现**，等指派）：

- **A（推荐，不需取证）**：制作共享层时**剥离** `[Configurer]`/`[Radio*]` 里的音频相关键（白名单式黑名单），
  与 T5 已有的"凭据永不外发"同一个位置做；需要先确定剥离清单 → 仍要那份 diff，但可以先用**保守超集**（`*Audio*`/`*Mixer*`/`*Soundcard*`/`*Codec*`/`IsMuteMic`/`Monitor`）挡住。
- **B**：把目录里已确知的音频键加进个人层白名单（`Use LoggerPlus Audio`、`IsMuteMic`、`IsRadioCodec`、`IsRadioCodec 1/2`、`Monitor`、`Letters File Path`）
  —— 但它们**是不是"设备选择"那一组**还没证实，加错等于把俱乐部能下发的东西又让出去一块。

## 4. 修正一条容易误导的表述

T5 证据与进度快照里写过「真实 ini 与 6 个同目录文件里都没有任何音频键」。
这句话**本身没错**（那台机器没配过声卡），但**不能推出"N1MM 没有音频配置键"** ——
事实 4 证明它**有**，只是没写进那份 ini。
以后引用时请带上限定语：**"那份 ini 没有音频键" ≠ "N1MM 不存音频配置"**。

## 5. 复现（只读，不执行目标；脚本在 `dsh/tools/`，`dsh/` 不入 git）

```powershell
# 1) 注册表：只有一个 UserDir
Get-ItemProperty 'HKCU:\Software\N1MM Logger+'

# 2) 安装目录里有 config 类的文件
Get-ChildItem 'C:\Program Files (x86)\N1MM Logger+' -Recurse -File -Include '*.s3db','*.ini','*.xml','*.config','*.db'

# 3) 二进制扫描：程序里有没有音频/设备相关的名字（ASCII + UTF-16 双扫）
powershell -NoProfile -ExecutionPolicy Bypass -File dsh\tools\n1mm-audio-strings.ps1 `
  -Exe 'C:\Program Files (x86)\N1MM Logger+\N1MMLogger.net.exe'

# 4) 把内嵌的配置目录窗口拉出来看（这是 §1 事实 4 的来源）
powershell -NoProfile -ExecutionPolicy Bypass -File dsh\tools\n1mm-config-catalog-probe.ps1 `
  -Exe 'C:\Program Files (x86)\N1MM Logger+\N1MMLogger.net.exe' -Anchor 'DXLog Name'
```

## 6. 本票/本议题的处置

- **音频白名单**：维持零条目（`N1mmIniWhitelist` 一字不改）。
- **音频配置白名单票**：**不开**。取证不可得，开了也只能挂着。
- **§3 的风险**：作为候选记账（`.scratch/progress.md`），等"共享层制作链路"那张票时一起处理 ——
  它本来就要做"导出时剥离敏感/机器相关键"，音频键可以并进去。
- 两个探针脚本保留在 `dsh/tools/`（不入 git），谁拿到一台配过声卡的机器都能直接复跑。
