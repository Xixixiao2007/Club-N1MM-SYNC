# C13 — 共享层导出：剥离凭据与音频键（"传出去的那份"也要干净）

- **阻塞边**：无（`N1mmIniWhitelist` 已是单一事实来源，含 C9 的音频规则与凭据规则）
- **阻塞谁**：C11 的端到端演示（管理员得先能产出一份干净的共享层）
- **规模**：S
- **本票解决的缺陷**：T5 只保证"密码不传播、不记录"，**不保证共享层文件本身干净** ——
  管理员导出时，本机 ini 里的 `[Other] Score Reporting Password`、全部个人键（呼号/串口/音频/窗口几何）
  都可能被写进要上传的共享层，然后合法地分发给全体成员。

## AC（可判定）

1. 新增 `SharedLayerExporter`：输入 = 本机 ini 路径，输出 = 共享层 ini 路径；返回 `SharedLayerExportResult`
   含 `KeptKeys` / `StrippedKeys` 计数与结局枚举（`Exported` / `RefusedNotReadable` / `FailedWrite`）。
2. **剥离判据唯一**：`N1mmIniWhitelist.IsPersonal(section, key) || N1mmIniWhitelist.IsCredential(section, key)`
   → 一律不写入输出。**不得**另写第二份黑名单（单一事实来源；将来白名单改了导出自动跟随）。
3. **凭据值绝不出现在输出文件里**：用例注入 `Score Reporting Password=SEKRET-123`，断言输出文件的**字节**里
   既没有该键名、也没有该值。
4. **保留未被剥离的内容逐字节不变**：段顺序、键顺序、注释行、空行、`=` 两侧空格，全部原样
   （用既有 `IniDocument` 的行保序模型，不许 `Dictionary` 重排）。
5. **段内键全被剥离时，该段头一并删除**（不留空段）；用例钉住。
6. 输出文件**已存在则拒绝**（响亮失败，绝不覆盖既有文件、绝不删除）；本机 `File.Replace` 被拒，
   写入用"临时文件 + `File.Move(overwrite:true)`"或直接新建。
7. CLI 入口：`ClubN1MM.Client.exe --export-shared <out.ini>`，打印 `KEPT=n STRIPPED=m` 与结局，
   退出码：成功 0 / 拒绝 1 / 参数错误 2。

## 触摸集

- `src/Client/Config/SharedLayerExporter.cs`（新建）
- `src/Client/Config/SharedLayerExportResult.cs`（新建）
- `src/Client/Program.cs`（加 `--export-shared` 分支；已有 `--check` / `--register-task` 不动）
- `tests/Client.Tests/SharedLayerExportTests.cs`（新建）
- **不动** `N1mmIniWhitelist.cs`、**不动** 合成器

## 验证命令

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

测试层级：**② 单模块**。另可在本机真实骨架 ini 上跑一次 CLI 作冒烟（只读输入，写新文件到 `.scratch/`）。

## 实施口径与理由

- **为什么用白名单反向剥离而不是"挑几个敏感键删掉"**：敏感键清单会随 N1MM 版本漂移；
  白名单已经是"哪些属于个人"的唯一事实来源，反向用它 = 共享层里天然不含任何个人项。
- **凭据的处置方向不变**（D7 推论）：凭据"本机有就保留"，**永不外发、永不落日志、永不进仓库**。
- **拒绝覆盖已存在输出**：与备份纪律同一条（重名要响亮，不要静默覆盖）。
