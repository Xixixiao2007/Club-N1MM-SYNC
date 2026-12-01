# C19 — 数据落地三条测试/边界债务（D2 / D4 / D5）

- **阻塞边**：C12（已收口）
- **规模**：S
- **来源**：`.scratch/issues/I2-c12-followups.md` 的 **D2 / D4 / D5**（Bucket B，纯债务，已拍口径见下）

## AC（可判定）

1. **D2 首次落地**：新增用例 `first_landing_has_no_backup`（夹具 `withExistingFiles: false`）→ 结局 Applied、
   两个文件内容正确、每条 `BackupPath` 为 **null**、目录里 `*.bak-*` 数量为 **0**。
2. **D4 垃圾文件断言**：测试助手由只匹配 `*.staged` 改为同时匹配 `*.staged` + `*.part`
   （建议改名 `JunkFiles(dir)`），并在"不留半个文件"相关的三条用例里全部替换。
3. **D5 清单重复成员**：同一目标（`landingPath` 大小写不敏感相等）出现两条时 ——
   **sha 相同 → 只落一次并 Applied**；**sha 不同 → 整包拒绝（`FailedDownload`）且不写盘**。
   两条各一个用例。
4. 既有行为断言**一条不改**（除第 2 条把断言的对象从 `*.staged` 扩到两种后缀）。
5. 三条命令全绿（强制 `-t:Rebuild`）；客户端用例数 **≥288 + 3**。

## 触摸集

- `src/Client/Data/DataPackageApplyService.cs`（仅去重逻辑）
- `tests/Client.Tests/DataPackageApplyTests.cs`

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

## 实施口径与理由

- **D2 是"新机器/用户删过数据文件"的必经路**：`backupPath` 为 null 的分支今天没有被任何用例走过，
  一旦有人把"旧文件存在才备份"改成"总是算备份路径"，`File.Copy` 会对不存在的目标抛异常，而现有用例**全绿**。
- **D5 去重放在服务层**（阶段 ③ 解析之后），不要改白名单：白名单按 `OrdinalIgnoreCase` 接受两条是同名策略的一部分。
- 去重后**保序**：保留清单里第一条出现的成员，保证结局与消息可复现。
