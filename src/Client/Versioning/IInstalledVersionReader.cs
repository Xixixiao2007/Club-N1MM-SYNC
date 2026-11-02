namespace ClubN1MM.Client.Versioning;

/// <summary>
/// 「本机已装版本」的一个读取来源（SPEC §5.3 的两条路径各是一个实现）。
///
/// 做成接口而不是 `if/else`，是因为 AC2「优先注册表、缺失回退 exe」与
/// AC3「两处都取不到 → 未安装」在结构上是同一件事：按序尝试，全失败即未安装。
/// 这样回退顺序可以被测试逐条钉死，读写代码也不必为了可测性造假注册表。
/// </summary>
public interface IInstalledVersionReader
{
    /// <summary>人话来源名，会出现在诊断与 UI 提示里（如「注册表 DisplayVersion」）。</summary>
    string SourceName { get; }

    /// <summary>读到返回 true；读不到返回 false，并在 <paramref name="diagnostic"/> 说明原因。</summary>
    bool TryRead(out N1mmVersion version, out string diagnostic);
}
