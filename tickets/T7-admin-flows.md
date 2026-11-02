# T7 — 管理员流程（客户端内的管理面板）

- **阻塞边**：`blocked_by = T2, T3`
- **阻塞谁**：无
- **规模**：M

## AC（可判定）

管理员设备在客户端内可完成，且每步服务端落审计：

1. 上传程序包 / 数据包 / 配置包（三种 kind 都要能传）
2. 发布（`draft → published`）、撤回（`→ archived`）
3. 切换推荐版（program 与 data 各一个指针）
4. 设备列表 + **撤销单台设备**（撤销后该机请求返回 401/403）
5. 生成邀请码（可指定 role 与 can_upload）
6. 设置冻结窗口与周末开关
7. **非管理员**：面板不可见，且直接调 API 返回 **403**

## 触摸集

- `src/Client/Admin/**`（新建）
- `src/Server/Endpoints/Admin*.cs`（扩展，属 T2 已建目录）
- `tests/Server.Tests/Admin*`（新建）

## 验证命令

> ⚠ 本机 `dotnet test` 不可用；`dotnet build` 必须带 `-m:1`（见 `.scratch/issues/I1-test-host-recursion.md`）。

```powershell
dotnet build src/Server/ClubN1MM.Server.csproj -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
```

基线：现有 **22 条必须继续全绿且断言不改**，新增 Admin 用例叠加在之上。

**测试分层**：L2（Server.Tests 全量）+ 真机点一遍面板。

## 约束

不做 Web 控制台（D10）；不做服务器 CLI 管理入口。
