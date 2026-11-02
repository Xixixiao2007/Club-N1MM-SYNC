# T3 — 客户端 enroll + 版本检测

- **阻塞边**：`blocked_by = T2`
- **阻塞谁**：T4、T5、T6、T7
- **规模**：M

## AC（可判定）

1. 首次运行可填「服务器地址 + 邀请码」完成 enroll；令牌用 **DPAPI(CurrentUser)** 加密落盘（磁盘上不可直接读出明文）
2. 能读出本机已装版本：注册表 `WOW6432Node\...\Uninstall\N1MM Logger+` 的 `DisplayVersion`；缺失时回退读 `N1MMLogger.net.exe` 的 `FileVersion`
3. 两处都取不到 → 明确返回"未安装"，**不得**猜测或静默安装
4. 版本比较按**四段数字**：`1.0.10715 > 1.0.9999` 判对；`1.0.10715 == 1.0.10715` 判等
5. 能拉 `GET /api/state` 并正确反序列化为 `CompositionState`

## 触摸集

- `src/Client/**`（新建）
- `tests/Client.Tests/**`（新建）

## 验证命令

> ⚠ 本机 `dotnet test` **不可用**（vstest testhost 启动即崩：`Win32Exception 5`），
> 且默认多进程 `dotnet build` 会**死锁**（只输出"生成失败 0 警告 0 错误"、退出码 1）。
> 这两条已由 T2 实测确认，见 `.scratch/issues/I1-test-host-recursion.md`。

```powershell
dotnet build ClubN1MM.sln -m:1
dotnet tests/Client.Tests/bin/Debug/net8.0/Client.Tests.dll
```

- 测试宿主必须与 `tests/Server.Tests/TestRunner.cs` **同构**：纯 in-process 反射 runner，
  自己计数、自己返回非零退出码，**禁止**调用 dotnet/msbuild/vstest。
- 离线环境依赖：可用 `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages`（含 MSTest.TestFramework 3.1.1，**无 xUnit**）；
  `RestorePackagesPath` 需指向工作区内可写目录。

**测试分层**：L2（单模块）。

## 禁止

不要读本机 N1MM 的 ini（本票不涉及配置）；不要调用安装器。
