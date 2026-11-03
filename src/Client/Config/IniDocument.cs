using System.Text;

namespace ClubN1MM.Client.Config;

/// <summary>一行 ini 的分类（只认行，不做业务判断）。</summary>
public enum IniLineKind
{
    /// <summary>空行或全空白行。</summary>
    Blank,

    /// <summary>注释行（首个非空白字符是 <c>;</c> 或 <c>#</c>）。</summary>
    Comment,

    /// <summary><c>[段名]</c> 段头。</summary>
    SectionHeader,

    /// <summary>键值行（含首个 <c>=</c>）。</summary>
    KeyValue,

    /// <summary>其余无法识别的行（垃圾行）：原样保留，不参与合成。</summary>
    Other,
}

/// <summary>
/// 一行 ini。<see cref="Raw"/> 是**原始字节级文本**（不含换行符）——
/// 合成时"保序、保注释、保空行"全靠它原样搬运，绝不重新格式化。
/// </summary>
/// <param name="Kind">行分类。</param>
/// <param name="Raw">原始行文本。</param>
/// <param name="Section">所在段名；段头之前的行 = <c>null</c>；段头行 = 它自己的段名。</param>
/// <param name="Key">仅 <see cref="IniLineKind.KeyValue"/> 有：<c>=</c> 之前 trim 后的键名。</param>
/// <param name="Value">仅 <see cref="IniLineKind.KeyValue"/> 有：<c>=</c> 之后**原样**（含两端空白）。</param>
public sealed record IniLine(IniLineKind Kind, string Raw, string? Section, string? Key, string? Value);

/// <summary>
/// 一份 ini 的**行模型**（T5 合成的输入/输出）。
///
/// <para>它只回答三件事：这一行是什么、属于哪个段、换行与结尾长什么样。
/// "哪些键归个人层" 是 <see cref="N1mmIniWhitelist"/> 的事；"怎么合" 是
/// <see cref="ConfigSynthesisService"/> 的事 —— 三者分开，保序保注释才是可测的行为而不是巧合。</para>
/// </summary>
public sealed class IniDocument
{
    private IniDocument(IReadOnlyList<IniLine> lines, string newLine, bool endsWithNewLine, int keyValueCount)
    {
        Lines = lines;
        NewLine = newLine;
        EndsWithNewLine = endsWithNewLine;
        KeyValueCount = keyValueCount;
    }

    /// <summary>按文件顺序的行（含空行/注释）。</summary>
    public IReadOnlyList<IniLine> Lines { get; }

    /// <summary>原文的换行风格：<c>"\r\n"</c> 或 <c>"\n"</c>（全文无换行时默认 CRLF）。</summary>
    public string NewLine { get; }

    /// <summary>原文是否以换行结尾（写回时沿用，避免制造无意义的 diff）。</summary>
    public bool EndsWithNewLine { get; }

    /// <summary>键值行条数（共享层"空 ini"的判定依据）。</summary>
    public int KeyValueCount { get; }

    /// <summary>解析文本；BOM 会被剥掉（N1MM 真机 ini 是纯 ASCII，这里只是容错）。</summary>
    public static IniDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var body = text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
        var newLine = DetectNewLine(body);
        var endsWithNewLine = body.Length > 0 && (body[^1] == '\n' || body[^1] == '\r');

        var lines = new List<IniLine>();
        string? section = null;
        var keyValueCount = 0;

        foreach (var raw in SplitLines(body))
        {
            var line = Classify(raw, section);
            switch (line.Kind)
            {
                case IniLineKind.SectionHeader:
                    section = line.Section;
                    break;
                case IniLineKind.KeyValue:
                    keyValueCount++;
                    break;
            }

            lines.Add(line);
        }

        return new IniDocument(lines, newLine, endsWithNewLine, keyValueCount);
    }

    /// <summary>按给定行序拼回文本（换行与结尾换行由调用方决定）。</summary>
    public static string Join(IReadOnlyList<IniLine> lines, string newLine, bool endsWithNewLine)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(newLine);

        var builder = new StringBuilder();
        for (var index = 0; index < lines.Count; index++)
        {
            builder.Append(lines[index].Raw);
            if (index < lines.Count - 1 || endsWithNewLine)
            {
                builder.Append(newLine);
            }
        }

        return builder.ToString();
    }

    private static string DetectNewLine(string text)
    {
        var index = text.IndexOf('\n');
        if (index < 0)
        {
            return "\r\n";
        }

        return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>拆行：只按 CRLF/LF 拆，行内不保留 <c>\r</c>；末尾换行不额外产出一条空行。</summary>
    private static IEnumerable<string> SplitLines(string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            if (current == '\r')
            {
                yield return text[start..index];
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                start = index + 1;
            }
            else if (current == '\n')
            {
                yield return text[start..index];
                start = index + 1;
            }
        }

        if (start < text.Length)
        {
            yield return text[start..];
        }
    }

    private static IniLine Classify(string raw, string? section)
    {
        var trimmed = raw.Trim();

        if (trimmed.Length == 0)
        {
            return new IniLine(IniLineKind.Blank, raw, section, null, null);
        }

        if (trimmed[0] is ';' or '#')
        {
            return new IniLine(IniLineKind.Comment, raw, section, null, null);
        }

        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            return new IniLine(IniLineKind.SectionHeader, raw, trimmed[1..^1].Trim(), null, null);
        }

        var equals = raw.IndexOf('=');
        if (equals > 0)
        {
            var key = raw[..equals].Trim();
            if (key.Length > 0)
            {
                return new IniLine(IniLineKind.KeyValue, raw, section, key, raw[(equals + 1)..]);
            }
        }

        return new IniLine(IniLineKind.Other, raw, section, null, null);
    }
}
