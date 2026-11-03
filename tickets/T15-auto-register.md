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
