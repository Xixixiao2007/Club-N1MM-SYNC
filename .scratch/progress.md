# 进度快照（供会话中断/交接恢复）

**更新时间**：2026-11-02 20:40
**当前阶段**：Implement（指挥模式，Lead 只做派活+验收，不写实现代码）

## 已完成

| 票/调研 | 状态 | 证据 |
|---|---|---|
| 决策 D1–D18 | ✅ 全落 `CONTEXT.md` | — |
| T0 官方安装包 | ✅ 3 个包入 `.scratch/vendor/`（含哈希） | `.scratch/evidence/T0.md` |
| T1 静默安装实测 | ✅ `/S` 生效；**退出码会骗人**（更新包 1223 却装成功） | `.scratch/evidence/T1.md` |
| R1 数据源调研 | ✅ 四源境内直连可达，推翻"被墙"假设 | `.scratch/evidence/R1-data-sources.md` |
| T2 服务端骨架 | ✅ 9/9 AC，22 测试绿；Lead 独立复算通过；commit `e9b4231` | `.scratch/evidence/T2.md` |

## 进行中（两个执行者并行）

- `builder-t3` → T3 客户端 enroll + 版本检测（作用域 `src/Client`、`tests/Client.Tests`）
- `builder-t9` → T9 SQLite 访问抽象（作用域 `src/Server/Data`）

## 环境硬事实（违反必踩坑）

1. **`dotnet test` 不可用**：vstest testhost 启动即崩 `Win32Exception 5`
2. **`dotnet build` 必须带 `-m:1`**：默认多进程会死锁（30 僵死进程、零输出）
3. 命令 **180 秒无输出即判失败**，禁止原样重试
4. **NuGet 不可达**；离线源 `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages`（有 MSTest 3.1.1，无 xUnit、无 Microsoft.Data.Sqlite）
5. HTTPS 只能用 **Python + OpenSSL**（Schannel 坏了）；代理 `127.0.0.1:7890`
6. 本机 **UAC 已禁用**；N1MM 已升到 `1.0.11469`

## 未开始

T4（安装链）、T5（配置合成）、T6（冻结/回滚，含 D13 周末窗口）、T7（管理功能）、T8（数据包，D17 已定）

## 未决

- D3 的残余风险：**签名校验未采纳**（`CONTEXT.md` 已记为开放项）
- D7 的私有键白名单：**必须先运行一次 N1MM 生成 ini** 再定，禁止猜
