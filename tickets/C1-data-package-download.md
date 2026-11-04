# C1 — 数据包下载契约（逐文件端点）

- **阻塞边**：无（T11 已落 `package_files` 表；本票不依赖未完成票）
- **阻塞谁**：客户端消费数据包（下载 `wl_cty.dat` / `MASTER.SCP` 并落地）——那张票要等本票的端点
- **规模**：S/M
- **来源**：`.scratch/progress.md` 的候选 C1；human 2026-11-03 拍板「**逐文件端点**」（不用归档）

## 问题（已按仓库现状核实，不是记忆）

`GET /api/packages/{id}/download` 对 `kind=data` 返回 **500**。原因在 `PackageEndpoints.Download`：
它拿 `package.Sha256` 去 `BlobStore.PathFor(...)` 找字节，而数据包的 `sha256` 是**单元摘要**
（`DataPackageUnits.Digest`：对两份文件的 `filename:sha256` 做域分隔哈希），blobs 里**没有**这个名字的文件
→ `File.Exists` false → 500「包体文件缺失」。这个 500 还是**误导性**的：包体没缺失，是"这个包里没有单一 blob"。

数据包在库里是**多文件分发单元**：

- `package_files(package_id, filename, sha256)`——**按包持久化**（T11 AC3/AC4 就为此建表），
  所以 pin 到旧一代数据包后清单仍跟着包走，不会因 `data_sources` 刷新而错位。
- `GET /api/state` 目前把清单塞成 `IReadOnlyList<string>`，每个元素是 `"<filename> <sha256>"`。
  `StateEndpoints` 里的注释自称**「暂定契约：多文件如何打成下载单元另开票」**——**C1 就是那张票**，
  所以本票把这条临时格式收敛成结构化契约，而不是让客户端去切字符串。

## AC（可判定）

1. **清单端点** `GET /api/packages/{id}/files`：返回该包的 `[{filename, sha256}]`，顺序稳定（按 filename 序，
   与 `PackageRepository.ListFiles` 一致）；包不存在 → **404**；非数据包 → 返回其清单（通常空数组，不 500）。
2. **成员字节端点** `GET /api/packages/{id}/files/{sha256}`：
   - `(id, sha256)` 是 `package_files` 成员 → **200**，字节与 `blobs/<sha256>` 完全一致，
     `Content-Disposition` 里出现该成员的文件名；
   - **非成员** → **404**（不能拿这个端点读任意 blob：`/files/{随便一个sha}` 必须被成员校验挡住）；
   - 成员但 blob 文件缺失 → **500**（真不一致，要响亮）；
   - 支持 Range（206 + `Content-Range`），与 `/download` 语义一致。
3. **`/download` 对数据包不再 500**：`kind=data` → **409 Conflict**，消息指向 `/files` 端点；
   `kind=program` / `kind=config` 的行为**一字不变**（回归用例钉住 200 + 字节一致）。
4. **契约结构化**：`DataPackageRef.Files` 由 `IReadOnlyList<string>`（`"<filename> <sha256>"`）改为
   `IReadOnlyList<PackageFileInfo>`，`PackageFileInfo(string Filename, string Sha256)` 落在 `src/Shared`；
   `GET /api/state` 的 JSON 里 `files` 是对象数组，**不再有空格拼接的字符串**。
5. **授权一致**：三个端点都挂 `RequireDeviceFilter`；无令牌 / 被撤销设备 → 与既有包端点同样的拒绝
   （不是 200、不是 500）。
6. **端到端一致性**：构造一个两成员数据包 → 从清单端点拿到每个 `sha256` → 逐个从成员端点下载 →
   每个内容的 sha256 与其清单值一致（把"清单说的"和"能下载到的"钉在一起）。

## 触摸集

- `src/Shared/Contracts.cs`（加 `PackageFileInfo`；`DataPackageRef.Files` 改类型）
- `src/Server/Endpoints/PackageEndpoints.cs`（清单端点 + 成员字节端点 + `/download` 对 data 改 409）
- `src/Server/Endpoints/StateEndpoints.cs`（按新类型组装 `files[]`）
- `tests/Server.Tests/**`（新增用例文件；既有 T11 的**四处**断言编的正是本票要收敛的那条临时格式，
  **只改这四处、且只改期望值、断言强度不变**——见下）
- `tests/Client.Tests/StateApiTests.cs`（**最小适配**：它构造 `DataPackageRef` 的 DTO 与 JSON fixture，
  契约改类型后会**编译失败**；不改 `src/Client/**`，不新增客户端用例）

**既有断言的确切改动面（已核到行，不是"原则上"）**：

(A) `tests/Server.Tests/DataWiringTests.cs` 有**四处** `CollectionAssert.AreEquivalent(... state.Data.Files.ToArray() ...)`，
期望值是 `"<filename> <sha256>"` 字符串（票面初稿只列了前三处，第四处是复核时补上的）：

- `:294`–`:301`（`state.files[]` 的格式用例）
- `:345`–`:352`（"files[] 必须来自被 pin 的那一代"看门用例）
- `:390`–`:397`（`Rejected_refresh_…`：拒绝刷新后清单不得漂移）
- `:447`–`:453`（升库路径的补包用例）

四处编的是**同一条**临时契约（`StateEndpoints` 里注释自称"暂定契约"）。改法是**同一形状**：
把期望值从 `$"{filename} {sha}"` 换成 `new PackageFileInfo(filename, sha)`，断言语义与强度一字不变。

(B) `tests/Client.Tests/StateApiTests.cs` 三处：JSON fixture（`"files": ["wl_cty.dat", "MASTER.SCP"]`，
**目前没有 sha，必须补成对象数组**）、`ExpectedFullState()` 里的 `new[] { "wl_cty.dat", "MASTER.SCP" }`、
以及反序列化断言。客户端用例数必须仍是 **206**（纯适配，不增不减），
`Fixture_matches_shared_contract_serialization` 必须继续绿（它会把 fixture 与"序列化同一个对象"钉死）。

**除上述七处外不许动任何既有断言**；证据里逐行点名。另外 `DownloadTests.cs` 现有四条用例
（program 200 / 无令牌 401 / 未知包 404 / Range 206）是 AC3「program 行为不变」的回归基线，**不许改**。
- `.scratch/plans/C1.md`、`.scratch/evidence/C1.md`

**禁区**：`src/Client/**`（客户端接线另票）、`CONTEXT.md`、`SPEC.md`、`ClubN1MM.sln`、数据库 schema
（`package_files` 够用，**不许加列/加表**）、任何与 AC 无关的既有断言。

## 验证命令（本机唯一正确形态，三条都必须 exit 0）

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线：服务端 **70** / 客户端 **206**，只许涨；收口用 `dotnet build ClubN1MM.sln -m:1 -t:Rebuild` 强制全量重建。
（票面不用 `dotnet test`：本机禁用，见 `AGENTS.md`。）

## 实施口径（收口时若与实现有出入，追加到本文件末尾，**不改 AC 原文**）

1. **为什么逐文件而不是归档**：`package_files` 已按包持久化，逐文件端点不需要新表/新列，也不引入
   "归档要重新打包 + 重新校验 sha"的第二套真相；客户端按 sha 校验的既有习惯（`PackagePackageCache`）可直接复用。
2. **为什么不用单元摘要当 blob 名**：单元摘要是"两份文件内容的函数"，不是任何一份文件的字节；
   拿它当 blob 键永远找不到文件——这正是 500 的根因。
3. **成员校验是安全边界**：`/files/{sha256}` 若不校验成员关系，等于把 blobs 目录暴露成"知道 sha 就能读"的读接口。
4. **回退不受影响**：清单来自 `package_files`（跟包走），不来自 `data_sources` 的实时行——
   所以 pin 到旧一代数据包后，端点给出的仍是**那一代**的两个 sha。

### 实施口径追加（2026-11-03 收口；**AC 原文未改**）

证据全文：`.scratch/evidence/C1.md`；计划：`.scratch/plans/C1.md`。

**交付**：`src/Shared/Contracts.cs`（`PackageFileInfo` + `DataPackageRef.Files` 改类型）、
`src/Server/Endpoints/PackageEndpoints.cs`（两条新路由 + data→409）、`src/Server/Endpoints/StateEndpoints.cs`（结构化组装）；
新测试 `tests/Server.Tests/DataPackageFileEndpointsTests.cs`（**15 条**，AC1–AC6）。
**服务端 70 → 85，客户端 206 不变**；强制全量重建 0 警 0 错。红阶段实测 `72 通过 / 13 失败`，
并真实复现了旧 bug（`500 包体文件缺失：<单元摘要>`、`files[]` 元素是 `String`）。

**收口时新增/收紧的三条口径**：

1. **形状校验先行 + 大小写严格（`Ordinal`）**：`{sha256}` 段先做「64 位小写十六进制」形状校验，
   不合格直接 404，**不进查询、不碰盘**；成员匹配用**区分大小写**的精确匹配。
   理由：清单端点只发规范小写形式，客户端原样拿原样用；宽容会让同一个 blob 有两个 URL
   （日志/缓存/审计出现两种写法），而严格匹配顺手把"调用方自己拼了 sha"这类 bug 暴露成 404。
   用例 `AC2_uppercase_sha256_is_404_so_the_manifest_form_is_the_only_form`（含反向 200 对照）与
   `AC2_non_sha256_segment_is_404_before_any_lookup`（用"未知包 + 垃圾段也应回形状错误"证明顺序）钉住。
2. **`kind=data` 的 `/download` → 409**，正文是仓库既有 `{error}` JSON，指向 `/files`；
   **不含**旧文案「包体文件缺失」、**不含**服务器绝对路径（用例逐条断言）。program / config 行为一字不变。
3. **既有断言的改动面是 7 处（票面初稿写 3 处，复核后修正为 4 处服务端 + 3 处客户端）**：
   `DataWiringTests.cs:297/:348/:393/:450` 四处期望值、`StateApiTests.cs` 三处（含 JSON fixture
   **补 sha256**，否则契约改类型后编译失败）。全部**只换期望值、断言强度不变**；客户端用例数仍 206；
   另清理了两处已过期的"暂定格式…另开票"文案（只改文字，断言未动）。

**明确不做**：归档、客户端接线（`src/Client/**` 零改动）、加列/加表、清单端点 ETag/Range、
非 ASCII 文件名的 `Content-Disposition` 覆盖。
