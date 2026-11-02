using ClubN1MM.Client.Admin;

namespace ClubN1MM.Client.Ui;

/// <summary>
/// 把「管理」入口挂到某个容器上的装配件（T10）。
///
/// 两个 AC 的落地处：
/// <list type="bullet">
///   <item><b>AC2 选"控件不创建"</b>：非管理员时 <see cref="Attach"/> 直接返回 <c>null</c>，
///         **一个控件都不 new** —— 不是 <c>Visible=false</c>，所以连 Tab 键遍历、屏幕阅读器、
///         父容器布局都看不到它。测试断言容器控件数为 0。</item>
///   <item><b>AC3</b>：点击只走 <see cref="Open"/>，而 <see cref="Open"/> 只在
///         <see cref="AdminEntry.CreatePanel"/> 给出非 <c>null</c> 时才把窗口交出去。</item>
/// </list>
/// 判断留给 <see cref="AdminEntry"/>，判断的判断留给 T7 的 launcher —— 这里只有控件与事件。
/// </summary>
public static class AdminEntryPresenter
{
    /// <summary>入口控件的 <c>Name</c>（测试与 UI 自动化按名字找它）。</summary>
    public const string AdminEntryButtonName = "AdminEntryButton";

    /// <summary>
    /// 在 <paramref name="host"/> 上挂「管理」按钮。
    /// 非管理员返回 <c>null</c> 且不向 <paramref name="host"/> 添加任何控件。
    /// </summary>
    /// <param name="host">承载入口的容器（主窗体里是按钮行；测试里可以是任意容器）。</param>
    /// <param name="entry">判据持有者。</param>
    /// <param name="show">真正把窗口显示出来的动作（主窗体传 <c>panel =&gt; panel.Show(this)</c>）。</param>
    public static Button? Attach(Control host, AdminEntry entry, Action<AdminForm> show)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(show);

        if (!entry.IsVisible)
        {
            return null;
        }

        var button = new Button
        {
            Name = AdminEntryButtonName,
            Text = AdminEntry.EntryText,
            AutoSize = false,
            Width = 140,
            Height = 30,
            Margin = new Padding(8, 0, 0, 0),
        };

        button.Click += (_, _) => Open(entry, show);

        host.Controls.Add(button);
        return button;
    }

    /// <summary>
    /// 入口被点击时的**全部**行为：能拿到面板就交出去，拿不到就什么也不做（不弹框、不报错）。
    /// </summary>
    /// <returns>实际打开的面板；没打开时 <c>null</c>。</returns>
    public static AdminForm? Open(AdminEntry entry, Action<AdminForm> show)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(show);

        var panel = entry.CreatePanel();
        if (panel is null)
        {
            return null;
        }

        show(panel);
        return panel;
    }
}
