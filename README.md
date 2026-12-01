# Club-N1MM-SYNC

俱乐部内网的 **N1MM Logger+ 版本 / 数据 / 配置同步器**：一台自建服务器 + 一个 Windows 客户端，
把"所有人用的是同一个版本、同一套配置"从口头约定变成机器保证。

> **为什么需要它**：N1MM Logger+ 的官方自动更新服务在中国大陆不可用；俱乐部想要"服务器持有版本包，
> 成员机器自动跟上"，只能自建。本仓库就是这套东西的**自建**实现——不伪造 TLS 证书、不补丁官方二进制。

## 现状（v0.1.0）

| 能力 | 状态 |
|---|---|
| 服务端：邀请码换设备令牌（enroll）、组合状态（`/state`）、包上传/下载、推荐版钉住、冻结窗口、设备列表与撤销、审计 | ✅ 可用 |
| 客户端：加入俱乐部、检测本机 N1MM 版本、自动更新周期（`--check`）、`/S` 静默安装、冻结期只提示、降级需确认、计划任务驱动、主窗与管理面板 | ✅ 可用 |
| 配置：共享层 + 个人层 → 合成生效 `N1MM Logger.ini`（含音频键全归个人层的实测白名单），**已接入更新周期** | ✅ 可用（成员在设置里选定配置包即生效；N1MM 运行时会拒绝并提示） |
| 数据：`wl_cty.dat` / `MASTER.SCP` 由服务端按版本下发，**客户端落地到 `UserDir\SupportFiles\`** | ✅ 可用（备份 + 原子替换 + sha256 校验） |
| 共享层导出：管理员从本机 ini 导出共享层，**自动剥离个人项与凭据** | ✅ 可用（`--export-shared`） |

已知限制、决策依据与实测环境事实都在 [`CONTEXT.md`](CONTEXT.md)（决策 D1–D22）与
[`SPEC.md`](SPEC.md)；`tickets/` 是实施票，`.scratch/evidence/` 是每张票的机器证据。

## 组成

```
src/Shared     契约与纯逻辑（组合状态模型等）
src/Server     ASP.NET Core minimal API + SQLite（Windows 走 winsqlite3 P/Invoke，Linux 走托管实现）
src/Client     WinForms：托盘常驻 + 启动壳 + 配置切换 UI + 调安装器 + 版本探测
tests/         两个**普通可执行程序**形态的测试宿主（不用 vstest）
```

## 快速开始

### 运行前提

Release 里的产物是**框架依赖**发布（构建机离线，拿不到 self-contained 需要的 runtime pack）：

- 服务器：.NET 8 **ASP.NET Core Runtime**（`dotnet-runtime` + ASP.NET Core 运行时）
- 客户端：.NET 8 **Desktop Runtime**（WinForms）

要自包含（目标机不装 .NET）也可以，在能访问 NuGet 的机器上：

```powershell
dotnet publish src/Server -c Release -r win-x64 --self-contained -o out\server
dotnet publish src/Client -c Release -r win-x64 --self-contained -o out\client
```

### 1. 起服务器

```powershell
dotnet publish src/Server -c Release -o out\server
.\out\server\ClubN1MM.Server.exe --urls http://0.0.0.0:8080 --data-dir .\data
```

首次启动会在控制台打印一条**管理员邀请码**（明文只出现一次；库里只存散列）：

```
[ClubN1MM] 服务端首次启动，还没有任何管理员设备。
[ClubN1MM] 管理员邀请码: ABCDE-FGHJK-MNPQR-STUVW
```

可配置项（命令行长键 = 同名配置键 = `CLUBN1MM_` 前缀环境变量）：

| 项 | 说明 |
|---|---|
| `--urls` | 监听地址/端口（D5：不假设公网可达，由部署者决定） |
| `--data-dir` | 数据目录（SQLite 与包体） |
| `--admin-invite-code` | 预置管理员邀请码（不预置则自动生成并打印） |
| `--admin-invite-ttl-minutes` | 管理员邀请码有效期 |
| `--data-cty-url` / `--data-scp-url` | 两份数据的上游地址（默认官方源） |

### 2. 客户端加入

```powershell
dotnet publish src/Client -c Release -o out\client
.\out\client\ClubN1MM.Client.exe
```

输入服务器地址 + 邀请码完成加入（令牌用 DPAPI 加密存本地）；之后由托盘常驻或计划任务驱动自动检查。

```powershell
.\out\client\ClubN1MM.Client.exe --check          # 跑一次更新周期，退出码表达结局
.\out\client\ClubN1MM.Client.exe --register-task  # 注册驱动 --check 的计划任务
```

## 构建与测试

本机（Windows）唯一正确的验证形态：

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

三条都必须退出码 0。**测试宿主是普通可执行程序**（本机 vstest testhost 启动即崩），
所以不要用 `dotnet test`；`-m:1` 也是必须的（多进程 MSBuild 在本机会死锁）。
CI（GitHub Actions，`windows-latest`）跑的是同一组命令。

## 已知限制（v0.2.0）

1. **没有主窗 UI**：配置选择目前来自 `settings.json` 的 `selectedConfigPackageId` 与 `--check`，
   主窗下拉切换与状态呈现尚未做（C15）。**配置要生效需先手工写一次这个字段**（或用管理面板上传后配置好）。
2. **冻结期只停"装版本"**（D21）：配置与数据落地在冻结窗口内**照常执行**——这是 human 拍板的口径，
   不是遗漏；管理员在赛前推新配置会在比赛期间生效。
3. **客户端没有单实例互斥**：同一台机器同时跑两次 `--check` 未见互斥（计划任务周期远大于单次执行，实际风险低）。
4. **仅 Windows**：客户端依赖 WinForms / DPAPI / 注册表；服务端在 Windows 上走 `winsqlite3.dll`，
   Linux 路径已抽象但未在本仓库的 CI 上验证。
5. **一台 N1MM 同一时刻只允许一个实例**——这是 N1MM 自身的限制，不是本工具的选择。
6. **Release 产物是框架依赖发布**：构建机离线拿不到 runtime pack，所以需要目标机装 .NET 8 运行时
   （见上文「运行前提」；自包含构建命令也给了）。

## 文档索引

- [`CONTEXT.md`](CONTEXT.md) — 领域词汇、已拍决策 D1–D20、实测环境事实
- [`SPEC.md`](SPEC.md) — 行为规格与验收
- [`docs/adr/`](docs/adr/) — 架构级硬决策
- [`tickets/`](tickets/) — 实施票（含"票面过期"的修正口径）
- [`CHANGELOG.md`](CHANGELOG.md) — 版本变更

## 许可

[MIT](LICENSE)。
