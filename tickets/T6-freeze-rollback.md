# T6 — 冻结窗口与回退

- **阻塞边**：`blocked_by = T2, T3`
- **阻塞谁**：无
- **规模**：S

## AC（可判定）

1. **周末窗口**判定：从 UTC **周五 10:00** 到 **周一 12:00** 之间返回冻结。边界明确：
   - `周五 09:59:59Z` → 不冻结
   - `周五 10:00:00Z` → 冻结
   - `周一 11:59:59Z` → 冻结
   - `周一 12:00:00Z` → 不冻结
2. 自定义窗口（任意 `start/end`）与之叠加，任一命中即冻结
3. 冻结判定**只在服务器侧**发生，客户端只消费 `/state` 的 `freeze` 字段；客户端时钟若与服务器差 10 分钟，结果不变
4. 冻结期内：客户端**只提示不安装**，且不进入下载后的安装步骤
5. 本机版本 **高于**推荐版 → 弹确认"是否降级"，**永不自动降级**
6. 开关 `weekend_freeze_enabled=false` 时，周末不冻结

## 触摸集

- `src/Shared/Freeze/**`（新建）
- `tests/Shared.Tests/Freeze*`（新建）
- `src/Client/Update/**`（新建：更新判定状态机）

## 验证命令

```powershell
dotnet test tests/Shared.Tests/Shared.Tests.csproj --filter "FullyQualifiedName~Freeze"
```

**测试分层**：L1（纯逻辑，四段边界各一条断言）。
