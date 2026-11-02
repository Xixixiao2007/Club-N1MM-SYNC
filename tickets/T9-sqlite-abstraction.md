# T9 — SQLite 访问抽象（跨平台）

- **阻塞边**：无（T2 已落地）
- **阻塞谁**：无强制；影响将来换库成本
- **规模**：S
- **由来**：Q24 选 C —— 服务器最终系统未定，代码要能同时跑 Windows 与 Linux

## 背景（T2 的现状）

当前实现：`src/Server/Data/Sqlite3.cs` 直接 P/Invoke Windows 自带 `winsqlite3.dll`（本机离线拿不到 `Microsoft.Data.Sqlite`）。数据文件本身是标准 SQLite，但**代码是 Windows-only**。

## AC（可判定）

1. 存在一个**与具体实现无关**的 SQLite 访问接口（建议放 `src/Server/Data/ISqliteEngine.cs` 或等价位置），提供：打开连接、参数化执行非查询、参数化查询、事务/最后插入 id（按现有调用面定，不要发明多余方法）
2. 现有 8 个仓储（Device/Invite/Package/Settings/Audit/Blob/Schema/SqliteDatabase）**全部改为只依赖该接口**，不再直接引用 P/Invoke 声明
3. Windows 实现（`winsqlite3.dll` P/Invoke）作为默认实现保留，行为不变
4. 提供**运行时选择**：Linux 上若存在可用的托管实现（`Microsoft.Data.Sqlite`）则用它，否则给出明确错误；Windows 上优先托管实现、缺失则回退 P/Invoke
5. 现有 22 个测试**全部继续通过**，不修改任何测试断言
6. 不新增项目到 `.sln`（避免与其他票产生冲突）

## 触摸集

- `src/Server/Data/**`（新增接口 + 实现拆分）
- `tests/Server.Tests/**`（仅在必要时新增一个"接口契约"测试；不得改动现有断言）

## 验证命令

```powershell
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
```

**测试分层**：② 单模块（Server.Tests 全量 22+）。

## 禁止

- 不要改 `CONTEXT.md` / `SPEC.md` / `tickets/**`
- 不要 `git push`；本地 commit 允许
- 不要引入需要联网还原的包（本机 NuGet 不可达）；托管实现通过**反射探测**，不得硬引用包
- 不要用 `dotnet test`（本机不可用，见 `.scratch/issues/I1-test-host-recursion.md`）
