# T5 — 配置合成（共享层 + 个人层 → 生效 ini）

- **阻塞边**：`blocked_by = T3`
- **额外前置**：N1MM 在本机**必须已运行过至少一次**（否则 `UserDir` 与 ini 都不存在）
- **阻塞谁**：无
- **规模**：M

## 第一步（必须先做，否则白写）

让 N1MM 跑一次，把生成的 `N1MMLogger.ini` 的 **section / key 清单** dump 到：

```
.scratch/evidence/T5-ini-inventory.md
```

白名单**据此定稿**——`SPEC.md` 5.6.1 明确禁止猜。候选范围：呼号/操作员、串口与电台型号、音频设备。

## AC（可判定）

给定一份共享层 ini 与一份本机 ini：

1. 合成结果里，**白名单键**取本机值（个人项不被覆盖）
2. 合成结果里，**非白名单键**取共享层值
3. 合成前原文件被备份为 `N1MMLogger.ini.bak-<yyyyMMddHHmmss>`
4. 若 `N1MMLogger` 进程在运行 → **拒绝合成**并提示关闭（不得强杀进程）
5. 写入是原子的（临时文件 + 替换），中途失败不留下半个文件
6. `UserDir` 注册表键缺失时，回退 `%USERPROFILE%\Documents\N1MM Logger+` 并提示"N1MM 需先运行一次"

## 触摸集

- `src/Client/Config/**`（新建）
- `tests/Client.Tests/Config*`（新建）
- `.scratch/evidence/T5-ini-inventory.md`（新建）

## 验证命令

```powershell
dotnet test tests/Client.Tests/Client.Tests.csproj --filter "FullyQualifiedName~Config"
```

**测试分层**：L1（用两份构造 ini 做单测）+ 真机一次合成。
