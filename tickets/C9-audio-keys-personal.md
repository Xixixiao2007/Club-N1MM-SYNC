# C9 — 音频/设备键按**实测键名**归个人层（决策 A：全部归个人）

- **阻塞边**：无（T5/C8 已收口，白名单是数据，加规则不改合成算法）
- **阻塞谁**：无（但它是「配置包接线」票的前提：接线后成员声卡不会被冲掉）
- **规模**：S
- **前置**：无。**本票推翻了 C8 的证据前提**，见下。

## 为什么有这张票（C8 的结论被推翻）

`audio-config-inventory.md` 曾结案：「选过声卡的机器上到底写哪个键不可得」。
2026-11-04 复核发现这个闭集假设是错的 —— **N1MM 的 exe 内嵌了 `段,键, 默认值` 的配置目录**（1831 条），
音频/设备相关 93 条（去噪后 55 个 (段,键)）。抽取命令：

```
python dsh/tools/n1mm-catalog-dump.py
```

交叉验证「这张目录就是 ini 的键名权威清单」：目录里有 `Other,LastVersionExecuted, 0.0.0`，
真机 ini 里正是 `[Other]LastVersionExecuted=1.0.11469.0`。

全量清单落盘：`.scratch/evidence/C9-catalog-audio-keys.txt`（含文件偏移，可复核）。

## human 已拍板（Q21 = A，2026-11-04）

**全部音频/设备键归个人层**（含 `Audio Type Option` 的 SO1V/SO2V 拓扑、音量/电平、录音电平、`API String`）。
代价已记账：俱乐部不再统一下发任何音频相关项。

## AC（可判定）

1. **清单驱动**：`.scratch/evidence/C9-catalog-audio-keys.txt` 里的 **55 个 (段,键)** 全部
   `N1mmIniWhitelist.IsPersonal(section, key) == true`。
2. **忽略大小写、不改拼写**：`[Other] tx sound card`、`[Other] SOUND LEVEL` 命中；合成输出保留原始拼写。
3. **不越界**：`[Configurer] Contest Type`、`[Configurer] DXLog Name`、`[Digital] DigitalMode`、
   `[Digital] Digiwindowfont`、`[Digital] Digiwindowfontsize`、`[Digital] DigiRXBackcolor` 仍为 `false`。
4. **合成行为**：共享层对音频键给出不同值时，本机值胜出（沿用 `Audio_AC5_*` 形态，补
   `TX Sound Card` / `Sound Level` 两行）；非音频键仍取共享层值。
5. **规则用模式不用逐键字符串**（抗版本漂移）：新增规则是 `*Sound*` / `*Volume*` / `*Recording*` /
   `[Other] API *String*` 这类模式，不允许把 55 个键名硬编码成 55 条规则。

## 触摸集

- `src/Client/Config/N1mmIniWhitelist.cs`（加 4 条模式规则 + 修订注释与证据引用）
- `tests/Client.Tests/ConfigSynthesisTests.cs`（加 `Audio_AC7_*` 清单驱动用例；`AudioRulesDoNotSwallow_*` 补哨兵）
- `.scratch/evidence/C9.md`（新建）
- `.scratch/evidence/audio-config-inventory.md`（追加「结论被推翻」节，**不删原文**）

## 验证命令（本机唯一正确形态）

```
dotnet build ClubN1MM.sln -m:1 -t:Rebuild
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

测试层级：**② 单模块**（客户端自己有 214 条基线，本票只碰 Config 一族；服务端无改动，仍全跑一次作回归）。

## 实施口径与理由（派活时补记）

- **规则粒度**：证据已到键名，但规则仍写成模式（`*Sound*` 而不是 55 条字符串）——理由与 `Port*` 相同：
  版本改名时模式仍命中；`fail-closed`（一个都没匹配上就拒绝合成）已由 T5 兜住。
- **凭据与共享层的既有边界不动**：`Score Reporting Password` 仍是凭据规则。
- **上一轮"音频取证不可得"的处置**：作为**错误结论**记账，不删原文（保留推理链），在文件头加作废标记。
