# AGENTS.md — Club-N1MM-SYNC

> 本工作区运行 Matt Pocock 的 AI-coding 工作流（grilling → to-spec → to-tickets → 一票一会话 implement → code-review → retro）。
> 领域词汇与已拍决策见 `CONTEXT.md`；架构级硬决策见 `docs/adr/`；产品规格见 `SPEC.md`；票在 `tickets/`。
> 会话中断/交接先读 `.scratch/progress.md`（它才是会话快照的权威）。

## Agent skills

issue tracker 由 setup 在首次使用时配置（`docs/agents/issue-tracker.md`）；本仓库的"票"就落在 `tickets/T<n>-*.md`。

**flow skill 现状**：`implement` / `code-review` / `retro` 的 `SKILL.md` 原先在本机不存在（preset 只装了
`ponytail` 与 `ticket-audit`），**2026-11-03 已补进** `~/.dsh/.agent-presets/matt/skills/`，所以"开始 flow 前先读
SKILL.md"这条门禁现在会真的读到东西。若哪天它们又不见了：**按本文件 + 工作流正文 + 票尾「实施口径与理由」执行契约，
不要停工等一个不存在的文件**，并在 retro 里把它记成环境缺口（而不是悄悄跳过 TDD / review）。

## 本机验证命令 —— 唯一的正确形态

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

三条都必须退出码 0。收口时**强制全量重建**再跑测试（`-t:Rebuild`），别用增量构建下结论——增量会掩盖"源码改了但没编"。

### 三条硬禁令（都是本机实测踩出来的）

1. **禁用 `dotnet test`**。本机 vstest testhost 启动即崩 `Win32Exception 5`。测试是普通可执行程序，只能 `dotnet <测试dll>`。票面若写 `dotnet test`，那是过期写法，按上面三条改。
2. **禁 `dotnet build` 不带 `-m:1`**。默认多进程 MSBuild 会死锁（曾 30 个僵死进程、零输出、半小时）。
3. **命令 180 秒无输出即判失败**，不要原样重试。

## 其它环境事实

- **NuGet 不可达**。离线源 `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages`（有 MSTest 3.1.1；**无** xUnit、**无** Microsoft.Data.Sqlite）。**不许加 NuGet 包、不许新建工程**（新工程还得复制那套自定义 TestRunner）。
- **HTTPS 只能 Python + OpenSSL**（本机 Schannel 坏）；代理 `127.0.0.1:7890`。
- **UAC**：`EnableLUA=1` + `ConsentPromptBehaviorAdmin=0` → 提权静默不弹框。N1MM 安装器 manifest 是 `asInvoker`，**必须提权运行**。
- **PowerShell 5.1 是 GBK 陷阱**：`Get-Content` 读无 BOM 的 UTF-8 会*显示*乱码（文件没坏，用 read 工具复核）；给 PowerShell 执行的脚本必须**纯 ASCII**。
- `new HttpListener()` 在 PS 5.1 抛 `PlatformNotSupportedException` → 测试 stub 用 `TcpListener` / `LoopbackHttpServer`。
- **bash 工具实为 PowerShell 5.1**：命令里**不能 `&&`**（用 `;`）；`$变量` 会被包装层吞掉；退出码看工具返回的 `[exit code: N]`。
- dotnet 输出重定向到文件是 GBK 编码；要抓摘要行走管道（`Select-String`）。
- 本机 N1MM `1.0.11469`，**已运行过**（T5 前置调查时跑过一次）。`UserDir` 注册表键存在（`C:\Users\BH4GZK\Documents\N1MM Logger+`），
  ini 已生成但只是**首运行骨架**（2352 B / 43 段 / 79 键，无任何个人项）→ 在本机跑真机配置合成会被 fail-closed **拒绝**，这是预期而非缺陷。
- **取客户端 exe 的退出码（WinExe GUI 子系统）**：PowerShell 的 `&`/`$LASTEXITCODE` **等不到** GUI 程序（取不到退出码、输出晚于后续语句），`Start-Process` 在本沙箱还报 `Access is denied`。可靠做法是延迟展开：
  ```
  cmd.exe /d /v:on /c "src\Client\bin\Debug\net8.0-windows\ClubN1MM.Client.exe --check & echo EXITCODE=!ERRORLEVEL!"
  ```
  **必须 `/v:on` + `!ERRORLEVEL!`**；用 `%ERRORLEVEL%` 会在**解析整行时**就展开，读到执行前的旧值（实测因此误判成 0，真值是 2）。
- 客户端 `--check` 的 stdout 中文按控制台代码页（936）输出，UTF-8 读会乱码；脚本判定以**退出码**为准，`status:` / `reason:` 两行是 ASCII 可直接 grep。
- **Task Scheduler XML 可以在本机做真 schema 校验（不注册、不写任务库）**：`ITaskService.NewTask(0)` 只分配内存定义对象，给 `ITaskDefinition.XmlText` 赋值时由**真 schema** 解析；全程不调 `RegisterTaskDefinition`。回读属性还能拿到解析器自己翻出来的枚举（`LogonType=3` = InteractiveToken、`RunLevel=0` = LeastPrivilege），比"文本里出现了这个词"强得多。
- 同期实测：**生成的 Task 计划任务 XML 不要写 `<?xml ... encoding="UTF-8"?>` 声明** —— `XmlText` 走 UTF-16(BSTR) 通道，声明写 UTF-8 会被拒（`unable to switch the encoding`）。无声明 + 纯 ASCII 字节最稳；这很可能就是"schtasks 对 UTF-8 任务文件挑食"的根因。
- 计划任务 XML 里两个 **schema 默认值是反的**，必须显式写 `false`，否则笔记本用电池时任务根本不会跑：`DisallowStartIfOnBatteries`、`StopIfGoingOnBatteries`。`CalendarTrigger` 还**必须**有 `<StartBoundary>`。
- **Win32 `ReplaceFile`（.NET 的 `File.Replace`）在本机被拒**：`System.UnauthorizedAccessException: Access to the path is denied`
  （工作区与 `%TEMP%` 都一样，且失败干净——目标文件不变、备份不生成）。同卷原子替换只能用 `File.Move(src, dst, overwrite: true)`
  （即 `MoveFileEx(MOVEFILE_REPLACE_EXISTING)`）。要"先备份再原子替换"就拆两步：`File.Copy` 备份 → `File.Move` 覆盖；
  备份路径**必须不存在**（重名要响亮失败，绝不能覆盖或删除既有备份）。T5 的 `PhysicalConfigFileSystem` 是现成实现。
- **PowerShell 5.1 跑在 .NET Framework 上，凡是 .NET 8 的文件/编码 API 结论都不能由 PS 探针背书**。
  实测坑：`[System.IO.File]::Move($src,$dst,$true)` 在 PS 5.1 报 `Cannot find an overload for "Move" and the argument count: "3"`
  —— 那是**没有三参重载**，不是"操作失败"。要看 .NET 8 的真实行为，**写一条测试**（T5 的
  `AC5_real_file_system_end_to_end_replaces_and_backs_up` 就是这么把"Move 可用"变成机器证据的）。
- **别用 PowerShell 往返改源码**：`Get-Content -Raw` + `Set-Content` 会把无 BOM 的 UTF-8 按 GBK 读坏
  （实测：一条 Python 中文注释变乱码、并吞掉换行 → `IndentationError`）。改文件只用编辑工具，不走 PS 往返。
- **`Select-Object -First N` 会提前终止上游管道**：同一命令里用 `Tee-Object` 写的日志会被截断
  （实测：测试日志尾部连同"合计：通过 X，失败 Y"一起消失，总数凭空少）。抓日志先 `| Out-File <log>`，再单独读文件。
- **仅大小写不同的 `File.Move(src, dst, overwrite:true)` 会成功，且把目录项改成 `dst` 的拼写**
  （`MoveFileEx(REPLACE_EXISTING)`，C12 探针实测：`master.scp` → 写 `MASTER.SCP` 后目录里只剩 `MASTER.SCP`）。
  所以"落盘名用磁盘既有拼写"必须先按大小写不敏感找到既有路径，再拿那条路径去替换 —— 否则会悄悄改用户文件名。
- **`File.Copy(overwrite:false)` = Win32 `CopyFileW(bFailIfExists=TRUE)`**：目标存在时返回 0
  （`ERROR_FILE_EXISTS`=80 / `ERROR_ALREADY_EXISTS`=183），既有文件原样保留。Python 的 `shutil.copyfile`
  **不是**同一原语（会用 `open(dst,'wb')` 截断）—— 拿它当探针会得出相反的结论。
- **N1MM 的真实 ini 文件名带空格**：`N1MM Logger.ini`（票面/SPEC 写的 `N1MMLogger.ini` 是抽象名，两者都要能处理）。
  备份名 = `<实际命中的文件名>.bak-<yyyyMMddHHmmss>`，即真机上是 `N1MM Logger.ini.bak-…`。

## 票的纪律（踩过的坑）

- **票面会过期**。票是 grilling/spec 阶段写的，实现推进后事实会漂移。**派活前先按仓库现状审一遍票**：路径是否存在、验证命令是否还能跑、触摸集是否漏了 AC 必需的落点。修正写进任务书 + 票内追加的「实施口径与理由」节，**不要改 AC 原文**。机械核对用 `dsh/tools/check-ticket.ps1 -Ticket tickets/T<n>-*.md`。
- **既有测试断言原则上不动**。若某个断言编码的是"当年未决的默认值"、而 human 现在拍板了，可以且只能改那一条，并在证据里显式列出、用全量通过证明没有第二条。
- **禁区要机械核对**：`git status --porcelain -- <禁区路径>` 输出为空才算没越界。
- **证据落 `.scratch/evidence/T<n>.md`**：AC 逐条对照 + 真实命令与退出码 + 取舍 + 明确没做的事 + 偏离清单。原始测试输出命名 `T<n>-test-output.log`（`.gitignore` 的 `.scratch/evidence/*.log` 会自动忽略它——**别用 `.txt` 绕过**）。
- **计划先写** `.scratch/plans/T<n>.md`（看门狗靠文件变更判活）。Lead 审计划时**逐字读**：
  内部自相矛盾（例如"编号顺序说 A 在 B 之前、末尾一句话又说 A 在 B 之后"）只有逐字读才抓得到，T5 就有一处。
- **凡涉及 OS 级原语的票，计划门先做探针**：文件替换/备份、注册表读写、进程枚举、计划任务、提权、编码——
  要求在计划里附一条 **≤10 行、可复跑**的探针（实测该原语在本机可用）与它的输出。
  T5 的教训：`File.Replace` 在本机被拒这件事，是在**实现中段、24 条用例写完**后才发现的；
  一条 2 分钟的探针本可以在计划门就把它变成设计输入。
- **交接/证据里的"机械校验"节必须填实数**：`sha256` 清单、环境快照这类节若留着模板占位
  （`（替换本行：path/to/artifact sha256:0000…）`），子会话就只能凭空核——要在交接正文里核对，
  或在证据里写一句"该节为空，校验不可执行"。T5 的交接两份校验节都是占位，实际情况是正文给了 hash、我按正文核的。
- 实现工人**不执行 git 命令**，提交由 Lead 做。

## 目录约定

- `src/Shared`（契约 + 纯逻辑）、`src/Server`、`src/Client`；测试在 `tests/Server.Tests`、`tests/Client.Tests`（**没有 Shared.Tests**，Shared 的东西就近放进引用它的测试工程）。
- `.scratch/` 放计划、证据、调研、retro；`dsh/tools/` 放工作区工具脚本。
- 工作区根目录只放交付物，不堆临时文件。
