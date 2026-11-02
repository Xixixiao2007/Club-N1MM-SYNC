# T0 — 获取官方安装包（人工票）

- **阻塞边**：无
- **阻塞谁**：T1
- **规模**：人工约 5 分钟

## AC（可判定）

工作区内存在一个官方 N1MM Logger+ 安装包（形如 `N1MM-Logger-1.0.10xxx.exe`），并记录：

1. 文件路径
2. 来源 URL
3. 文件大小
4. SHA256

## 触摸集

- `.scratch/vendor/<安装包>`（新建）
- `.scratch/evidence/T0.md`（新建）

## 验证命令

```powershell
Get-FileHash '<安装包路径>' -Algorithm SHA256
(Get-Item '<安装包路径>').Length
```

## 现状（已核实）

本机 `Downloads` / `Desktop` / `Documents` 已搜索，**无任何 N1MM 安装包**。agent 试过经代理直取：站点可达（Python+OpenSSL 通），但下载被官方会员插件挡住（详见 `.scratch/evidence/T0.md`）→ **改由人工下载**（已与 human 确认）。

## 人工下载步骤

1. 注册/登录 `https://n1mmwp.hamdocs.com/`（站点启用 Pie Register 会员插件）
2. 下载**两个**包（顺序不能省）：
   - **完整安装包 `1.0.11364`**（2026-07-21）—— 本机现装 `1.0.10715` 太旧；更新包是补丁式，需要先有对应基础版本
   - **最新更新包 `1.0.11469`**（2026-10-20，约 5.33 MB）
3. 放进 `C:\DSHproj\Club-N1MM-SYNC\.scratch\vendor\`（不存在则新建）
4. 告知文件名，agent 接手 T1

若注册卡审批一时下不来：**只下完整安装包即可**，T1 只需要"一个能静默安装的包"。

## 禁止

不要从非官方来源获取（第三方网盘/论坛附件）—— 来源不可控。
