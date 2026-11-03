namespace ClubN1MM.Shared.Freeze;

/// <summary>
/// 冻结判定（D13 / SPEC §3.2 / §5）。**纯逻辑**：没有 IO、没有 <c>DateTimeOffset.Now</c>，
/// "现在几点" 一律由调用方以 UTC 参数传入。这样四段边界可以被精确钉死，也让服务端的
/// <c>TimeProvider</c> 是唯一的时间来源（客户端时钟不参与判定 —— AC3）。
///
/// 两个窗口来源叠加，**任一命中即冻结**：
/// ① 周末窗口（AC1）：UTC 周五 10:00（**含**）→ 周一 12:00（**不含**），长 74 小时（14+24+24+12）；
/// ② 自定义窗口（AC2）：管理员设的 <c>[start, end)</c> —— 与周末窗口同约定：start 含、end 不含。
///    不采用闭区间，是因为"两个窗口在同一个时刻首尾相接"时闭区间会算出重叠的一瞬，
///    半开区间则能让 12:00 恰好交给下一个窗口（或交给"已解冻"）。
///
/// <c>weekend_freeze_enabled=false</c>（AC6）只关掉①，② 照旧生效。
/// </summary>
public static class FreezeEvaluator
{
    /// <summary>周末窗口长度：周五 10:00 UTC → 周一 12:00 UTC = 74 小时。</summary>
    public static readonly TimeSpan WeekendWindowLength = TimeSpan.FromHours(74);

    /// <summary>窗口起点（UTC）：周五 10:00。</summary>
    private static readonly TimeSpan FridayStart = TimeSpan.FromHours(10);

    /// <summary>窗口终点（UTC）：周一 12:00。</summary>
    private static readonly TimeSpan MondayEnd = TimeSpan.FromHours(12);

    /// <summary>
    /// 判定 <paramref name="nowUtc"/> 这一刻是否冻结。
    ///
    /// 返回 <c>null</c> 表示不冻结（下发给客户端的 <c>freeze</c> 字段就是 null，而不是
    /// <c>{active:false}</c> 的空壳 —— SPEC §3.2 的契约是 <c>freeze: { active, until_utc } | null</c>）。
    ///
    /// <para>
    /// <b>until_utc 取命中窗口里**最晚**的那个 end（取舍，理由在此）。</b>
    /// 客户端要用这个字段回答"最早什么时候可能解冻"。只要还有**任何一个**窗口拦着它，就解不了冻
    /// —— 所以正确答案是最后一个拦着它的窗口的 end。取最早的话，周末窗口 + 一个拖到下周的自定义窗口
    /// 同时命中时会给出"周一 12:00 就解冻"的假承诺，客户端会据此重试并一直失败。
    /// </para>
    ///
    /// <paramref name="customWindows"/> 里的非法区间（<c>end &lt;= start</c>）直接忽略：
    /// 零长/反向窗口什么都不该拦。管理端写入时已经拒了 <c>end &lt;= start</c>，这里是纵深防御
    /// （库里可能存着历史数据，或将来别的写入路径绕过了校验）。
    /// </summary>
    public static FreezeStatus? Evaluate(
        DateTimeOffset nowUtc,
        bool weekendFreezeEnabled,
        IEnumerable<(DateTimeOffset StartUtc, DateTimeOffset EndUtc)>? customWindows = null)
    {
        var now = nowUtc.ToUniversalTime();
        DateTimeOffset? latestEnd = null;

        // ① 周末窗口
        if (weekendFreezeEnabled && TryWeekendWindowEnd(now, out var weekendEnd))
        {
            latestEnd = weekendEnd;
        }

        // ② 自定义窗口：半开区间 [start, end)
        if (customWindows is not null)
        {
            foreach (var (startUtc, endUtc) in customWindows)
            {
                var windowStart = startUtc.ToUniversalTime();
                var windowEnd = endUtc.ToUniversalTime();

                if (windowEnd <= windowStart)
                {
                    continue; // 空区间/反向区间：不拦任何时刻
                }

                if (now < windowStart || now >= windowEnd)
                {
                    continue; // start 之前、end（含）之后都不在窗口内
                }

                if (latestEnd is not { } current || windowEnd > current)
                {
                    latestEnd = windowEnd;
                }
            }
        }

        return latestEnd is { } until ? new FreezeStatus(true, until) : null;
    }

    /// <summary>
    /// 算出"这个周末窗口在哪一刻结束"，并报告 <paramref name="utc"/> 是否在窗口内。
    ///
    /// 窗口一定结束在某个周一 12:00，所以只要求出"该周末的周一 00:00"再加 12 小时：
    /// 周五 +3 天，周六 +2 天，周日 +1 天，周一 +0 天。
    /// </summary>
    private static bool TryWeekendWindowEnd(DateTimeOffset utc, out DateTimeOffset endUtc)
    {
        var midnightUtc = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
        var daysToMonday = utc.DayOfWeek switch
        {
            DayOfWeek.Friday when utc.TimeOfDay >= FridayStart => 3,
            DayOfWeek.Saturday => 2,
            DayOfWeek.Sunday => 1,
            DayOfWeek.Monday when utc.TimeOfDay < MondayEnd => 0,
            _ => -1, // 周二/周三/周四，以及周五 10:00 之前、周一 12:00 之后
        };

        if (daysToMonday < 0)
        {
            endUtc = default;
            return false;
        }

        endUtc = midnightUtc.AddDays(daysToMonday).Add(MondayEnd);
        return true;
    }
}
