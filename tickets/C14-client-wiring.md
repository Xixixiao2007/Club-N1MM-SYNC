# C14 — 更新周期接线：配置落地与数据落地真正被调用

- **阻塞边**：C11（`ConfigApplyService`）、C12（`DataPackageApplyService`）已收口
- **决策依据**：**D21**（冻结期只停装版本，配置/数据照常）+ **D22**（本票只做更新周期/`--check`，UI 留给后续票）
- **规模**：M
- **本票解决的缺陷**：C11 与 C12 交付的是"可被调用的完整能力"，但**生产端零调用方** ——
  与 C11 之前配置合成器同一个病。不接这条，v0.2 的两个承诺在成员机上仍然不生效。

## AC（可判定）

1. **更新周期内按固定顺序执行两步**：程序版本检查（既有逻辑不动）→ 配置落地 → 数据落地。
   任一步失败**不阻断**后续步骤（每步结局独立记录）。
2. **冻结期只影响装版本**（D21）：冻结窗口内 `Installing` 相关路径一律不执行（既有行为保持），
   但配置落地与数据落地**照常执行**，且用例钉住这一点（冻结 + 有配置/数据 → 两者仍执行）。
3. **配置选择来自设置**：`ClientSettings` 新增可空 `selectedConfigPackageId`；
   为空 → 不调用配置服务，结局记为"未选择"（`Skipped`，消息 `config: skipped(no-selection)`）。
   选中的 id 不在本次 `/state.configs[]` 里 → 结局记为"该配置已下架"，**不**改成任意其它配置。
4. **`--check` 输出可机读**：在两行既有 `status:` / `reason:` 之外，追加两行 ASCII 前缀
   `config: <outcome>` 与 `data: <outcome>`（用各自结局枚举的稳定名，不加中文）；
   原有行与**退出码语义不变**（程序版本的三种结局仍决定退出码，配置/数据失败不改退出码）。
5. **`UpdateCycleOutcome` 携带两步的结局**（非 null，且不在失败时被吞成 null）；对既有 `UpdateCycleTests` 的
   断言**只允许做"新字段非 null"这一种补充**，不改既有语义断言。
6. 单元测试覆盖 1–5（`LoopbackHttpServer` + 既有 fake 进程检查器 / 假文件系统风格）：
   - 正常路径：配置 + 数据都 Applied
   - 冻结路径：不装版本，但配置/数据仍 Applied
   - 未选择配置：`config: skipped(no-selection)` 且**零次**下载
   - 配置已下架：结局稳定、不误装别的配置
   - 数据失败不阻断配置（或反之，按 AC1 的顺序）
7. **不改** C11/C12 内部语义（白名单、fail-closed、备份、原子替换、文件名白名单）；本票只在调用方接线。

## 触摸集

- `src/Client/Update/UpdateCycle.cs`（接线两步 + 冻结边界）
- `src/Client/Update/UpdateCycleOutcome.cs`（两个新字段）
- `src/Client/Storage/ClientSettings.cs`（`SelectedConfigPackageId`）
- `src/Client/Program.cs`（`--check` 两行输出；仅在需要时）
- `tests/Client.Tests/UpdateCycleWiringTests.cs`（新建；**不要**往 27KB 的 `UpdateCycleTests.cs` 里堆）
- **不动** `src/Server/**`、**不动** `src/Shared/**`、**不动** `src/Client/Config/**|Data/**` 的既有语义

## 验证命令

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线：服务端 **85/0**、客户端 **271/0**。测试层级：**② 单模块**。

## 实施口径与理由

- **顺序固定为 配置 → 数据**：配置失败（例如 N1MM 正在运行会拒绝）不应阻止数据更新；反过来数据失败也不该
  阻止已经选定的配置生效。两者互不依赖。
- **不把配置/数据纳入冻结判定**：这是 D21 的明文，不是实现细节。若实现者认为需要冻结，**停工上报**。
- **结局枚举用各自服务的稳定名**（`Applied` / `RefusedNotInstalled` / …），不要在本票新造一套词汇。
- **D1 债务不并入本票**：`kind=data` 空清单返回 `Applied` 的语义仍待 human 拍板（`.scratch/issues/I2-c12-followups.md`）。
