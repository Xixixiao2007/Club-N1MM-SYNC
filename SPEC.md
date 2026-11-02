# SPEC — Club-N1MM-SYNC

> 来源：`CONTEXT.md` 的 D1–D16 + 本机 N1MM 实测。凡与 CONTEXT.md 冲突，以 CONTEXT.md 为准。
> 本文件只写"做什么、怎么判定做完"，不写实现步骤。

## 1. 目标与非目标

**目标**：俱乐部在内网/公网自建一台服务，持有 N1MM 程序包、数据包、配置包；Windows 客户端自动对齐"当前推荐版"并完成安装，配置可切换且不覆盖个人设置。

**非目标**（明确不做，见 D5/D10/D14/D12）：
- 不代办公网可达、域名备案、内网穿透、TLS 证书（部署者自理）
- 不做 Web 管理控制台、不做服务器 CLI 管理入口
- 不做每机多版本快照、不做**自动**降级
- 不做公共机/无管理员权限机器的兜底路径（v1）

## 2. 角色与权限矩阵

| 动作 | 成员设备 | 管理员设备 | 说明 |
|---|---|---|---|
| 加入（enroll） | 凭邀请码 | 凭管理员邀请码 | 一次性 |
| 查询组合状态 | ✅ | ✅ | |
| 下载包 | ✅ | ✅ | |
| 上传包 | 仅当 `can_upload` | ✅ | 全局 `uploads_enabled=false` 时非管理员一律拒（D2） |
| 切推荐版 / 设冻结 / 发邀请码 / 删设备 / 撤回包 | ❌ | ✅ | D10 |
| 查看审计日志 | ❌ | ✅ | |

权限一律**服务端**判定，客户端 UI 只做隐藏（D3）。

## 3. 领域模型

### 3.1 实体

- **Device**：一台机器。`id, name, role, can_upload, token_hash, created_at, last_seen_at, revoked_at`
- **Package**：一个发布单元。`id, kind(program|data|config), version, sha256, size, filename, notes, state(draft|published|archived), uploaded_by, uploaded_at`
- **Pointer**（推荐指针）：`kind → package_id`。`program`、`data` 各一个；`config` **没有**单一指针，而是"可选集合"（D6：配置由客户端切换）
- **FreezeWindow**：`start_utc, end_utc`
- **Settings**：`uploads_enabled, weekend_freeze_enabled`
- **Invite**：`code_hash, role, can_upload, expires_at, used_by, used_at`
- **AuditEvent**：`at, device_id, action, payload`

### 3.2 组合状态（客户端要的答案）

```
CompositionState {
  program: { package_id, version, sha256, size } | null
  data:    { package_id, version, sha256, size, files[] } | null
  configs: [{ package_id, version, name, sha256 }]   // 可选项集合
  freeze:  { active: bool, until_utc } | null
  uploads_enabled: bool
  server_time_utc
}
```

`freeze` 由**服务器**判定后下发；客户端不得自行判断周末（D13）。

## 4. API 契约

基址 `http://<host>:<port>/api`，JSON；认证头 `Authorization: Bearer <device-token>`。
监听地址与端口来自配置（`--urls` 或 appsettings），无默认公网假设（D5）。

| 方法 | 路径 | 权限 | 说明 |
|---|---|---|---|
| POST | `/enroll` | 无 | body `{invite_code, machine_name}` → `{device_id, token, role, can_upload}` |
| GET | `/state` | 设备 | 返回 `CompositionState` |
| GET | `/packages/{id}/download` | 设备 | 二进制流；支持 `Range` |
| POST | `/packages` | can_upload | multipart：`kind, version, notes, file` → `{id, sha256}`；重复 sha256 幂等返回已有 id |
| POST | `/admin/pin` | admin | `{kind, package_id}`（仅 program/data） |
| POST | `/admin/settings` | admin | `{uploads_enabled?, weekend_freeze_enabled?}` |
| POST | `/admin/freeze` | admin | `{windows: [{start_utc,end_utc}]}` 整体替换 |
| POST | `/admin/invites` | admin | `{role, can_upload, ttl_minutes}` → `{code}` |
| GET | `/admin/devices` | admin | 列表 |
| DELETE | `/admin/devices/{id}` | admin | 撤销（置 `revoked_at`） |
| POST | `/admin/packages/{id}/state` | admin | `{state}`：draft→published→archived |
| GET | `/admin/audit` | admin | `?limit=` |

**错误**：401 未认证、403 无权限或上传通道关闭、404 不存在、409 状态冲突、413 超限。
**幂等**：`/packages` 以 sha256 去重；`/enroll` 邀请码一次性消费。

## 5. 客户端行为规格

### 5.1 形态

单个 `ClubN1MM.exe`（WinForms），两种入口：
- **托盘常驻**：定时检查、后台下载
- **启动壳**：由快捷方式调起 → 检查 → 必要时安装 → 拉起 `N1MMLogger.net.exe`

### 5.2 首次运行

1. 输入服务器地址 + 邀请码 → `POST /enroll` → 令牌用 **DPAPI（CurrentUser）** 加密存本地
2. 检测本机 N1MM 版本（见 5.3）；未安装则提示"先装一次官方版"
3. 记录 `%LOCALAPPDATA%\ClubN1MM\settings.json`

### 5.3 版本检测（已实测的两条路径）

1. 注册表 `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\N1MM Logger+` 的 `DisplayVersion`
2. 回退：`<安装目录>\N1MMLogger.net.exe` 的 `FileVersion`
3. 两处都取不到 → 视为"未安装"，不静默装

版本比较按**四段数字**逐段比较，不是字符串比较。

### 5.4 更新判定（每次启动壳 + 定时）

```
if 冻结中 → 只提示，不安装
if local < recommended → 下载 → 校验 sha256 → 安装
if local > recommended → 提示"俱乐部已回退到 X，是否降级？"（不自动）
if local == recommended → 无动作
```
- 网络超时 **2 秒**，超时即放弃本次检查、正常启动 N1MM（离线可用）
- 定时默认 **6 小时**；休眠唤醒后补一次

### 5.5 安装

1. 下载到 `%LOCALAPPDATA%\ClubN1MM\cache\<sha256>.exe`（断点续传可选）
2. 校验 sha256；不符即丢弃并报错
3. 运行 `installer.exe /S`（NSIS 静默 —— **T1 已实测生效**：完整包 14s/退出码 0，更新包实测 1.5s）
4. **成功判据 = 安装后重新读取的版本 == 包内版本**（`DisplayVersion` 与 `FileVersion` 交叉确认）
   - ⚠ T1 实测：更新包会返回 **1223（ERROR_CANCELLED）却安装成功**，所以**退出码只记入日志作诊断，不得据此判失败或回滚**
   - 版本未变才判定失败 → 报告并保留旧版
   - 安装前必须确认 `N1MM*` 进程未运行
5. 每次安装写审计事件（服务端 `/state` 上报可选）

提权：默认走 UAC（安装写 `Program Files (x86)`）；设置项 `silent_mode=true` 时改由 SYSTEM 计划任务执行（D9）。

### 5.6 配置合成（D7）

**输入**：服务器下发的配置包（共享层 ini）+ 本机现有 ini（个人层）。

**步骤**：
1. 取 `HKCU\Software\N1MM Logger+` 的 `UserDir`；无此键 → 用 `%USERPROFILE%\Documents\N1MM Logger+` 并提示"N1MM 需先运行一次"
2. 若 `N1MMLogger` 进程在运行 → 要求关闭，不强行终止
3. 解析现有 ini 为 `(section, key) → value`
4. 抽取白名单键为个人层（白名单见 5.6.1）
5. 以共享层为基底，用个人层覆盖白名单键
6. 备份现有 ini 为 `N1MMLogger.ini.bak-<yyyyMMddHHmmss>`
7. 原子写入（临时文件 + 替换）

**5.6.1 私有键白名单（首版）**：必须在拿到真实 ini 后定稿——本机 N1MM 装后从未运行，ini 尚未生成（事实见 CONTEXT.md）。候选集：呼号/操作员（`[Station]` 类）、串口与电台型号（`[Radio*]` 类）、音频设备（`[Audio*]` 类）。**做到这一步之前，白名单以实测 ini 的 section 清单为准，不猜。**

### 5.7 UI（最小集）

- 主窗：当前版本 / 推荐版本 / 数据版本 / 当前配置 / 最后检查时间 / 手动检查按钮 / 切换配置下拉
- 管理员面板（权限为 admin 时可见）：上传包、发布/撤回、切推荐版、设备列表（含撤销）、邀请码生成、冻结设置、审计日志

## 6. 服务器实现约束

- ASP.NET Core minimal API + SQLite；包体存 `<dataDir>/blobs/<sha256>`，DB 只存元数据
- 启动参数：监听地址/端口、数据目录、初始管理员邀请码（首次启动打印到控制台）
- 无 Web UI（D10）；服务器不主动连外网
- 审计：上传、发布、撤回、切推荐版、发邀请码、撤设备 —— 全部落 `AuditEvent`

## 7. 验收（tracer bullets，按阻塞顺序）

| # | 票 | 完成判据 | 验证 |
|---|---|---|---|
| T1 | 静默安装实测 | 官方安装包 `/S` 在本机完成安装且版本变化正确 | 手工：记录命令、退出码、安装前后 `DisplayVersion` |
| T2 | 服务端骨架 | enroll / state / upload / download 可用，权限与通道开关生效 | xUnit 集成测试（WebApplicationFactory），红→绿 |
| T3 | 客户端 enroll + 版本检测 | 能加入、能读本机版本、能拉 `/state` | 手工 + 单测（版本比较四段） |
| T4 | 安装链 | 客户端下载→校验→调安装器→版本复查 | 手工（真机 UAC） |
| T5 | 配置合成 | 合成后 N1MM 保留个人项、拿到共享项；可回滚 | 用两份构造 ini 做单测 + 真机一次 |
| T6 | 冻结与回退 | 冻结期只提示；降级需确认 | 单测（时间边界 UTC 周五 10:00 / 周一 12:00）+ 手工 |
| T7 | 管理员流程 | 上传/发布/切推荐/撤设备全链 | 集成测试 + 手工 |

**测试分层**：单测覆盖纯逻辑（版本比较、冻结判定、ini 合成、权限矩阵）；集成测试覆盖 API；安装与提权必须真机手工，且留下命令与退出码。

## 8. 开放问题（不阻塞 T1–T4）

1. 私有键白名单（需真实 ini）
2. `cty.dat` / `master.scp` 的官方来源与抓取路径
3. 周末冻结默认值（建议默认开）
4. 管理员引导：首次启动打印邀请码 vs 配置文件预置
