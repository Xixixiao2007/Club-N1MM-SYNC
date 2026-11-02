# T1 — 静默安装实测

- **阻塞边**：`blocked_by = T0`
- **阻塞谁**：T4
- **规模**：S（半天内）

## 为什么排这么前

整个方案的"自动安装"承诺押在"NSIS 安装器能用 `/S` 静默跑"上。已在 `Uninstall.exe` 里实测到 `Nullsoft` / `NSIS` 字符串，installer 家族确认；但**开关是否真生效未实测**。

## AC（可判定）

在**测试机**上执行安装包 `/S`，二选一都算过：

- **成功**：退出码 0，且安装后 `DisplayVersion` 等于包内版本（即安装包自带的版本号）。
- **失败**：完整记录实际行为——是否弹 UI、是否需要 UAC、退出码、错误信息——并给出下一步结论（改用 `/S /D=<dir>`，或确认必须走 UAC 路径）。

结论写进 `.scratch/evidence/T1.md`，并同步修正 `SPEC.md` 第 5.5 节。

## 触摸集

- `.scratch/evidence/T1.md`（新建/更新）
- `SPEC.md`（仅第 5.5 节结论行）

## 验证命令

```powershell
# 安装前
(Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\N1MM Logger+').DisplayVersion
# 执行
$p = Start-Process -FilePath '<安装包路径>' -ArgumentList '/S' -PassThru -Wait
$p.ExitCode
# 安装后
(Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\N1MM Logger+').DisplayVersion
```

## 高风险提示（必须先问人）

在**本机**跑会把已装的 `1.0.10715` 换成别的版本。**优先用虚拟机或次要机器**。若必须动本机，开工前向 human 确认。
