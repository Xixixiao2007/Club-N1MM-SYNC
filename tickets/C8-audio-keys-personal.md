# C8 — 音频/设备类键归个人层（模式匹配，不猜具体键名）

- **阻塞边**：无（`N1mmIniWhitelist` 是数据；T5 的模式匹配机制已在位）
- **阻塞谁**：无
- **规模**：S
- **来源**：human 2026-11-03 决策「**音频键按道理应该归个人**」 + 同日确认「音频取证取不了 / 我没有用过」
  （见 `.scratch/evidence/audio-config-inventory.md`）

## 为什么现在能做，而不需要取证

音频配置**具体键名**拿不到（没有一台配过声卡的机器），但本票**不需要键名**：
T5 的白名单是**段+键模式匹配**（`Port*`/`ComPortNum*` 这类，专为抗版本漂移设计）。
所以用音频/设备相关的**保守超集**把这一类键圈进个人层即可 —— 这比猜具体键名更稳，
而且不会因为 N1MM 改个后缀就失效。

**已确知的方向性事实**（证据 §1，来自程序内嵌配置目录 `段,键, 默认值`）：
音频相关配置是 **ini 配置项**（不是注册表、不是 `.s3db`），且至少存在这些名字：
`Use LoggerPlus Audio`、`IsMuteMic`、`IsRadioCodec`（含 `1`/`2`）、`Monitor`、`Letters File Path`（`{WAVDIR}\`）、
`InputMixerDevice`/`OutputMixerDevice`（按电台）、`WaveOutputDeviceNumber`、`*Soundcard*` 一族。

## AC（可判定）

1. **音频开关类**：任意段里键名匹配 `*Audio*` / `*MuteMic*` / `*Codec*` → **个人层**。
   （覆盖已确知的 `[Configurer] Use LoggerPlus Audio`、`IsMuteMic`、`IsRadioCodec`、`IsRadioCodec 1/2`）
2. **设备选择类**：任意段里键名匹配 `*Mixer*` / `*Soundcard*` / `*DeviceNumber*` → **个人层**。
   （覆盖 `[Radio1] InputMixerDevice`/`OutputMixerDevice`、`WaveOutputDeviceNumber`、
   `DVKSoundCard`/`SO2RSoundCard`/`TXSoundCard`/`QSORecordingSoundCard`/`MessageRecordingSoundCard`）
   —— 匹配**大小写不敏感**（`SoundCard` 与 `Soundcard` 都要命中），但**输出保留原始拼写**。
3. **WAV 路径**：`[Configurer] Letters File Path`（值形如 `{WAVDIR}\`）→ 个人层（**机器相关路径**，显式规则）。
4. **不许误吞（反例用例，必须有）**：`[Configurer] Contest Type`、`[Configurer] DXLog Name`、
   `[Multi User] MultiOp Mode`、`[RTC] RTCEnable`、`[Digital] DigitalMode`、`[Digital] Digiwindowfont`
   **仍归共享层** —— 音频规则不得把非音频键带进个人层。
5. **合成行为**：共享层给这些键写了不同值 → 合成结果取**本机值**；非白名单键的行为一字不变。
6. **fail-closed 不受影响**：本机 ini 白名单命中数 = 0 仍拒绝合成。
7. **既有 28 条 T5 用例零改动全绿**；客户端用例数**只增不减**。

## 触摸集

- `src/Client/Config/N1mmIniWhitelist.cs`（新增音频/设备规则，附证据引用）
- `tests/Client.Tests/ConfigSynthesisTests.cs`（**新增**用例，`AC1..` 之外的 `Audio*` 前缀；不改既有断言）
- `dsh/tools/check-ticket.ps1` 的 `-IniProbe` 规则副本（**必须同步**，否则覆盖率探针会说谎 —— 这是 P6 并入时留下的显式同步义务）
- `.scratch/evidence/C8.md`、`.scratch/plans/C8.md`

**禁区**：`src/Shared/**`、`src/Server/**`、`src/Client/Ui/**`、`src/Client/Update/**`、`ClubN1MM.sln`、
`CONTEXT.md`、`SPEC.md`、`tickets/**`、`.scratch/progress.md`、**任何既有断言**。

## 验证命令（本机唯一正确形态，三条都必须 exit 0）

```
dotnet build ClubN1MM.sln -m:1
dotnet tests/Server.Tests/bin/Debug/net8.0/Server.Tests.dll
dotnet tests/Client.Tests/bin/Debug/net8.0-windows/Client.Tests.dll
```

基线：服务端 **85** / 客户端 **206**，只许涨；收口用 `-t:Rebuild` 强制全量重建。

## 实施口径

1. **为什么用模式而不是键名清单**：键名没取证到（human 确认取不了、也没用过 N1MM）；模式是 T5 的既有机制，
   且抗版本漂移 —— 猜一串具体键名才是真正的脆弱。
2. **为什么"保守超集"是可接受的**：超集的代价是"俱乐部能下发的范围更窄"（音频本来就该归个人，human 已定），
   收益是"成员的声卡设置不会被共享层冲掉"。方向与 human 的决策一致。
3. **风险与反向风险都记**：`*Codec*` 可能命中 `[Configurer] IsRadioCodec`（正是要的）；
   `*DeviceNumber*` 也可能命中串口类键 —— 但串口本来就归个人层（`Port*`），方向一致，不构成误吞。
   反例用例（AC4）就是用来防"规则越界"的。
4. **同步义务**：`check-ticket.ps1 -IniProbe` 里有一份规则副本（P6 并入时的取舍）；本票改规则必须两边一起改，
   并在证据里核对探针输出的规则数（38 → 38+N）。
