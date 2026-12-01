# C10 — v0.1.0 发布（源码 + GitHub Release 产物）

- **阻塞边**：无（功能线已在 T0–T15/C1/C8/C9 收口）
- **阻塞谁**：无
- **规模**：M（打包与对外文档，不改产品逻辑）
- **human 决策**：Q22 = A（2026-11-04）——**公开发布** `Xixixiao2007/Club-N1MM-SYNC`，**MIT** 许可，`v0.1.0`，
  Release notes 明写已知限制。

## 为什么要这张票

仓库里从来没有对外可见的东西：无 `README`、无 `LICENSE`、无 `CHANGELOG`、无 `.github/`、无 `dist/` 产物、
无 remote。按"正常开源软件"的形态补齐：源码 + 版本号 + CI + Release（产物 + 校验和 + 发布说明）。

## AC（可判定）

1. 仓库根有 `README.md`（是什么/现状/快速开始/已知限制/文档索引）、`LICENSE`（MIT）、`CHANGELOG.md`。
2. `.github/workflows/ci.yml` 存在：`windows-latest` 上 `restore → build -m:1 → 跑两个测试 dll`；
   且有 `paths-ignore`（纯文档推送不占 Actions 分钟）。
3. **本地**三条命令仍全绿（发布准备不得把本机验证弄坏）。
4. `dotnet publish` 出两份自包含产物（server / client，`win-x64`）+ `SHA256SUMS.txt`。
5. GitHub 上有公开仓库 `Xixixiao2007/Club-N1MM-SYNC`、tag `v0.1.0`、Release 附两个 zip 与校验和。
6. **回读校验**：`GET /repos/.../git/ref/tags/v0.1.0` 的 commit sha == 本地 `git rev-parse HEAD`；
   上传资产的 SHA256 与本地一致。

## 触摸集

- 新建：`README.md`、`LICENSE`、`CHANGELOG.md`、`.github/workflows/ci.yml`
- 修改：`Directory.Build.props`（统一 `Version=0.1.0`）、`.gitignore`（忽略 `dist/`）
- 不动任何 `src/**`、`tests/**` 业务代码

## 验证

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

再以 API 回读远端（不依赖 `git ls-remote`）。

## 实施口径与理由

- **不把本机的离线 NuGet 路径搬进 CI**：三个 csproj 里的 `RestoreSources` 指向本机 VS 离线源，
  CI 上用命令行全局属性覆盖（`-p:RestoreSources=https://api.nuget.org/v3/index.json`），
  **不改 csproj**——本地行为一字不动，CI 才拿到网上的 MSTest。
- **`Client.Tests` 的 `Version=1.0.10715` 是刻意的**（T3 AC2 的 FileVersion 回退用例需要真实版本资源），
  它必须盖过 `Directory.Build.props` 的 0.1.0；项目级属性优先，无需特判。
- **发布链路按 `github-upload` 技能**：本机无 `gh` CLI → 建仓/发 Release 走 REST（`api.github.com` 直连可达）；
  推送优先 `http.extraHeader`（沙箱内凭据助手必死），代理断则切 Git Data API。
- **已知限制必须写进 Release notes**：配置包下载/合成接线、数据包客户端落地仍是 v0.2 待办。
