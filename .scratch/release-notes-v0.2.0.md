**v0.2 = 把"三类包"真的接到成员机上。** v0.1.0 交付的是"有接口没人用"的能力；这一版把它们接进更新周期、
并补上共享层的生产端。

### 新增

- **配置落地（C11）**：客户端按 `/state.configs[]` 下载配置包 → sha256 校验 → 调合成器（共享层 + 个人层 →
  生效 `N1MM Logger.ini`）。校验先于合成、N1MM 运行中拒绝且不强杀、缓存按 sha256 复用、失败不留半个文件。
- **数据落地（C12）**：`wl_cty.dat` / `MASTER.SCP` 下载到 `<UserDir>\SupportFiles\`（落点来自实测取证），
  两阶段执行：先全部下到暂存位并校验，再逐个备份 + 原子替换；**文件名白名单**（只认这两个名字）是安全边界。
- **共享层导出（C13）**：`--export-shared <out.ini>` 从本机 ini 导出可上传的共享层，按白名单**反向剥离**
  全部个人项与凭据（凭据值绝不出现），保留段/键顺序与注释。
- **更新周期接线（C14）**：`--check` 依次执行 程序版本 → 配置落地 → 数据落地，任一步失败不阻断后续；
  `config:` / `data:` 两行机读输出；退出码语义不变。**冻结期只停装版本**（D21），配置与数据照常。
- **音频/设备键**：按 N1MM 内嵌配置目录的**实测键名**全部归个人层（C9）。

### 变更

- 白名单规则 45 → 49 条（`*Sound*` / `*Volume*` / `*Recording*` / `[Other] API *String*`）
- `ClientSettings` 新增 `SelectedConfigPackageId`

### 运行前提

产物是**框架依赖发布**（构建机离线拿不到 runtime pack）：服务器需 .NET 8 ASP.NET Core Runtime，
客户端需 .NET 8 Desktop Runtime。

### 已知限制

- 没有主窗 UI（C15）：配置选择目前靠 `settings.json` 的 `selectedConfigPackageId` 与 `--check`
- 冻结期不停配置/数据（D21 的口径，不是遗漏）
- 仅 Windows 客户端；服务端 Linux 路径已抽象但未在 CI 验证
- 客户端无单实例互斥（计划任务周期远大于单次执行，风险低）

### 校验

`SHA256SUMS.txt` 与两个 zip 一并附在本 Release。
