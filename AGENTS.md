# AGENTS.md — Club-N1MM-SYNC

> 本工作区运行 Matt Pocock 的 AI-coding 工作流（grilling → to-spec → to-tickets → 一票一会话 implement → code-review → retro）。
> 领域词汇与已拍决策见 `CONTEXT.md`；架构级硬决策见 `docs/adr/`；产品规格见 `SPEC.md`；票在 `tickets/`。
> 会话中断/交接先读 `.scratch/progress.md`（它才是会话快照的权威）。

## Agent skills

issue tracker 由 setup 在首次使用时配置（`docs/agents/issue-tracker.md`）；本仓库的"票"就落在 `tickets/T<n>-*.md`。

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
- 本机 N1MM `1.0.11469`，**从未运行过**（`N1MMLogger.ini` 未生成 → T5 卡在这）。
- **取客户端 exe 的退出码（WinExe GUI 子系统）**：PowerShell 的 `&`/`$LASTEXITCODE` **等不到** GUI 程序（取不到退出码、输出晚于后续语句），`Start-Process` 在本沙箱还报 `Access is denied`。可靠做法是延迟展开：
  ```
  cmd.exe /d /v:on /c "src\Client\bin\Debug\net8.0-windows\ClubN1MM.Client.exe --check & echo EXITCODE=!ERRORLEVEL!"
  ```
  **必须 `/v:on` + `!ERRORLEVEL!`**；用 `%ERRORLEVEL%` 会在**解析整行时**就展开，读到执行前的旧值（实测因此误判成 0，真值是 2）。
- 客户端 `--check` 的 stdout 中文按控制台代码页（936）输出，UTF-8 读会乱码；脚本判定以**退出码**为准，`status:` / `reason:` 两行是 ASCII 可直接 grep。
- **Task Scheduler XML 可以在本机做真 schema 校验（不注册、不写任务库）**：`ITaskService.NewTask(0)` 只分配内存定义对象，给 `ITaskDefinition.XmlText` 赋值时由**真 schema** 解析；全程不调 `RegisterTaskDefinition`。回读属性还能拿到解析器自己翻出来的枚举（`LogonType=3` = InteractiveToken、`RunLevel=0` = LeastPrivilege），比"文本里出现了这个词"强得多。
- 同期实测：**生成的 Task 计划任务 XML 不要写 `<?xml ... encoding="UTF-8"?>` 声明** —— `XmlText` 走 UTF-16(BSTR) 通道，声明写 UTF-8 会被拒（`unable to switch the encoding`）。无声明 + 纯 ASCII 字节最稳；这很可能就是"schtasks 对 UTF-8 任务文件挑食"的根因。
- 计划任务 XML 里两个 **schema 默认值是反的**，必须显式写 `false`，否则笔记本用电池时任务根本不会跑：`DisallowStartIfOnBatteries`、`StopIfGoingOnBatteries`。`CalendarTrigger` 还**必须**有 `<StartBoundary>`。

## 票的纪律（踩过的坑）

- **票面会过期**。票是 grilling/spec 阶段写的，实现推进后事实会漂移。**派活前先按仓库现状审一遍票**：路径是否存在、验证命令是否还能跑、触摸集是否漏了 AC 必需的落点。修正写进任务书 + 票内追加的「实施口径与理由」节，**不要改 AC 原文**。机械核对用 `dsh/tools/check-ticket.ps1 -Ticket tickets/T<n>-*.md`。
- **既有测试断言原则上不动**。若某个断言编码的是"当年未决的默认值"、而 human 现在拍板了，可以且只能改那一条，并在证据里显式列出、用全量通过证明没有第二条。
- **禁区要机械核对**：`git status --porcelain -- <禁区路径>` 输出为空才算没越界。
- **证据落 `.scratch/evidence/T<n>.md`**：AC 逐条对照 + 真实命令与退出码 + 取舍 + 明确没做的事 + 偏离清单。原始测试输出命名 `T<n>-test-output.log`（`.gitignore` 的 `.scratch/evidence/*.log` 会自动忽略它——**别用 `.txt` 绕过**）。
- **计划先写** `.scratch/plans/T<n>.md`（看门狗靠文件变更判活）。
- 实现工人**不执行 git 命令**，提交由 Lead 做。

## 目录约定

- `src/Shared`（契约 + 纯逻辑）、`src/Server`、`src/Client`；测试在 `tests/Server.Tests`、`tests/Client.Tests`（**没有 Shared.Tests**，Shared 的东西就近放进引用它的测试工程）。
- `.scratch/` 放计划、证据、调研、retro；`dsh/tools/` 放工作区工具脚本。
- 工作区根目录只放交付物，不堆临时文件。
