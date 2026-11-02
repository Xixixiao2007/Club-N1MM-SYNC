# T10 — 主窗体挂载管理入口

- **阻塞边**：`blocked_by = T7`
- **阻塞谁**：无（属于 T7 的可用性收尾）
- **规模**：S
- **由来**：Q26 选 A —— 管理面板挂主窗体，不做托盘、不做 Web 控制台（D10）

## 背景

T7 已交付 `src/Client/Admin/`：`AdminForm`、`AdminPanelLauncher.TryCreate(settings, deviceToken)`（非管理员返回 `null`）、`AdminPanelPolicy`。
但**没有挂进主界面** —— `Program.cs` / `Ui/**` 不在 T7 写作用域，故留空。

## AC（可判定）

1. 主窗体上有且仅有一个「管理」入口（按钮或菜单项），文案含「管理」二字
2. **非管理员设备看不到这个入口**（控件不创建或 `Visible=false`，二选一，须在测试中断言）
3. 点击入口 → 打开 `AdminForm`（`AdminPanelLauncher.TryCreate` 返回非 null 时才可打开）
4. 入口的可用性判据**只来自** `AdminPanelPolicy` 一处，不得在 UI 层复制权限判断
5. 既有 129 条测试一条断言都不许改；新增测试叠加

## 触摸集

- `src/Client/Ui/**`（主窗体加入口）
- `src/Client/Program.cs`（装配，若需要）
- `tests/Client.Tests/**`（新增 UI 判据测试）

## 验证命令

```powershell
dotnet build src/Client/ClubN1MM.Client.csproj -m:1
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线下限：客户端 **99** 条必须仍全绿。

**测试分层**：② 单模块（Client.Tests 全量）。

## 禁止

- 不做托盘菜单（本票只做 A）
- 不改 `src/Server/**`、`src/Shared/**`、`CONTEXT.md`、`SPEC.md`、`tickets/**`
- 不用 `dotnet test`（本机不可用，见 `.scratch/issues/I1-test-host-recursion.md`）
- 不执行任何 git 命令
