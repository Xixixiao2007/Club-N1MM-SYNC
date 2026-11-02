using System.Text;

namespace ClubN1MM.Client.Versioning;

/// <summary>某一次版本读取尝试的痕迹（成功或失败都记，便于排障与"如实回答未安装"）。</summary>
public sealed record VersionProbeAttempt(string SourceName, string Diagnostic);

/// <summary>
/// 「本机装没装 N1MM、装的是哪版」的结论（AC2 / AC3）。
///
/// 刻意做成**二选一**而不是「版本号 + bool」：AC3 要求两处都取不到时**明确**返回未安装，
/// 且不得猜测。用一个可空的 <see cref="Version"/> 表示"不知道"最容易在下游被当成 0.0.0.0
/// 参与比较，从而把"未安装"错判成"需要升级"。这里把两种情况做成不同的取值路径，
/// 下游必须先判断 <see cref="IsInstalled"/> 才能拿到版本。
/// </summary>
public sealed class InstalledVersionResult
{
    private static readonly VersionProbeAttempt[] NoAttempts = [];

    private InstalledVersionResult(N1mmVersion? version, string? sourceName, IReadOnlyList<VersionProbeAttempt> attempts)
    {
        Version = version;
        SourceName = sourceName;
        Attempts = attempts;
    }

    /// <summary>读到了：版本与来源都确定。</summary>
    public static InstalledVersionResult Found(N1mmVersion version, string sourceName)
        => new(version, sourceName, NoAttempts);

    /// <summary>没读到：<see cref="Version"/> 与 <see cref="SourceName"/> 必为 null，所有尝试原因都留档。</summary>
    public static InstalledVersionResult NotFound(IReadOnlyList<VersionProbeAttempt> attempts)
        => new(null, null, attempts ?? NoAttempts);

    public bool IsInstalled => Version is not null;

    public N1mmVersion? Version { get; }

    public string? SourceName { get; }

    public IReadOnlyList<VersionProbeAttempt> Attempts { get; }

    /// <summary>给人看的结论，可直接进日志/UI。未安装时把每个来源的失败原因都列出来。</summary>
    public string Describe()
    {
        if (Version is { } version)
        {
            return $"已安装 N1MM {version}（来源：{SourceName}）";
        }

        var builder = new StringBuilder("未安装 N1MM（未读到版本；不猜测、不静默安装）");
        if (Attempts.Count > 0)
        {
            builder.Append("；已尝试：");
            for (var i = 0; i < Attempts.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append("；");
                }

                builder.Append(Attempts[i].SourceName).Append(" → ").Append(Attempts[i].Diagnostic);
            }
        }

        return builder.ToString();
    }
}
