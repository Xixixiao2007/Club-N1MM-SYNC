using ClubN1MM.Server.Endpoints;
using ClubN1MM.Shared;
using ClubN1MM.Shared.Freeze;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// T6 冻结判定（D13 / SPEC §3.2 / §5）。
///
/// 分两层：
/// ① 纯逻辑（<see cref="FreezeEvaluator"/>）—— 四段边界、窗口叠加、开关，全部以**传入的 UTC 时刻**为准，
///    没有任何 <c>DateTimeOffset.Now</c>，所以用例是确定性的；
/// ② 集成（<c>GET /api/state</c>）—— 真 Kestrel + 真 HTTP，用固定时钟（<see cref="FixedClock"/>）把
///    "服务器判定、客户端只消费" 这条 AC3 钉在线上契约上。
///
/// 日期锚点：**2026-11-06 是周五、2026-11-09 是周一**，与 <c>AdminFlowsTests</c> 里那个「比赛周末」同一天。
/// </summary>
[TestClass]
public sealed class FreezeTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    /// <summary>窗口起点（含）：周五 10:00 UTC。</summary>
    private static readonly DateTimeOffset FridayStart = Utc(2026, 11, 6, 10, 0, 0);

    /// <summary>窗口终点（不含）：周一 12:00 UTC。</summary>
    private static readonly DateTimeOffset MondayEnd = Utc(2026, 11, 9, 12, 0, 0);

    private static FreezeStatus? Evaluate(
        DateTimeOffset nowUtc,
        bool weekendFreezeEnabled = true,
        params (DateTimeOffset Start, DateTimeOffset End)[] windows) =>
        FreezeEvaluator.Evaluate(nowUtc, weekendFreezeEnabled, windows);

    // ---------- AC1：周末窗口（周五 10:00 含 → 周一 12:00 不含） ----------

    [TestMethod]
    public void AC1_friday_0959_59_is_not_frozen() =>
        Assert.IsNull(Evaluate(Utc(2026, 11, 6, 9, 59, 59)), "周五 09:59:59Z 尚未进窗口");

    [TestMethod]
    public void AC1_friday_1000_00_freezes_until_monday_noon()
    {
        var status = Evaluate(FridayStart);

        Assert.IsNotNull(status, "周五 10:00:00Z 必须进窗口（起点含）");
        Assert.IsTrue(status!.Active);
        Assert.AreEqual(MondayEnd, status.UntilUtc);
    }

    [TestMethod]
    public void AC1_monday_1159_59_is_still_frozen()
    {
        var status = Evaluate(Utc(2026, 11, 9, 11, 59, 59));

        Assert.IsNotNull(status, "周一 11:59:59Z 仍在窗口内");
        Assert.AreEqual(MondayEnd, status!.UntilUtc);
    }

    [TestMethod]
    public void AC1_monday_1200_00_is_not_frozen() =>
        Assert.IsNull(Evaluate(MondayEnd), "周一 12:00:00Z 必须出窗口（终点不含）");

    [TestMethod]
    public void AC1_weekdays_outside_the_window_are_not_frozen()
    {
        Assert.IsNull(Evaluate(Utc(2026, 11, 5, 23, 59, 59)), "周四深夜不在周末窗口里");
        Assert.IsNull(Evaluate(Utc(2026, 11, 4, 12, 0, 0)), "周三白天不在周末窗口里");
        Assert.IsNull(Evaluate(Utc(2026, 11, 10, 8, 0, 0)), "周二白天不在周末窗口里");
    }

    [TestMethod]
    public void AC1_window_length_is_74_hours()
    {
        var status = Evaluate(FridayStart);

        Assert.AreEqual(TimeSpan.FromHours(74), FreezeEvaluator.WeekendWindowLength);
        Assert.AreEqual(
            TimeSpan.FromHours(74),
            status!.UntilUtc!.Value - FridayStart,
            "周五 10:00 → 周一 12:00 = 14 + 24 + 24 + 12 = 74 小时");
    }

    [TestMethod]
    public void AC1_saturday_and_sunday_share_the_same_weekend_window()
    {
        foreach (var at in new[]
                 {
                     Utc(2026, 11, 7, 0, 0, 0),
                     Utc(2026, 11, 7, 23, 59, 59),
                     Utc(2026, 11, 8, 0, 0, 0),
                     Utc(2026, 11, 8, 23, 59, 59),
                 })
        {
            var status = Evaluate(at);
            Assert.IsNotNull(status, $"{at:O} 应在周末窗口内");
            Assert.AreEqual(MondayEnd, status!.UntilUtc, $"{at:O} 的解冻时间都是周一 12:00");
        }
    }

    // ---------- AC2：自定义窗口叠加（半开区间 [start, end)） ----------

    [TestMethod]
    public void AC2_custom_window_is_start_inclusive_and_end_exclusive()
    {
        var start = Utc(2026, 11, 4, 10, 0, 0);
        var end = Utc(2026, 11, 4, 12, 0, 0);

        Assert.IsNull(Evaluate(Utc(2026, 11, 4, 9, 59, 59), true, (start, end)), "start 之前不冻结");

        var atStart = Evaluate(start, true, (start, end));
        Assert.IsNotNull(atStart, "start 含：10:00:00 已在窗口内");
        Assert.AreEqual(end, atStart!.UntilUtc);

        var inside = Evaluate(Utc(2026, 11, 4, 11, 0, 0), true, (start, end));
        Assert.IsNotNull(inside, "窗口中间当然冻结");

        Assert.IsNull(Evaluate(end, true, (start, end)), "end 不含：12:00:00 已出窗口");
    }

    [TestMethod]
    public void AC2_custom_window_alone_freezes_outside_the_weekend()
    {
        // 周三白天本来不冻；只靠自定义窗口冻起来
        var end = Utc(2026, 11, 4, 14, 0, 0);
        var status = Evaluate(Utc(2026, 11, 4, 12, 0, 0), true, (Utc(2026, 11, 4, 11, 0, 0), end));

        Assert.IsNotNull(status, "自定义窗口单独命中也要冻结");
        Assert.AreEqual(end, status!.UntilUtc);
    }

    [TestMethod]
    public void AC2_stacked_windows_take_the_latest_end()
    {
        // 周六：周末窗口拦到周一 12:00；再叠一个拦到周二 00:00 的自定义窗口 → 解冻时间取更晚的
        var laterEnd = Utc(2026, 11, 10, 0, 0, 0);
        var status = Evaluate(Utc(2026, 11, 7, 12, 0, 0), true, (Utc(2026, 11, 7, 0, 0, 0), laterEnd));

        Assert.IsNotNull(status);
        Assert.AreEqual(
            laterEnd,
            status!.UntilUtc,
            "until_utc 取命中窗口里**最晚**的 end：只要还有窗口拦着，就还不是解冻时间");
    }

    [TestMethod]
    public void AC2_stacked_windows_where_the_weekend_ends_later_still_take_the_latest()
    {
        // 反向：自定义窗口比周末窗口早结束 → 仍然取周末窗口的 end
        var earlyEnd = Utc(2026, 11, 7, 18, 0, 0);
        var status = Evaluate(Utc(2026, 11, 7, 12, 0, 0), true, (Utc(2026, 11, 7, 10, 0, 0), earlyEnd));

        Assert.IsNotNull(status);
        Assert.AreEqual(MondayEnd, status!.UntilUtc);
    }

    [TestMethod]
    public void AC2_empty_or_inverted_windows_are_ignored()
    {
        var now = Utc(2026, 11, 4, 12, 0, 0);

        Assert.IsNull(Evaluate(now, weekendFreezeEnabled: false, (now, now)), "零长窗口 [t, t) 什么都不含");
        Assert.IsNull(
            Evaluate(now, weekendFreezeEnabled: false, (Utc(2026, 11, 4, 13, 0, 0), Utc(2026, 11, 4, 11, 0, 0))),
            "end 早于 start 的窗口直接忽略，不当成『从过去一直冻到现在』");
    }

    // ---------- AC6：周末开关 ----------

    [TestMethod]
    public void AC6_weekend_switch_off_disables_only_the_weekend_rule()
    {
        var saturday = Utc(2026, 11, 7, 12, 0, 0);

        Assert.IsNull(Evaluate(saturday, weekendFreezeEnabled: false), "开关关掉时周末不冻结");

        var end = Utc(2026, 11, 7, 20, 0, 0);
        var status = Evaluate(saturday, weekendFreezeEnabled: false, (Utc(2026, 11, 7, 10, 0, 0), end));
        Assert.IsNotNull(status, "关掉周末规则不影响自定义窗口");
        Assert.AreEqual(end, status!.UntilUtc);
    }

    // ---------- AC3：判定只在服务器侧（真 HTTP 的 /api/state） ----------

    [TestMethod]
    public async Task AC3_state_reports_freeze_during_the_weekend_window()
    {
        // 固定时钟落在周六：默认周末冻结 **开**（human 2026-11-03 定），所以不需要任何人去设窗口
        await using var harness = await ServerHarness.StartAsync(configure: builder =>
            builder.Services.AddSingleton<TimeProvider>(new FixedClock(Utc(2026, 11, 7, 12, 0, 0))));
        var admin = await harness.EnrollAdminAsync();

        var state = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));

        Assert.IsNotNull(state.Freeze, "周六的 /api/state 必须带 freeze");
        Assert.IsTrue(state.Freeze!.Active);
        Assert.AreEqual(MondayEnd, state.Freeze.UntilUtc, "客户端只要读 until_utc 就知道最早何时可能解冻");
        Assert.AreEqual(Utc(2026, 11, 7, 12, 0, 0), state.ServerTimeUtc, "服务器时间也要下发（客户端不必信自己的钟）");
    }

    [TestMethod]
    public async Task AC3_state_reports_no_freeze_on_a_weekday()
    {
        await using var harness = await ServerHarness.StartAsync(configure: builder =>
            builder.Services.AddSingleton<TimeProvider>(new FixedClock(Utc(2026, 11, 4, 12, 0, 0))));
        var admin = await harness.EnrollAdminAsync();

        var state = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));

        Assert.IsNull(state.Freeze, "周三白天没窗口 → freeze 必须是 null（不是 active=false 的空壳）");
    }

    [TestMethod]
    public async Task AC3_custom_window_set_by_admin_shows_up_in_state()
    {
        // 周三白天本来不冻；管理员设一个 [11:00, 14:00) 的窗口 → /api/state 必须认它
        var clock = new FixedClock(Utc(2026, 11, 4, 12, 0, 0));
        await using var harness = await ServerHarness.StartAsync(configure: builder =>
            builder.Services.AddSingleton<TimeProvider>(clock));
        var admin = await harness.EnrollAdminAsync();

        var end = Utc(2026, 11, 4, 14, 0, 0);
        var set = await harness.PostJsonAsync(
            "/api/admin/freeze",
            new FreezeWindowsRequest(new[] { new FreezeWindowItem(Utc(2026, 11, 4, 11, 0, 0), end) }),
            admin.Token);
        Assert.AreEqual(System.Net.HttpStatusCode.OK, set.StatusCode);

        var state = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));

        Assert.IsNotNull(state.Freeze, "管理员设的自定义窗口必须被服务器判定采纳");
        Assert.AreEqual(end, state.Freeze!.UntilUtc);
    }

    [TestMethod]
    public async Task AC6_weekend_switch_off_from_admin_settings_unfreezes_the_state()
    {
        // 同一台周六的服务器：把开关关掉 → /api/state 不再报冻结（AC6 的端到端）
        await using var harness = await ServerHarness.StartAsync(configure: builder =>
            builder.Services.AddSingleton<TimeProvider>(new FixedClock(Utc(2026, 11, 7, 12, 0, 0))));
        var admin = await harness.EnrollAdminAsync();

        var frozen = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsNotNull(frozen.Freeze, "前提：周六默认冻结");

        var toggled = await harness.PostJsonAsync(
            "/api/admin/settings",
            new SettingsRequest(UploadsEnabled: null, WeekendFreezeEnabled: false),
            admin.Token);
        Assert.AreEqual(System.Net.HttpStatusCode.OK, toggled.StatusCode);

        var thawed = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsNull(thawed.Freeze, "weekend_freeze_enabled=false 时周末不冻结（AC6）");
    }

    /// <summary>固定时钟：让"周末/窗口"这类时间判定在集成测试里可复现。</summary>
    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedClock(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
