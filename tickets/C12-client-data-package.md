# C12 — 客户端消费数据包（cty / MASTER.SCP 真正落地）

- **阻塞边**：无（C1 已把 `/files` 与 `/files/{sha256}` 端点做好）
- **阻塞谁**：无
- **规模**：M
- **本票解决的缺陷**：服务端能抓取并按版本下发数据，但**客户端对数据包零引用** →
  D17 承诺的"两份会丢分的数据自动保持最新"在成员机上**等于不存在**。

## 第零步（必须先做，否则白写）

**落点取证**：`wl_cty.dat` 与 `MASTER.SCP` 在 N1MM 用户目录里**到底该放哪**，必须用证据回答，不许猜。
已知（`.scratch/evidence/T5-ini-inventory.md` §0）：本机 UserDir = `%USERPROFILE%\Documents\N1MM Logger+`，
其下有 `SupportFiles/`、`SystemFiles/`、`CallHistoryFiles/`、`UserDefinedContests/`。

取证手段（只读，按成本排序）：
1. 列 `SupportFiles/` 与 `SystemFiles/` 现有文件，看是否已有 `wl_cty.dat` / `MASTER.SCP` 的同类文件；
2. 在 `N1MMLogger.net.exe` 里搜这两个文件名的**路径拼接串**（`n1mm-catalog-dump.py` 的同类扫法）；
3. 官方文档/`RevisionHistory.txt` 中关于这两个文件路径的记载。
把结论写进 `.scratch/evidence/C12-data-landing.md`（含命令与观测），**AC 以它为准**。

## AC（可判定）

1. `ApiClient` 新增：`GetDataPackageFilesAsync(packageId)`（→ `[{filename, sha256}]`）与
   `DownloadPackageFileAsync(packageId, sha256, destinationPath, ct)`（`GET /api/packages/{id}/files/{sha256}`）。
2. 新增 `DataPackageApplyService`：结局枚举 `Applied` / `RefusedNotInstalled`（无 UserDir）/ `FailedDownload` /
   `FailedChecksum` / `FailedWrite`；**未知文件名不得猜测落点**，必须拒绝并报"未知数据文件"。
3. 落点由第零步的证据决定，且**只允许白名单里的文件名**（`wl_cty.dat`、`MASTER.SCP`）；其它文件名 → 拒绝。
4. **先校验后写盘**：sha256 不匹配 → `FailedChecksum`，目标文件**不变**。
5. **备份 + 同卷原子替换**：替换前把旧文件备份为 `<name>.bak-<yyyyMMddHHmmss>`（重名响亮失败，绝不覆盖既有备份）；
   替换用 `File.Move(overwrite:true)`（本机 `File.Replace` 被拒，见 AGENTS.md）。
6. 失败路径不留半个文件（临时文件 + 原子改名，同 C11）。
7. 单元测试覆盖 1–6；真机落盘验收**不在本票**（需要 human 跑一次 N1MM 才有的目录语义，见 C11 同类说明）。

## 触摸集

- `src/Client/Api/ApiClient.cs`（加两个方法）
- `src/Client/Data/DataPackageApplyService.cs`（新建；`Data/` 新目录）
- `src/Client/Data/DataPackageApplyOutcome.cs`（新建）
- `src/Client/Data/N1mmDataFileLanding.cs`（新建：文件名 → 落点的**唯一**映射，数据即事实）
- `tests/Client.Tests/DataPackageApplyTests.cs`（新建）
- `.scratch/evidence/C12-data-landing.md`（新建，第零步证据）
- **不动** `src/Server/**`

## 验证命令

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

测试层级：**② 单模块**。

## 实施口径与理由

- **文件名白名单而不是"服务器给什么就写什么"**：服务端数据包来自上传通道（D2/D3），
  客户端把任意文件名写进用户目录等于把上传者提权成本机文件写入 —— 这是安全边界。
- **落点是数据而不是代码分支**：与 `N1mmIniWhitelist` 同一风格，便于人工复核。
- **不删旧文件**：只备份 + 替换；清理不属本票。
