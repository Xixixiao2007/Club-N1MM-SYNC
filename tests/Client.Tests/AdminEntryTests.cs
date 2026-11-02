using ClubN1MM.Client.Admin;
using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Ui;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T10 —— 主窗体「管理」入口的 5 条 AC。
///
/// 这里**不**模拟鼠标：WinForms 真点击需要消息循环与显示中的窗口，本机测试宿主是
/// in-process 反射 runner（无 UI 宿主，见 .scratch/issues/I1-test-host-recursion.md）。
/// 所以分两层证明：
/// <list type="number">
///   <item>控件层：入口存在/不存在、文案、数量 —— 直接数控件树（真控件，不是 mock）；</item>
///   <item>行为层：点击处理器所执行的**同一个方法** <see cref="AdminEntryPresenter.Open"/>
///         被调时的可观测结果，外加 <c>PerformClick()</c> 走一遍按钮自身的事件绑定。</item>
/// </list>
/// 真窗口的"人眼看到的像素"仍需人工过一次，已在证据里写明未自动化。
/// </summary>
[TestClass]
public sealed class AdminEntryTests
{
    private const string SampleToken = "tok_Q8wEr7Ty6Ui5Op4As3Df2Gh1Jk0Lz";

    private static readonly Guid SampleDeviceId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private string _tempRoot = null!;

    [TestInitialize]
    public void CreateTempRoot()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClubN1MM-T10-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TestCleanup]
    public void RemoveTempRoot()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // 清理失败不影响测试结论
        }
    }

    // ---------- AC1：有且仅有一个「管理」入口 ----------

    [TestMethod]
    public void AC1_admin_device_gets_exactly_one_entry_whose_text_contains_admin()
    {
        using var host = new Panel();

        var button = AdminEntryPresenter.Attach(host, NewEntry(DeviceRole.Admin), _ => { });

        Assert.IsNotNull(button, "管理员必须拿到入口控件");
        Assert.IsTrue(button!.Text.Contains("管理", StringComparison.Ordinal), $"入口文案要含「管理」，实际是：{button.Text}");

        var entries = AdminTextButtons(host);
        Assert.AreEqual(1, entries.Count, "主窗体上「管理」入口必须有且仅有一个");
        Assert.AreSame(button, entries[0], "那一个就是我们挂上去的那个按钮");
    }

    [TestMethod]
    public void AC1_real_main_form_shows_one_entry_for_admin()
    {
        var store = NewStore();
        store.Save(NewSettings(DeviceRole.Admin), SampleToken);

        using var form = NewMainForm(store);

        var entries = AdminTextButtons(form);
        Assert.AreEqual(1, entries.Count, "主窗体（FirstRunForm）上「管理」入口必须有且仅有一个");
        Assert.AreEqual(AdminEntryPresenter.AdminEntryButtonName, entries[0].Name, "入口控件要有稳定 Name，便于 UI 自动化与人工核查");
    }

    // ---------- AC2：非管理员看不到（本票选"控件不创建"） ----------

    [TestMethod]
    public void AC2_member_device_gets_no_entry_control_at_all()
    {
        using var host = new Panel();

        var button = AdminEntryPresenter.Attach(host, NewEntry(DeviceRole.Member), _ => Assert.Fail("成员设备不该打开管理面板"));

        Assert.IsNull(button, "非管理员拿不到入口控件");
        Assert.AreEqual(0, host.Controls.Count, "本票选的是「控件不创建」：容器里必须一个控件都没有（不是 Visible=false）");
        Assert.AreEqual(0, Descendants(host).Count, "整棵控件树都是空的");
    }

    [TestMethod]
    public void AC2_unenrolled_device_gets_no_entry_control_at_all()
    {
        using var host = new Panel();

        var button = AdminEntryPresenter.Attach(
            host,
            new AdminEntry(null, () => SampleToken),
            _ => Assert.Fail("未加入的设备不该打开管理面板"));

        Assert.IsNull(button);
        Assert.AreEqual(0, host.Controls.Count, "本机还没加入时同样不创建控件");
    }

    [TestMethod]
    public void AC2_real_main_form_hides_the_entry_for_member()
    {
        var store = NewStore();
        store.Save(NewSettings(DeviceRole.Member), SampleToken);

        using var form = NewMainForm(store);

        Assert.AreEqual(0, AdminTextButtons(form).Count, "成员设备的主窗体上不该有任何「管理」入口");
        Assert.IsNull(FindByName(form, AdminEntryPresenter.AdminEntryButtonName), "连控件都不存在（选的是「不创建」而非 Visible=false）");
    }

    [TestMethod]
    public void AC2_non_admin_entry_never_asks_for_the_device_token()
    {
        var tokenRequested = false;
        var entry = new AdminEntry(NewSettings(DeviceRole.Member), () =>
        {
            tokenRequested = true;
            return SampleToken;
        });

        Assert.IsFalse(entry.IsVisible);
        Assert.IsNull(entry.CreatePanel());
        Assert.IsFalse(tokenRequested, "非管理员连 DPAPI 解令牌这一步都不该发生");
    }

    // ---------- AC3：点击 → 打开 AdminForm（仅当 TryCreate 非 null） ----------

    [TestMethod]
    public void AC3_admin_click_opens_an_admin_form()
    {
        AdminForm? shown = null;

        var panel = AdminEntryPresenter.Open(NewEntry(DeviceRole.Admin), form => shown = form);

        try
        {
            Assert.IsNotNull(panel, "管理员点击后必须拿到面板");
            Assert.IsInstanceOfType<AdminForm>(panel);
            Assert.AreSame(panel, shown, "拿到的面板必须原样交给显示动作（中间不重建）");
        }
        finally
        {
            panel?.Dispose();
        }
    }

    [TestMethod]
    public void AC3_member_click_opens_nothing_and_does_not_throw()
    {
        var opened = false;

        var panel = AdminEntryPresenter.Open(NewEntry(DeviceRole.Member), _ => opened = true);

        Assert.IsNull(panel);
        Assert.IsFalse(opened, "TryCreate 返回 null 时不允许打开任何窗口");
    }

    [TestMethod]
    public void AC3_real_button_click_opens_the_admin_form()
    {
        using var host = new Panel();
        AdminForm? shown = null;

        var button = AdminEntryPresenter.Attach(host, NewEntry(DeviceRole.Admin), form => shown = form);

        Assert.IsNotNull(button);
        button!.PerformClick();

        try
        {
            Assert.IsNotNull(shown, "按钮的 Click 绑定必须真的把面板交出去");
            Assert.IsInstanceOfType<AdminForm>(shown);
        }
        finally
        {
            shown?.Dispose();
        }
    }

    [TestMethod]
    public void AC3_admin_without_a_device_token_opens_nothing()
    {
        var opened = false;
        var entry = new AdminEntry(NewSettings(DeviceRole.Admin), () => null);

        var panel = AdminEntryPresenter.Open(entry, _ => opened = true);

        Assert.IsNull(panel, "没有令牌（解不开/未保存）时 TryCreate 返回 null，入口点不开");
        Assert.IsFalse(opened);
    }

    // ---------- AC4：判据只在 AdminPanelPolicy 一处 ----------

    [TestMethod]
    public void AC4_visibility_agrees_with_AdminPanelPolicy_for_every_role()
    {
        foreach (var role in Enum.GetValues<DeviceRole>())
        {
            var settings = NewSettings(role);
            var entry = new AdminEntry(settings, () => SampleToken);

            Assert.AreEqual(
                AdminPanelPolicy.ShouldShow(settings),
                entry.IsVisible,
                $"role={role}：入口可见性必须等于 AdminPanelPolicy 的结论");
            Assert.AreEqual(
                AdminPanelPolicy.ShouldShow(role),
                entry.IsVisible,
                $"role={role}：入口可见性必须等于 AdminPanelPolicy 的结论");
        }
    }

    [TestMethod]
    public void AC4_visibility_follows_policy_while_constructability_follows_the_launcher()
    {
        // 地址写坏：这是"配置要修"，不是"该显示面板" —— 可见性仍只由策略决定，
        // 点开由 launcher 的校验决定（TryCreate 返回 null 即不打开）。
        var broken = NewSettings(DeviceRole.Admin) with { ServerUrl = string.Empty };
        var opened = false;

        var panel = AdminEntryPresenter.Open(new AdminEntry(broken, () => SampleToken), _ => opened = true);

        Assert.IsNull(panel);
        Assert.IsFalse(opened);
    }

    [TestMethod]
    public void AC4_ui_layer_source_never_names_the_role_enum()
    {
        // 结构证据：做不到"复制一份权限判断"，因为 UI 层的**代码**里连角色类型都不出现。
        // 注释不算代码（本项目注释里正大光明写着"连 DeviceRole 都写不出来"），所以先剥注释再判。
        var uiDirectory = FindUiSourceDirectory();
        var offending = Directory
            .GetFiles(uiDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => CodeLinesOf(path).Any(line => line.Contains("DeviceRole", StringComparison.Ordinal)))
            .Select(path => Path.GetFileName(path))
            .ToList();

        Assert.AreEqual(
            0,
            offending.Count,
            "src/Client/Ui 的代码里不得出现 DeviceRole（判据只能来自 AdminPanelPolicy）：" + string.Join(", ", offending));
    }

    // ---------- 辅助 ----------

    private ClientSettingsStore NewStore()
        => new(new DpapiTokenProtector(), Path.Combine(_tempRoot, "ClubN1MM"));

    private static ClientSettings NewSettings(DeviceRole role) => new()
    {
        ServerUrl = "http://club.example:8080",
        DeviceId = SampleDeviceId,
        Role = role,
        CanUpload = role == DeviceRole.Admin,
    };

    private static AdminEntry NewEntry(DeviceRole role) => new(NewSettings(role), () => SampleToken);

    private static FirstRunForm NewMainForm(ClientSettingsStore store)
    {
        var controller = new FirstRunController(EnrollmentService.CreateDefault(store));
        return new FirstRunForm(controller, store);
    }

    /// <summary>取出一个 .cs 文件里"算代码"的行：剥掉 <c>///</c> 与 <c>//</c> 注释行。</summary>
    private static IEnumerable<string> CodeLinesOf(string path)
        => File.ReadAllLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Where(line => !line.StartsWith("//", StringComparison.Ordinal))
            .Where(line => !line.StartsWith("*", StringComparison.Ordinal))
            .Where(line => !line.StartsWith("/*", StringComparison.Ordinal));

    private static List<Control> Descendants(Control root)
    {
        var all = new List<Control>();

        void Walk(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                all.Add(child);
                Walk(child);
            }
        }

        Walk(root);
        return all;
    }

    private static List<Button> AdminTextButtons(Control root)
        => Descendants(root)
            .OfType<Button>()
            .Where(button => (button.Text ?? string.Empty).Contains("管理", StringComparison.Ordinal))
            .ToList();

    private static Control? FindByName(Control root, string name)
        => Descendants(root).FirstOrDefault(control => string.Equals(control.Name, name, StringComparison.Ordinal));

    /// <summary>从测试输出目录往上找出 <c>src/Client/Ui</c>（本仓库固定布局）。</summary>
    private static string FindUiSourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && directory is not null; i++)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Client", "Ui");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        Assert.Fail($"找不到 src/Client/Ui（起点 {AppContext.BaseDirectory}）—— AC4 的结构检查无法执行");
        return string.Empty;
    }
}
