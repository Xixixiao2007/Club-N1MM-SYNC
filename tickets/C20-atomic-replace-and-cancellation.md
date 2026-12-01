# C20 — 抽公共原子替换（D3）+ 取消异常不再穿出（D6）

- **阻塞边**：C19（同一批文件先稳定）、C11、C12、T5（均收口）
- **规模**：M（跨 T5 文件，属高风险面 → 收口跑全量）
- **来源**：`.scratch/issues/I2-c12-followups.md` 的 **D3 / D6**

## AC（可判定）

1. **D3 抽取**：新增 `AtomicReplace`（`internal static`），提供
   - `ReplaceWithBackup(src, dst, backupPath)`（备份 + 原子替换，替换用 `File.Move(overwrite:true)`）
   - `BackupName(targetPath, utcNow)`（唯一一处 `.bak-<yyyyMMddHHmmss>` 命名）
   - `TryDeleteFile(path)`
   `PhysicalDataFileSystem` 与 `PhysicalConfigFileSystem` 改为调用它，**两处重复实现删净**。
2. **D3 策略参数化**：重名碰撞策略显式传入 —— `onCollision: Fail`（数据落地）与 `onCollision: Suffix`（T5 配置顺延 `-2/-3`）
   **保持各自现有语义**，各自原有用例全绿（这是本票最容易改坏的地方）。
3. **D6 取消包装**：`ApiClient` 在**响应头之后的正文复制 / 字符串读取**阶段抛出的 `TaskCanceledException`
   一律包成 `ApiException`（与"收响应头"阶段一致）；服务层**非调用方原因**的取消也要走 `CleanupStaged`，
   目录里不留 `*.staged` / `*.part`。
4. **D6 用例**：至少 1 条模拟"非我们的令牌取消、但读正文阶段抛 `TaskCanceledException`"→ 服务返回失败结局、无垃圾文件。
5. 三条命令全绿（强制 `-t:Rebuild`）：服务端 **85/0** 不变；客户端用例数只增不减。

## 触摸集

- 新增：`src/Client/Storage/AtomicReplace.cs`（新目录；若放别处，在证据里说明理由）
- `src/Client/Config/PhysicalConfigFileSystem.cs`、`src/Client/Data/PhysicalDataFileSystem.cs`
- `src/Client/Api/ApiClient.cs`（取消包装）
- `src/Client/Data/**`、`src/Client/Config/**`（仅移除重复的备份命名/替换调用）
- `tests/Client.Tests/**`（对应三个模块）

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

## 实施口径与理由

- **重名策略的差异是故意的**：数据落地重名要**响亮失败**（绝不覆盖或删别人的备份），配置合成按 T5 顺延 `-2/-3`。
  本票抽的是**助手与命名格式**，不是策略。改坏这里 = 悄悄改变两个模块的失败语义。
- **`File.Replace` 在本机被拒**（AGENTS.md 已记），原子替换只能用 `File.Move(overwrite:true)`；
  抽取时**不得**为"更原子"引入 `File.Replace`。
- D6 治的是"永不抛应用失败式异常"这条契约：取消是**正常失败**，不是崩溃，所以必须被服务层看见并清理。
  若某处取消其实是调用方令牌导致，行不通就保持现状并在证据里写明"该分支未改，理由是……"。
