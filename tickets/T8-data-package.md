# T8 — 数据包来源与许可（R1 发现引出的新票）

- **阻塞边**：无
- **阻塞谁**：数据包相关的 T7 分发包功能
- **规模**：S（主要是一次决策 + 配置化）
- **由来**：R1 实测发现四类数据来源分散、许可状况不一，且 N1MM 自身下载入口已 404

## 背景事实（见 CONTEXT.md「数据源与许可」）

- `wl_cty.dat`（非 `cty.dat`）：`http://www.country-files.com/cty/wl_cty.dat`，**MIT 措辞可再分发**
- `MASTER.SCP`：`http://www.supercheckpartial.com/MASTER.SCP`，**ETag = sha256**，许可上游沉默
- Call History（230 个）/ UDC（405 个）：N1MM 官方画廊，**无许可声明**
- 四源当日境内**直连可达**；N1MM 内置旧地址已 404

## AC（可判定）

> 决策已定（D17）：**服务器只管 `wl_cty.dat` + `MASTER.SCP`；Call History / UDC 不下载、只提醒。**

1. 两份数据各自来源 URL 由**配置项**指定，不写死在代码里
2. 抓取后校验：`wl_cty.dat` 须含 `=VER\d+`；`MASTER.SCP` 须含 `Release \d{4}\.\d{2}\.\d{2}`；校验失败即拒绝入库
3. `MASTER.SCP` 支持 **ETag 短路**：服务端存 ETag（= sha256），未变则不重新下载、不产生新版本
4. **Call History / UDC 不进服务端**：客户端仅提供"是否安装/是否过期"的提示 + 打开官方页链接
5. 服务端对每份数据包记录：来源 URL、抓取时间、校验串，写入审计
6. 客户端显示当前数据版本（从文件内容解析 `VER…` / `Release …`），与服务器下发对比给出提示

## 触摸集

- `src/Shared/Data/**`、`src/Server/Data/**`、`tests/Server.Tests/Data*`

## 验证命令

> ⚠ 本机 `dotnet test` 不可用；`dotnet build` 必须带 `-m:1`（见 `.scratch/issues/I1-test-host-recursion.md`）。

```powershell
dotnet build src/Server/ClubN1MM.Server.csproj -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
```

基线下限：服务端 **30** 条必须仍全绿且断言不改，新增 Data 用例叠加。

## 待决策

数据包是"服务端缓存分发"还是"客户端直连官方源"——取决于 human 对许可与可达性的取舍（见 Q22）。
