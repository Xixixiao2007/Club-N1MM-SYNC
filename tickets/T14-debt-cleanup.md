# T14 — 小债务清理（C2 / C5 / C7 / C8）

- **阻塞边**：无（T6 / T11 / T12 / T13 收口后盘点出来的四项内部债务）
- **阻塞谁**：无
- **规模**：S
- **性质**：**不改任何产品行为**，只修内部正确性/健壮性。四条彼此独立，各自有自己的 AC。

## 背景（四项都是前几张票自己记录下来的残留风险）

| # | 来源 | 缺口 |
|---|---|---|
| C2 | T6 / T12 证据 | `ProgramInstallService.EnsureInstalledAsync` 是 **public** 且**不带冻结闸门**——冻结核在 `EnsureRecommendedInstalledAsync` 里。当前全仓无别的生产调用方（不构成漏洞），但任何人直调就等于跳过 D13 |
| C5 | T11 证据 R4 | 两个管理员并发触发 `POST /api/admin/data/refresh` 时 `FindBySha256` 后 `Insert` 非原子，后者撞 `UNIQUE(sha256)` → 500 |
| C7 | T12 证据 | `ClientSettingsStore.Load()` 对「文件损坏」与「文件不存在」都返回 `null`，于是 `--check` 对损坏文件报"未注册：没有 settings.json"，措辞不准 |
| C8 | T12 证据 | `UpdateCycle.CreateProductionSession` 每个周期新建 `HttpClient`（一次性 `--check` 无所谓，接常驻驱动前应复用） |

## AC（可判定）

### C2 — 封住绕过冻结闸门的公开入口
1. `EnsureInstalledAsync` 不再对 `src/Client` 之外公开（改成 `internal` 或等价），使**唯一**公开入口是带冻结闸门的 `EnsureRecommendedInstalledAsync`；
   若因签名原因不能直接降级（例如测试需要），则**必须在它自身入口也做一次冻结检查**，并在证据里写明选了哪条路及理由。
2. 有测试证明：**不存在**任何能绕过冻结闸门的公开路径（用反射断言可访问性，或断言冻结态下直调该入口也被拒）。

### C5 — 数据刷新并发不再 500
3. 落 `packages` 行改为「冲突即复用」：`INSERT ... ON CONFLICT(sha256) DO NOTHING` 之后回读，或等价做法；两个并发/顺序重复的组装**不得**抛 `UNIQUE` 违例。
4. 有测试证明：连续两次组装同一代数据包 → 两次都成功、`kind=data` 仍**只有一条**、返回同一个 package id（不能只是"第二次被吞掉"）。

### C7 — 区分「配置损坏」与「未注册」
5. `--check`（及 `UpdateCycle`）能区分两种情况并给出**不同**的可读原因：文件不存在 = 未注册；文件存在但解析/解密失败 = 配置损坏。两者退出码仍按票面 T12 的语义（`NotEnrolled` → `2`），**不新增退出码**。
6. 有测试覆盖两种分支（损坏用一份非法 JSON / 非法密文构造）。

### C8 — 复用 HttpClient
7. `UpdateCycle` 的生产装配不再每个周期新建 `HttpClient`；由一个可注入的工厂/持有者提供，且**可被释放**（不泄漏）。
8. 有测试证明同一 `UpdateCycle` 实例连续跑两次周期时，构造 `HttpClient` 的次数不是 2（即真的复用），或明确说明为何仍每周期建（例如"ApiClient 自己管理生命周期"）——**选哪条都要在证据里写明理由**。

### 通用
9. 既有 **67 服务端 / 155 客户端** 全绿、**断言不改**；全解决方案构建 0 错。

## 触摸集

- `src/Client/Installer/ProgramInstallService.cs`（**只动 C2 需要的那一处可见性/闸门**，不动任何判定逻辑与顺序）
- `src/Client/Storage/ClientSettingsStore.cs`（C7）、`src/Client/Update/**`（C7/C8）
- `src/Server/Data/PackageRepository.cs`（C5，`InsertWithFiles` 的冲突处理）
- `tests/Client.Tests/**`、`tests/Server.Tests/**`
- `.scratch/plans/T14.md`、`.scratch/evidence/T14.md`

**禁区**：`src/Shared/**`、`src/Client/Ui/**`、`src/Server/Endpoints/**`、`CONTEXT.md`、`SPEC.md`、`ClubN1MM.sln`、任何既有断言、`ProgramInstallService` 的判定顺序与分支。

## 禁止

任何 git 命令、`dotnet test`、真实外网、加包/建工程、改产品行为（这四项**都不许**改变面向用户的语义）、改票面 AC 之外的既有行为。

## 验证命令

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线下限：服务端 **67**、客户端 **155**。

**测试分层**：③ 全高风险套件（同时动了 installer 与 server 数据层）。
