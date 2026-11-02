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

> ⚠ 本机 `dotnet test` 不可用；`dotnet build` 必须带 `-m:1`（见 `.scratch/issues/I1-test-host-recursion.md`）。

```powershell
dotnet build src/Client/ClubN1MM.Client.csproj -m:1
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

**自动化测试必须用「假安装器」**（一个只写标记文件的小 exe），禁止在单测里调真 N1MM 安装包。

**真机路径（人工一次，留命令与退出码到 `.scratch/evidence/T4.md`）**：

```powershell
Start-Process -FilePath '<缓存中的安装包>' -ArgumentList '/S' -PassThru -Wait
```

⚠ **真机只许用 `.scratch/vendor/N1MM-Logger-Update-1.0.11469.exe`**（与本机已装版本相同，装完版本不变）。
**禁止用 `1.0.11364`** —— 那是降级，D12 要求降级必须人工确认。

**测试分层**：L1（单测覆盖校验/幂等/退出码谎报）+ 人工真机安装一次。

## 依赖事实（T1 已实测，直接采用）

- `/S` **有效**：完整包退出码 0、约 14 秒
- ⚠ **退出码会骗人**：更新包返回 `1223(ERROR_CANCELLED)` 却**安装成功**
  → **唯一成功判据 = 安装后重读版本 == 包内版本**；退出码只记录，不得据此回滚
- 本机 UAC 已禁用，提权无弹窗
