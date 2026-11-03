# T15 — 让自动更新真正发生（enroll 成功后自动注册计划任务 + 检查结局落盘）

- **阻塞边**：T12（`--check`）、T13（`--register-task`）
- **阻塞谁**：无（它是"客户端真的会自动更新"的最后一块）
- **规模**：M
- **human 决策**（2026-11-03，"按你的规划来"）：**方案 A** ——
  首次运行 enroll **成功后自动注册**计划任务；`--register-task` 保留为手动兜底（部署者仍可单独跑）。

## 由来（现状是真的断在两处）

1. **机制齐了，但没人按下开关**：T13 交付了 `--register-task`（登录时 + 每小时，当前用户 + 最小权限），
   但**装完之后没有任何生产代码调用它**。净效果：真机上自动更新仍不会发生。
2. **计划任务的结局没人收**：`--check` 的 status/reason/退出码在后台跑完就没了 ——
   失败是**静默**的，运维只能靠猜。需要一个落盘痕迹。

## AC（可判定）

1. **enroll 成功的路径上自动注册**：首次运行 enroll 成功后，客户端自动注册那个 per-user 计划任务
   （复用 T13 的注册器，**不新写一套**）。
2. **失败不拖累 enroll**：注册失败（`schtasks` 非零、找不到 exe 等）**不得**让 enroll 变成失败 ——
   用户的头等目标是注册成功。但失败必须**可见**（写进第 3 条的日志 + 一条可读消息），**不许静默吞掉**。
3. **检查结局落盘**：`--check` 每次跑完向 `%LOCALAPPDATA%\ClubN1MM\update-check.log` **追加一行**
   （UTC 时间 / status / reason / 退出码），用于事后排查"昨晚为什么没更新"。
   - 必须**有界**：超过阈值就滚动/截断（例如保留最近 N 行或单文件上限 ~64 KB），不许无限增长。
   - 写日志失败**不得**影响 `--check` 的退出码（日志是观测，不是功能）。
4. **幂等**：重复 enroll / 重复注册不产生第二个计划任务（T13 的注册器已保证覆盖语义，这里钉住调用语义）。
5. **手动兜底保留**：`--register-task` 仍可单独使用，行为不变。
6. **测试绝不真注册**：注册经可注入执行器（T13 已有 `IScheduledTaskRunner`），测试用假件；
   用例断言"enroll 成功 → 注册器被调用一次；enroll 失败 → 一次都没调；重复 enroll → 仍只有一次注册动作"。
7. 既有 **70 服务端 / 162 客户端** 全绿、**断言不改**；全解决方案构建 0 错。

## 触摸集

- `src/Client/Enrollment/**`（enroll 成功后触发注册的接缝）
- `src/Client/Update/**`（日志写入者；复用 `ScheduledTaskRegistrar`，不复制）
- `src/Client/Storage/**`（若日志路径需要复用处）
- `tests/Client.Tests/**`
- `.scratch/plans/T15.md`、`.scratch/evidence/T15.md`

## 禁止

- 加托盘、起常驻定时器、开机自启（D8 已选计划任务）
- **真注册/真删除**本机计划任务（测试用假执行器）
- 改 `src/Shared/**`、`src/Client/Ui/**`、`src/Server/**`、`ClubN1MM.sln`、`CONTEXT.md`、`SPEC.md`
- 改任何既有断言
- 真实外网请求
- 执行 git 命令

## 验证命令

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线下限：服务端 **70**、客户端 **162**。

**测试分层**：③ 全高风险套件（动了客户端入口/注册表外设交互）。

## 实施口径与理由（2026-11-03 派活前审票补记；**AC 原文未改**）

1. **触摸集补一处：`src/Client/Program.cs`（只加一个实参）**
   原触摸集漏了 AC3 的落点。`--check` 的生产装配在 `Program.Main`：
   `UpdateCheckRunner.RunAsync(UpdateCycle.CreateDefault(), Console.Out)`。
   日志写入者必须由这个组合根注入 —— 否则要么把文件 I/O 藏进 `UpdateCycle`（既有 20+ 条用例
   会跟着写盘），要么让 `RunAsync` 的默认行为变成"测试也写真磁盘"。所以补一行实参
   `UpdateCheckLog.CreateDefault()`。**不搬动任何分支顺序**：三条命令行分支仍排在 WinForms 初始化之前。
2. **注册的接缝在 `EnrollmentService.EnrollAsync`（`_store.Save(...)` 之后），不在 `Ui/**`**
   `Ui/FirstRunController` 在禁区里，而 `EnrollmentService` 同时被 UI 路径与将来任何命令行路径使用，
   是唯一不重复的接缝。UI 代码零改动，生产装配由 `CreateDefault` 负责。
3. **AC2 的"一条可读消息"落在 `EnrollmentOutcome` 上 + 日志行**
   `Ui/**` 禁改，所以消息不进窗体（窗体文案是既有债务 C6）。做法：`EnrollmentOutcome`
   追加一个**末位可选**字段承载 `ScheduledTaskResult`（已有 `Outcome` + `Message` 两个可读字段），
   并把同一结论写进第 3 条的日志。既有构造点（服务内唯一一处）不受影响。
4. **AC4 的调用语义**：每次 enroll 成功恰好一次 `RegisterAsync`；重复 enroll = 再调一次，
   "不产生第二个任务"由 T13 的 `/f` 覆盖语义保证。**不**加"已注册就跳过"的前置查询 ——
   那会多一次 `schtasks` 往返和一个新失败面，而目标状态本就由 `/f` 达成。
5. **AC3 的日志口径**：与 `settings.json` 同目录（生产即 `%LOCALAPPDATA%\ClubN1MM\update-check.log`），
   单行、`UTC ISO-8601 + status + reason + exit`；单文件上限 **64 KB**，超限按行对齐保留尾部；
   写入失败**一律吞掉**，不影响退出码；reason 里的换行压成空格（`schtasks` 输出可能多行）。
6. **注册结局的词表**：直接复用 `ScheduledTaskOutcome` 的枚举名（`Registered` / `RegisterFailed`），
   不新造一套；`exit` 用 `ScheduledTaskResult.ExitCode`。日志里**绝不得出现设备令牌**——
   既有 `AC1_token_on_disk_is_encrypted_not_plaintext` 会把同目录每个文件都读一遍。
7. **可注入性**：`EnrollmentService` 新增参数**全部可选且默认 null**（null = 不做注册），
   这样既有 162 条用例的构造点一字不改；生产装配由 `CreateDefault` 提供真 `schtasks`。
   另加一条反射用例钉住 `CreateDefault` 确实把注册器接上了（T13 已有同型先例
   `AC6_the_registrar_cannot_be_built_without_an_injected_runner`）。
8. **`--check` 日志的传递方式**：`UpdateCheckRunner.RunAsync` 末尾追加可选参数
   `IUpdateCheckLog? log = null`（null = 不写日志，既有 3 处调用点不动）。
