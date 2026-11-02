# 进度快照

- 阶段：**Implement（指挥模式）** —— 本会话只调度与评审，不直接写实现代码
- 已交付：`CONTEXT.md`（D1–D16 + N1MM 实测事实 + 词表）、`SPEC.md`（规格 + 7 张 tracer bullet）、`tickets/`（T0–T7 + README 索引）
- 进行中：
  - **T2 服务端骨架** → 交给独立执行者（写作用域：sln / src/Shared / src/Server / tests/Server.Tests）
  - **R1 数据包来源调研** → 并行只读执行者（唯一产出 .scratch/evidence/R1-data-sources.md）
- 等人工：**T0 获取官方安装包**（本机无包，境内下载站不可达）→ 解锁 T1 → 解锁 T4
- 后续可并行的票（T2 落地后）：T3、T6；T5 另需"让 N1MM 跑一次生成 ini"
- 约定：无 git remote，不 push；每票完成须有命令 + 退出码 + 证据路径
