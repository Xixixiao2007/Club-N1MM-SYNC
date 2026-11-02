# T4 — 安装链（下载 → 校验 → /S 安装 → 复查）

- **阻塞边**：`blocked_by = T1, T3`
- **阻塞谁**：无（但它是"自动同步"的验收点）
- **规模**：M

## AC（可判定）

1. 客户端从 `/api/state` 取推荐程序包 → 下载到 `%LOCALAPPDATA%\ClubN1MM\cache\<sha256>.exe`
2. 下载后校验 sha256；**不符即丢弃并报错，不进入安装**
3. 校验通过后调用安装器 `/S`，等待退出，再**重新读版本**确认等于推荐版
4. 安装失败时保留旧版可用，并向 UI 报出退出码与原因
5. 同版本重复触发不重复安装（幂等）

## 触摸集

- `src/Client/Installer/**`（新建）
- `tests/Client.Tests/Installer*`（新建）

## 验证命令

```powershell
dotnet test tests/Client.Tests/Client.Tests.csproj --filter "FullyQualifiedName~Installer"
```
真机路径（**人工**，留命令与退出码到 `.scratch/evidence/T4.md`）：
```powershell
Start-Process -FilePath '<缓存中的安装包>' -ArgumentList '/S' -PassThru -Wait
```

**测试分层**：L1（单测覆盖校验/幂等）+ 人工真机安装一次。

## 依赖事实

`/S` 是否有效由 T1 结论决定；若 T1 判定"必须走 UAC"，本票的安装分支改为 `ShellExecute runas`。
