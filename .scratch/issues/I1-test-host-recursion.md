# I1 — T2 自定义测试宿主递归 spawn（已处理中）

**发现时间**：2026-11-02 20:07
**级别**：Bucket A（阻塞当前票 T2）

## 现象（实测证据）

| 检查 | 结果 |
|---|---|
| `dotnet` 进程数 | 30，全部在 `20:00:15–17` 同一秒启动 |
| 5 秒内 CPU 增长 | **0 / 30**（全部死等，无进展） |
| 最后一次构建产物 | `19:34:38`，此后 33 分钟零输出 |
| `T2.md` 证据 | 未生成 |
| 自救痕迹 | `20:00:14` 写入 `Directory.Build.rsp` 内容 `-m:1`，1 秒后仍爆炸 |

## 推断根因

`tests/Server.Tests/{TestRunner.cs, CustomVSTest.targets}`：为绕开"NuGet 拉不到 xunit"，自建测试宿主；但该宿主又通过 `dotnet`/MSBuild 调用构建或测试 → 递归 spawn → MSBuild 节点池爆炸 → 互相持有句柄死等。

未确证部分：因沙箱限制无法读取进程命令行（WMI `CommandLine` 返回空），根因是基于 CPU/时间线/自救痕迹的推断，非直接观测。

## 处置（按 human 决定 A）

1. 终止 30 个僵死进程（已完成：30 → 0）
2. 打断执行者，重新下发**硬约束**：
   - 测试宿主禁止调用 dotnet/msbuild/vstest 或任何外部构建工具
   - 禁止 `dotnet test`；改用 `dotnet build -m:1` + 直接运行 runner
   - 单条命令 180 秒无输出即判失败，禁止原样重试
   - 禁止保留全局 `Directory.Build.rsp`
3. 允许其重写或删除自建测试宿主

## 根因更正（2026-11-02 20:15，T2 交付后）

**我先前的推断是错的，必须更正。** 真正原因不是"测试宿主递归 spawn"，而是：

> 本机**默认多进程** `dotnet build <sln>` 对**任意解决方案**都死锁：只输出
> 「生成失败。0 个警告 0 个错误」、退出码 1，没有任何错误行。执行者用正确 GUID 的
> **三个平凡工程**做了 reduced repro 复现，加 `-m:1` 即退出码 0。

那 30 个僵死进程是 **MSBuild 并行工作节点**互相持句柄死等，不是嵌套调用测试宿主。
`dotnet test` 另有一个独立缺陷：vstest testhost 启动即崩（`Win32Exception 5`，打不开父进程句柄）。

**教训（写给下一个会话）**：看到"大量同秒启动、CPU 不增长"的 dotnet 进程，先怀疑
MSBuild 并行节点，而不要先怀疑调用链递归；并且在动手改代码前先做 reduced repro。

## 处置结果（已完成）

- 30 个僵死进程已清理（30 → 0）
- 执行者在新约束下重新交付：`CustomVSTest.targets` 与 `Directory.Build.rsp` 已删除，
  测试宿主改为纯 in-process 反射 runner（22 测试全绿）
- Lead 独立复算通过：`dotnet build ClubN1MM.sln -m:1` 退出码 0；`dotnet …Server.Tests.dll` 退出码 0
- 验收命令固定带 `-m:1`（已写入 T2 证据与提交信息）

## 待补

- 是否把"`-m:1` 是本机必需"沉淀为项目规范/CI 配置（避免每个执行者各自踩一遍）
