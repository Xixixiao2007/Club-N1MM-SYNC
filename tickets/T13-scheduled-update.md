# T13 — 用计划任务驱动自动检查（关闭 D8 留白：选定「计划任务」而非常驻托盘）

- **阻塞边**：T12（`--check` 入口）
- **阻塞谁**：无（它是"客户端真的会自动更新"的最后一块）
- **规模**：M
- **由来**：T12 交付了 `ClubN1MM.Client.exe --check`（跑一次更新周期、退出码可判），但**没有任何东西去驱动它** —— 客户端实际仍不会自动检查更新。
  human 2026-11-03 拍板：**用 Windows 计划任务**（不选常驻托盘）。

## 关键约束（技术性，不是偏好）

1. **必须以「当前登录用户」身份运行**，不能是 SYSTEM / 其他账户。
   设备令牌是 **DPAPI 按用户加密**的（`DpapiTokenProtector`）；换用户上下文就解不开 → `--check` 恒返回 `NotEnrolled`（退出码 2），自动更新静默失效。
2. **不得要求管理员提权**。注册一个"仅当前用户、最小权限"的计划任务不需要提权；若某步需要提权，说明方案选错了。
3. **`--check` 不得弹任何窗体**（T12 已保证），所以计划任务在后台跑不会打扰用户。

## AC（可判定）

1. **注册器**：新增一个组件，按"当前 exe 路径 + `--check`"生成计划任务并注册/覆盖（幂等：重复执行不产生第二个任务）。
2. **两个触发器**，覆盖 D8 的两条通道：
   - **登录时**（对应 D8 的"启动时检查"）
   - **每小时重复**（对应 D8 的"定时检查"）
   失败不阻塞用户登录；错过的运行不必补跑。
3. **以当前交互用户身份 + 最小权限**运行：生成的计划任务配置里能机械核对出 `InteractiveToken`（或等价）与最低运行级别；**不含**系统账户。
4. **命令行开关，不碰 UI**：`ClubN1MM.Client.exe --register-task` 注册；`--unregister-task` 移除。**不改 `src/Client/Ui/**`**。
   - 注册/移除各自幂等，成功打一行给脚本看的 ASCII 状态，退出码：成功 `0`、失败 `1`。
   - 未注册时 `--unregister-task` 也返回 `0`（"目标状态已达"），但输出区分"原本就没有"与"已移除"。
5. **失败要响**：注册失败（`schtasks` 非零退出、找不到 exe 路径等）→ 输出可读原因 + 退出码 `1`，**不许静默吞成成功**。
6. **测试绝不真注册任务**：注册动作必须经可注入的执行器（进程运行器），测试用假件断言"生成的命令/XML 正确"，并证明**本机任务列表没被动过**。
7. 既有 **67 服务端 / 130 客户端**测试全绿、断言不改；全解决方案构建 0 错。

## 实现口径（Lead 定，写进票内理由）

- **用 `schtasks.exe` + XML 文件**（`/create /xml <file> /tn <name> /f`），而不是多次 `/create`：
  `schtasks` 的命令行 `/sc` 一次只表达一种调度，要"登录时 + 每小时"两个触发器就得上 XML。
- XML 里必须带：两个触发器（`LogonTrigger` / 每小时 `CalendarTrigger`）、`LeastPrivilege`（或等价最低权限）、当前用户上下文。**不要** `HighestAvailable`。
- 任务名固定（例如 `ClubN1MM\UpdateCheck`），便于幂等覆盖与卸载。
- 生成的 XML 是**纯 ASCII**（避免 PS/schtasks 的编码坑）。

## 触摸集

- `src/Client/Update/**`（注册器 + XML 生成 + `--register-task`/`--unregister-task` 执行器）
- `src/Client/Program.cs`（加两个命令行分支，与 `--check` 并列、同样排在 WinForms 初始化之前）
- `tests/Client.Tests/**`（新增用例）

## 禁止

- 加托盘 `NotifyIcon`、起常驻定时器、开机自启（D8 已选计划任务，这些不做）
- 真注册/真删除本机计划任务（测试里用假执行器）
- 改 `src/Shared/**`、`src/Client/Ui/**`、`src/Client/Installer/**`、`src/Client/Api/**`
- 改任何既有断言
- 真实外网请求
- 执行 git 命令

## 验证命令

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线下限：服务端 **67**、客户端 **130**。

**测试分层**：③ 全高风险套件（动了客户端入口与外部系统交互：全解决方案构建 + 两个模块完整套件）。

## 实施口径与理由（实现时追加，不改上面任何 AC 原文）

来源：`.scratch/evidence/T13.md`（AC 逐条对照 + 生成的 XML 全文 + 真解析器校验输出 + 取舍 + 残留风险）。

### 落点

- `src/Client/Update/ScheduledTaskDefinition.cs` —— 纯定义：任务名 `ClubN1MM\UpdateCheck`、当前用户、XML 全文、`schtasks` 参数表。不碰磁盘/进程，所以 AC3 可以逐元素核对。
- `src/Client/Update/ScheduledTaskRunner.cs` —— `IScheduledTaskRunner`（唯一外部出口，**必填注入**）+ `SchTasksProcessRunner`（`ArgumentList` 而不是拼命令行，空格/特殊字符由运行时加引号）。
- `src/Client/Update/ScheduledTaskRegistrar.cs` —— 写临时 XML → 调执行器 → 删临时文件；注册/卸载的结局枚举与退出码映射（成功 0 / 失败 1）。
- `src/Client/Update/ScheduledTaskCommandRunner.cs` —— 两个开关的执行器（照 `UpdateCheckRunner` 的形状：`IsRequested` 精确匹配 / `RunAsync` 返回 int / stdout 定长三行）。
- `src/Client/Program.cs` —— 两个新分支与 `--check` **并列**，都排在 `Application.SetHighDpiMode` 之前（结构性不初始化 WinForms）。

### XML 的关键取舍（都是"能注册成功"优先）

1. **不写 `<?xml ... encoding=...?>` 声明**：计划任务 XML 会经过 Task Scheduler 的 XML 解析器；当内容以 UTF-16(BSTR) 送进去时，声明 `encoding="UTF-8"` 会直接报
   `(1,40)::ERROR: unable to switch the encoding`（本票实测）。去掉声明后同一份字节被接受。
2. **`StartBoundary` 取"今天 00:05 本地时间"**（不是固定字面量）：固定在将来会让小时级重复在到达那天之前不生效；固定在过去的字面量又会随机器时钟漂移。
3. **`LogonTrigger` 带 `<Delay>PT1M</Delay>`**：登录后等一分钟再跑，不给登录过程添堵（AC2"失败不阻塞登录"的机械形态）。
4. **`Settings` 里 `DisallowStartIfOnBatteries`/`StopIfGoingOnBatteries` 显式 `false`**：这两个的 schema 默认值是 `true`，不显式关掉，笔记本用电池时任务**根本不跑且不报错**。
5. **`StartWhenAvailable=false`** = AC2"错过的运行不必补跑"；**`MultipleInstancesPolicy=IgnoreNew`** = 任务层不叠跑（T6 的单飞闸门之外再加一层）。
6. **`Principal` 的 `LogonType=InteractiveToken` + `RunLevel=LeastPrivilege`，且 `LogonTrigger` 与 `Principal` 两处 `UserId` 都写当前用户**：DPAPI 令牌只在当前用户上下文里能解开；只写主体那处会让"任意用户登录触发"与"当前用户"语义对不上。
7. **XML 纯 ASCII**（非 ASCII 字符转 `&#xNN;` 数字字符引用）：票面口径，同时不牺牲路径里可能有中文的机型。
8. **任务名固定 + `/f` 覆盖** = 幂等；带文件夹 `ClubN1MM\` 不污染根任务列表。

### 命令行契约（供脚本 grep）

```
status: Registered | RegisterFailed | Removed | NotRegistered | UnregisterFailed | ConflictingCommand | NoCommand
task: ClubN1MM\UpdateCheck
message: <可读原因>
```

定长三行、整份 ASCII（非 ASCII 转 `\uXXXX`，无损可还原）。退出码：`Registered`/`Removed`/`NotRegistered` → **0**；其余 → **1**。
两个开关同时出现 → `ConflictingCommand` + 1，且一次 `schtasks` 都不调（不"挑一个默默执行"）。

### 卸载为什么是 `/query` 再 `/delete`

靠解析 `schtasks` 的本地化错误文本判"任务不存在"不可靠（本机中文输出 + 控制台 936）。查询退出码是硬判据：
非零 → `NotRegistered`（目标状态已达，退出码仍 0，且**不触达 `/delete`**）；零 → 删；删失败 → `UnregisterFailed` + 1。

### 测试纪律（AC6）

- `ScheduledTaskRegistrar` 的**每个构造函数**都强制要求注入执行器，并有反射用例逐个断言 —— 将来谁加个"默认走真 schtasks"的重载，那条会红。
- 全部用例只有一个出口：假件 `FakeSchTasks`（内部字典记事，**从不启动进程**）；断言对象是"生成的参数表 + XML 全文"。
- 收口时本机 `schtasks /query /tn ClubN1MM\UpdateCheck` 前后各查一次，都是"找不到" —— 跑了 155 条客户端用例 + 一次真 exe `--unregister-task` 之后任务库依然干净。
- `--register-task` **没有在本机跑**（会真注册）；`--unregister-task` 只在"任务不存在"时跑过（只读查询路径，详见证据 §4/§8）。

### 校验手段补充（本票新发现的本地能力）

计划 §"本机无 XSD 只能保证良构"可以升级：Task Scheduler COM 的 `ITaskService.NewTask(0)` 只分配**内存**任务定义，
其 `ITaskDefinition.XmlText` setter 会按**真 schema** 解析校验，**不写任务库**。本票用它把生成的 XML 全文
（从测试日志逐字提取、零改写）验成 `ACCEPTED`，并回读出 `LogonType=3`(InteractiveToken)、`RunLevel=0`(LeastPrivilege)、
`StartWhenAvailable=False`、两个触发器（`type=9` 登录 / `type=2` 日+小时重复）。脚本原文见证据 §3.1（跑完即删，未入库）。

### 验证（本票实跑）

```
dotnet build ClubN1MM.sln -t:Rebuild -m:1                                        # 0 个警告 / 0 个错误
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll                      # 通过 67，失败 0
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll              # 通过 155，失败 0
```

客户端 130 → **155**（新增 `tests/Client.Tests/ScheduledTaskTests.cs` 25 条），**没有改动任何既有测试文件或断言**。

### 明确没做

托盘 `NotifyIcon`、常驻定时器、开机自启（`BootTrigger` 也不许出现，有用例钉住）、把开关做进 UI、`/run` 注册后立刻跑一次、
`src/Shared/**` / `src/Client/Ui/**` / `src/Client/Installer/**` / `src/Client/Api/**` 的任何改动、加包/建工程、git 命令。

