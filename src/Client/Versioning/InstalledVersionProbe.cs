namespace ClubN1MM.Client.Versioning;

/// <summary>
/// 本机版本探测的深模块：外面只看到"装没装 + 哪版 + 从哪读的"，
/// 内部的优先顺序、回退、异常隔离开销全在这里。
///
/// 顺序即 SPEC §5.3：注册表 DisplayVersion → exe FileVersion → 判定未安装。
/// </summary>
public sealed class InstalledVersionProbe
{
    private readonly IReadOnlyList<IInstalledVersionReader> _readers;

    public InstalledVersionProbe(params IInstalledVersionReader[] readers)
    {
        _readers = readers ?? [];
    }

    /// <summary>SPEC §5.3 的两条真实路径，按顺序。</summary>
    public static InstalledVersionProbe CreateDefault()
        => new(new RegistryDisplayVersionReader(), new ExeFileVersionReader());

    /// <summary>
    /// 按序尝试各来源，第一个成功者胜出；全部失败 → <see cref="InstalledVersionResult.NotFound"/>。
    /// 单个来源抛异常不会拖垮整体（记录该来源的失败原因后继续回退）。
    /// </summary>
    public InstalledVersionResult Probe()
    {
        var attempts = new List<VersionProbeAttempt>(_readers.Count);

        foreach (var reader in _readers)
        {
            try
            {
                if (reader.TryRead(out var version, out var diagnostic))
                {
                    return InstalledVersionResult.Found(version, reader.SourceName);
                }

                attempts.Add(new VersionProbeAttempt(reader.SourceName, diagnostic));
            }
            catch (Exception ex)
            {
                attempts.Add(new VersionProbeAttempt(reader.SourceName, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        return InstalledVersionResult.NotFound(attempts);
    }

    /// <summary>只要版本号（没有就 null）。**不要**在业务比较里用它，先判 <c>IsInstalled</c>。</summary>
    public N1mmVersion? ProbeOrNull() => Probe().Version;
}
