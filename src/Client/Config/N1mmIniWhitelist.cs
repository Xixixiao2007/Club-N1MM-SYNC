namespace ClubN1MM.Client.Config;

/// <summary>
/// 一条白名单规则：<b>段模式 + 键模式</b>（<c>*</c> 通配，整串匹配，忽略大小写）。
///
/// <para>白名单是 <b>human 拍板的数据</b>（见 `.scratch/evidence/T5-ini-inventory.md` §14–§15），
/// 不是散落在 if 里的常量。用模式而不用固定字符串，是为了抗版本漂移：
/// 证据来自 N1MM <c>1.0.11031.0</c>，目标版是 <c>1.0.11469.0</c>，
/// 固定写死 8 份 <c>Port1..8</c> 的键名等于把"版本改名"变成静默失效。</para>
/// </summary>
/// <param name="SectionPattern">段名模式（如 <c>Port*</c>、<c>*</c>）。</param>
/// <param name="KeyPattern">键名模式（如 <c>ComPortNum*</c>、<c>*</c>）。</param>
/// <param name="Rationale">为什么这条键归个人层（证据引用，便于复核）。</param>
public sealed record WhitelistRule(string SectionPattern, string KeyPattern, string Rationale)
{
    /// <summary>
    /// 凭据类键（目前只有 <c>[Other] Score Reporting Password</c>）：
    /// 它 <b>归个人层</b>（本机有就原样保留），但 <b>永远不从共享层取</b>、<b>永不进日志/证据</b>。
    /// </summary>
    public bool IsCredential { get; init; }
}

/// <summary>
/// N1MM 私有键白名单（首版）：**哪些键取本机值**。
///
/// <para>划定依据（human 已拍板，不重新调查）：操作员、串口+电台（含 LPT/Winkey）、
/// 界面偏好（颜色/字体/窗口几何/IsOpen/FontSizeAdjustments/Graphing）、
/// 机器足迹（LastVersionExecuted / IngorePacketSpotsBefore / AHKSettingSetOnce）、
/// 机器相关的 RecentContest 与 ExternalBroadcast，以及比赛上报密码（凭据）；
/// 音频/设备类键**全部归个人层**（human 2026-11-04 拍板 A），键名已由 exe 内嵌配置目录实测定稿，
/// 见 `.scratch/evidence/C9-catalog-audio-keys.txt`。</para>
/// </summary>
public static class N1mmIniWhitelist
{
    /// <summary>串口/电台族：Port1–Port8 与 Lpt1–Lpt3 共用同一组键模式（数字后缀由 <c>*</c> 覆盖）。</summary>
    private static readonly string[] RadioPortKeyPatterns =
    [
        "ComPortNum*",
        "PortSpeed*",
        "PortStopBits*",
        "DTRFunction*",
        "RTSFunction*",
        "RadioName*",
        "RadioType*",
        "IcomCode*",
        "IsRadioPort*",
        "AssociatedDigWndNr*",
    ];

    /// <summary>窗口几何键（任意段）。</summary>
    private static readonly string[] WindowGeometryKeys = ["Left", "Top", "Width", "Height", "WindowState"];

    /// <summary>完整规则表（顺序即文档顺序，不含语义）。</summary>
    public static IReadOnlyList<WhitelistRule> Rules { get; } = BuildRules();

    /// <summary>是否属于个人层（白名单命中；凭据也算命中）。</summary>
    public static bool IsPersonal(string? section, string key)
    {
        if (section is null || string.IsNullOrEmpty(key))
        {
            return false;
        }

        foreach (var rule in Rules)
        {
            if (MatchesWildcard(rule.SectionPattern, section) && MatchesWildcard(rule.KeyPattern, key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>是否凭据类键（<c>[Other] Score Reporting Password</c>，匹配忽略大小写）。</summary>
    public static bool IsCredential(string? section, string key)
    {
        if (section is null || string.IsNullOrEmpty(key))
        {
            return false;
        }

        foreach (var rule in Rules)
        {
            if (rule.IsCredential
                && MatchesWildcard(rule.SectionPattern, section)
                && MatchesWildcard(rule.KeyPattern, key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>*</c> 通配的整串匹配（忽略大小写；只支持 <c>*</c>，不引入正则或 <c>?</c>）。
    /// 用两指针回溯，O(模式+值)。
    /// </summary>
    public static bool MatchesWildcard(string pattern, string value)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(value);

        var patternIndex = 0;
        var valueIndex = 0;
        var starIndex = -1;
        var starMatchStart = 0;

        while (valueIndex < value.Length)
        {
            if (patternIndex < pattern.Length && SameChar(pattern[patternIndex], value[valueIndex]))
            {
                patternIndex++;
                valueIndex++;
            }
            else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starIndex = patternIndex;
                starMatchStart = valueIndex;
                patternIndex++;
            }
            else if (starIndex >= 0)
            {
                patternIndex = starIndex + 1;
                starMatchStart++;
                valueIndex = starMatchStart;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    private static WhitelistRule[] BuildRules()
    {
        var rules = new List<WhitelistRule>
        {
            new("EntryWindow", "Operator", "呼号/操作员（实测为 [EntryWindow] Operator）"),
        };

        foreach (var keyPattern in RadioPortKeyPatterns)
        {
            rules.Add(new WhitelistRule("Port*", keyPattern, "串口 + 电台型号（Port1–Port8 同族）"));
            rules.Add(new WhitelistRule("Lpt*", keyPattern, "LPT 同族（Lpt1–Lpt3，编号后缀继续顺延）"));
        }

        rules.Add(new WhitelistRule("Winkey", "*", "Winkey 全段"));

        // 凭据：归个人层，但**永不从共享层取**（见 IsCredential 与合成算法）
        rules.Add(new WhitelistRule("Other", "Score Reporting Password", "比赛上报密码（凭据；永不外发、永不写日志）")
        {
            IsCredential = true,
        });

        rules.Add(new WhitelistRule("Configurer", "RecentContest*", "机器相关：含本机绝对路径与时间戳"));
        rules.Add(new WhitelistRule("ExternalBroadcast", "*", "机器相关：127.0.0.1 端口"));

        // 界面偏好 = 个人层（human 2026-11-03 拍板「全部归个人」）
        rules.Add(new WhitelistRule("ApplicationColors", "*", "界面偏好：颜色"));
        rules.Add(new WhitelistRule("ApplicationFonts", "*", "界面偏好：字体"));
        rules.Add(new WhitelistRule("FontSizeAdjustments", "*", "界面偏好：字号微调"));
        rules.Add(new WhitelistRule("Graphing", "*", "界面偏好：图形显示"));

        rules.Add(new WhitelistRule("*", "IsOpen", "子窗口开关（任意段的显示习惯）"));

        foreach (var keyPattern in WindowGeometryKeys)
        {
            rules.Add(new WhitelistRule("*", keyPattern, "窗口几何（任意段）"));
        }

        // 机器足迹：程序自己写的历史状态
        rules.Add(new WhitelistRule("Other", "LastVersionExecuted", "机器足迹：上次运行版本"));
        rules.Add(new WhitelistRule("Other", "IngorePacketSpotsBefore", "机器足迹（原文拼写如此）"));
        rules.Add(new WhitelistRule("Function Keys", "AHKSettingSetOnce", "机器足迹：AHK 标记"));

        // 音频 / 设备类 = 个人层（human 2026-11-03 拍板「音频键按道理应该归个人」，2026-11-04 拍板 A 扩到全部）。
        // C8 时的证据只有方向性事实（`Use LoggerPlus Audio` / `IsMuteMic` / `IsRadioCodec(+1/2)` / `Letters File Path`
        // 已确知，其余不可得），所以先只圈类。**C9 推翻了这个前提**：键名可从 exe 内嵌配置目录实测得到，
        // 见 `.scratch/evidence/C9-catalog-audio-keys.txt`；下面 6 条是 C8 的模式，C9 追加 4 条补漏。
        // 与 `Port*` 同一取舍：模式抗版本漂移，硬编码一串键名才是脆弱。
        rules.Add(new WhitelistRule("*", "*Audio*",
            "音频开关（任意段）：Use LoggerPlus Audio 一族；证据 audio-config-inventory.md §1 事实 4"));
        rules.Add(new WhitelistRule("*", "*MuteMic*",
            "麦克风静音开关（任意段）：IsMuteMic；同上"));
        rules.Add(new WhitelistRule("*", "*Codec*",
            "音频编解码开关（任意段）：IsRadioCodec / IsRadioCodec 1/2；同上"));
        rules.Add(new WhitelistRule("*", "*Mixer*",
            "设备选择（按电台各一份）：InputMixerDevice / OutputMixerDevice；证据同文件 §1 事实 5"));
        rules.Add(new WhitelistRule("*", "*Soundcard*",
            "声卡选择一族：DVKSoundCard/SO2RSoundCard/TXSoundCard/QSORecordingSoundCard/MessageRecordingSoundCard。"
            + "匹配忽略大小写（SoundCard 与 Soundcard 两种拼写都命中），但**输出保留原始拼写**（白名单只做判定，不改写键名）；证据同上"));
        rules.Add(new WhitelistRule("*", "*DeviceNumber*",
            "设备编号：WaveOutputDeviceNumber；证据同上。"
            + "反向风险已判过：这条宽模式也可能命中串口/电台的设备号类键 —— 但串口本来就归个人层（Port*/Lpt*），"
            + "方向一致，不构成误吞；反例由 AudioRulesDoNotSwallow_* 与 Audio_AC4_* 用例钉住"));
        rules.Add(new WhitelistRule("Configurer", "Letters File Path",
            "WAV 消息文件目录，值是机器相关路径（形如 {WAVDIR}\\）：显式一条、**只绑 [Configurer]**，不扩成任意段；证据 §1 事实 4"));

        // ---- C9（human 2026-11-04 拍板 A：**全部**音频/设备键归个人层）--------------------------------
        // 证据换了：不再是"方向性事实 + 保守超集"，而是 exe 内嵌配置目录抽出的**真实键名**
        // （1831 条目录，音频/设备 55 个 (段,键)；清单 `.scratch/evidence/C9-catalog-audio-keys.txt`）。
        // 上一版漏掉的正是不带 Audio 字样的那些：`TX Sound Card`（带空格）、`Sound Level`、
        // `Volume Level`、`Recording Mic* Level`、`API String`、`SO2R Sound Control`……
        // 规则仍是**模式**（理由同 `Port*`：抗版本改名；漏匹配由 T5 的 fail-closed 兜住）。
        rules.Add(new WhitelistRule("*", "*Sound*",
            "声卡与声音一族（任意段）：TX Sound Card(+2/+String)、Announcement/Message/QSO/DVK/SO2R Sound Card、"
            + "Sound Level、SoundCardNum、CW Sound Freq、SO2R Sound Control、PSKSoundCardNum*、PSKwSoundCH*、Play * Sound；"
            + "证据 C9-catalog-audio-keys.txt"));
        rules.Add(new WhitelistRule("*", "*Volume*",
            "输出音量一族：Left/Right Output Volume、Volume Level；证据同上"));
        rules.Add(new WhitelistRule("*", "*Recording*",
            "录音一族：Message Recording1/2 String、NumRecording Channels1/2、Recording Mic1/2 Level、"
            + "DVK RecordingBits、API Recording String；证据同上"));
        rules.Add(new WhitelistRule("Other", "API *String*",
            "音频 API 选择（值 WaveOut）：[Other] API String / API Recording String；只绑 [Other]，不扩成任意段；证据同上"));

        return [.. rules];
    }

    private static bool SameChar(char left, char right) => char.ToUpperInvariant(left) == char.ToUpperInvariant(right);
}
