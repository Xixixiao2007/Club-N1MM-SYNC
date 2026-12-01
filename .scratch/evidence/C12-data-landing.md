# C12 第零步 —— 数据包落点取证（只读）

**问题**：`wl_cty.dat` 与 `master.scp` 在 N1MM 用户目录里的**确切落点**是什么？
**结论**：`<UserDir>\SupportFiles\` —— 不是 `SystemFiles\`，也不是安装目录。
本机 UserDir = `C:\Users\BH4GZK\Documents\N1MM Logger+`（与 `T5-ini-inventory.md` §0 一致）。
磁盘上的实际文件名：`wl_cty.dat`、**`master.scp`（小写）**。

## 证据 1 —— 真目录直接观测（最便宜的那条路）

命令：

```powershell
$u = "C:\Users\BH4GZK\Documents\N1MM Logger+"
Get-ChildItem "$u\SupportFiles" | Select-Object Length,Name
Get-ChildItem "$u\SystemFiles"  | Select-Object Length,Name
Get-ChildItem $u -Recurse -File -Filter "wl_cty.dat"
Get-ChildItem $u -Recurse -File -Filter "master.scp"
```

观测（节选，完整输出见 `.scratch/evidence/C12-landing-probe.log`）：

- `SupportFiles\`（21 个文件）里**有** `wl_cty.dat`（58273 B）与 `master.scp`（249690 B），
  同目录还有 `ARRLSections.sec`、`callsign.pat`、`StatesAndProvinces.sec` 等 contest 数据文件。
- `SystemFiles\` 只有 `DefaultSettings.txt`（49031 B）与 `DX grd_log.ini`（1313 B）—— **两个数据文件都不在**。
- 全 UserDir 递归搜索：`wl_cty.dat` 与 `master.scp` **各恰好一份**，都在 `SupportFiles\`。

文件身份核对（证明不是同名无关文件）：

- `wl_cty.dat` 首行：`Sov Mil Order of Malta:   15:  28:  EU:   41.90:   -12.43:    -1.0:  1A:` → CTY 国家表（Win-Test/ADIF 格式）。
- `master.scp` 首行：`# Release 2020.03.02.00 / # by Stu Phillips, K6TU` → Super Check Partial 呼号库。

## 证据 2 —— `N1MMLogger.net.exe` 内的路径字符串

命令：`python dsh/tools/n1mm-datapath-scan.py`（只读字节扫描，脚本不入 git）

观测：

| 偏移 | 命中 | 读法 |
|---|---|---|
| `0x92bfbc` | `r folder C:\Users\{user}\Documents\N1MM Logger+\SupportFiles. Every callsign in the file should have comma a` | **exe 内置帮助文本直接写出落点目录**（呼号历史文件） |
| `0x92c2a4` | `ced into C:\Users\{user}\Documents\N1MM Logger+\SupportFiles folder and it should have one or several lines` | 同上的第二条独立文案 |
| `0x566d36` | `get_FolderPathUserSupportFiles` | exe 有**专用的"用户支持文件目录"属性**（与 `get_FolderPathUserCallHistoryFiles` 并列） |
| `0x929883` 等 12 处 | `wl_cty.dat` | 均出现在用户可见文案里（"countries from wl_cty.dat file"），非路径拼接 |
| — | `master.scp` / `MASTER.SCP` / `Master.scp` | **字面量 0 处** → 该文件名不是硬编码字符串，由属性/资源配置决定 |

**读法**：exe 自己把 `SupportFiles` 认作"user support files"目录，且内置帮助文案把
`C:\Users\{user}\Documents\N1MM Logger+\SupportFiles` 写死为数据文件落地处。
`master.scp` 没有字面量这一条**不构成反证**——它说明名字来自运行时配置/资源，
而磁盘上它确实躺在 `SupportFiles\`（证据 1）。

## 证据 3 —— `RevisionHistory.txt`（官方变更史，792371 B）

命令：`Select-String -Path "C:\Program Files (x86)\N1MM Logger+\RevisionHistory.txt" -Pattern 'SCP|cty\.dat|master\.scp'`（前 25 条）

关键行：

| 行 | 原文 | 读法 |
|---|---|---|
| L5196 | `wl_cty.dat: Updating to latest version for new installations (Coded by KU7T)` | 这两个文件随版本更新 |
| L5197 | `master.scp: Updating to latest version for new installations (Coded by KU7T)` | 同上 |
| L5266 / L5267 | 同 L5196/L5197 的另一次版本更新 | 反复更新 |
| L5921 | `Check Window: Clearing cache immediately after new master.scp is downloaded (version can be checked by typing VER in EW)` | **N1MM 自己就地下载更新 `master.scp`** —— 它是用户数据，不是只读安装文件 |
| L1609 | `Block updating wl_cty.dat for contests using cty_CQM.dat file` | 同上，`wl_cty.dat` 也会被就地更新 |
| L5656 / L5657 | `Updated Master.scp to version VER20150603` / `Updated wl_cty.dat to version CTY-2507` | 官方同时使用 `Master.scp`/`master.scp` 两种大小写 |

`install.log`（64900 B）对 `SupportFiles|wl_cty|master.scp` **零命中** → 安装器不直接铺这些文件。

**时间戳**：两文件 `CreationTime = LastWriteTime = 2026/11/3 12:37:30`，正是本机首次运行 N1MM 的时刻
（`progress.md` 记载 T5 前置调查时跑过一次）→ **这两个文件是 N1MM 首次运行时自己写进 `UserDir\SupportFiles` 的**。

## 结论（AC 以此为准）

| 服务端文件名（白名单） | 落点目录 | 落盘文件名 |
|---|---|---|
| `wl_cty.dat` | `<UserDir>\SupportFiles\` | `wl_cty.dat` |
| `MASTER.SCP` | `<UserDir>\SupportFiles\` | `master.scp` |

**大小写口径**：本机磁盘上是 `master.scp`；N1MM 自己的文档两种大小写都写（`WL_CTY.DAT` / `Master.scp`）。
Windows 文件系统大小写不敏感 → 写 `MASTER.SCP` 与写 `master.scp` 命中的是**同一个文件**。
因此实现上：**白名单按 `OrdinalIgnoreCase` 判定**（服务端给哪种大小写都认），
**落盘名用磁盘上的既有拼写**（`master.scp`），这样备份名 `master.scp.bak-<ts>` 与人工排查时看到的文件名一致。

**明确没做的事**：没有真的写入/替换这两个文件（第零步只读取证；真机落盘验收不在本票）。

## 复现命令

```powershell
# 证据 1
Get-ChildItem "C:\Users\BH4GZK\Documents\N1MM Logger+\SupportFiles" -Filter *.dat
Get-ChildItem "C:\Users\BH4GZK\Documents\N1MM Logger+\SystemFiles"
# 证据 2
python dsh/tools/n1mm-datapath-scan.py
# 证据 3
Select-String -Path "C:\Program Files (x86)\N1MM Logger+\RevisionHistory.txt" -Pattern 'master\.scp|cty\.dat'
```
