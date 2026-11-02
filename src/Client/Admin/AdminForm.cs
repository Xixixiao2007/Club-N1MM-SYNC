using ClubN1MM.Client.Api;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Admin;

/// <summary>
/// 管理面板（T7 AC1–AC6 的客户端落地）。一个窗口、五个页签：
/// 包（上传/发布/撤回/切推荐版）、设备（列表/撤销）、邀请码（role + can_upload）、
/// 设置（周末冻结开关 + 冻结窗口）、审计（每一动的落库结果）。
///
/// 设计边界：
/// <list type="bullet">
///   <item>本类**不判权限**，只调 <see cref="AdminApiClient"/>；所有判定在服务端（D3）。</item>
///   <item>构造时守一道门（非管理员抛异常），配合 <see cref="AdminPanelLauncher"/> 保证"面板不可见"（AC7）。</item>
///   <item>每个动作完成后立刻重新拉取对应列表，界面显示的是服务端的事实，不是点按钮后的本地猜测。</item>
/// </list>
/// </summary>
public sealed class AdminForm : Form
{
    private readonly AdminApiClient _client;
    private readonly Guid _viewerDeviceId;

    private readonly Label _statusLabel = new();

    // 包页
    private readonly ComboBox _kindBox = new();
    private readonly TextBox _versionBox = new();
    private readonly TextBox _filePathBox = new();
    private readonly ListView _packagesView = NewListView(
        ("类型", 80), ("版本", 140), ("状态", 90), ("文件名", 160), ("上传时间", 140));

    // 设备页
    private readonly ListView _devicesView = NewListView(
        ("机器名", 160), ("角色", 80), ("可上传", 70), ("加入时间", 140), ("状态", 110));

    // 邀请码页
    private readonly ComboBox _roleBox = new();
    private readonly CheckBox _canUploadBox = new() { Text = "允许该设备上传包（can_upload）", AutoSize = true };
    private readonly NumericUpDown _ttlBox = new() { Minimum = 1, Maximum = 60 * 24 * 30, Value = 60, Width = 80 };
    private readonly TextBox _inviteCodeBox = new() { ReadOnly = true, Dock = DockStyle.Fill, Multiline = true };

    // 设置页
    private readonly CheckBox _weekendBox = new() { Text = "全球周末自动冻结（D13：UTC 周五 10:00 → 周一 12:00）", AutoSize = true };
    private readonly DateTimePicker _freezeStart = NewDateTimePicker();
    private readonly DateTimePicker _freezeEnd = NewDateTimePicker();
    private readonly ListView _freezeView = NewListView(("开始（本机时间）", 170), ("结束（本机时间）", 170));
    private List<AdminFreezeWindow> _freezeWindows = new();

    // 审计页
    private readonly ListView _auditView = NewListView(
        ("时间（本机）", 150), ("动作", 140), ("设备", 90), ("内容", 400));

    public AdminForm(AdminApiClient client, DeviceRole viewerRole, Guid viewerDeviceId = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        // AC7 的客户端半边：非管理员根本构造不出这个窗口（服务端那半边另有 403 保障）
        if (!AdminPanelPolicy.ShouldShow(viewerRole))
        {
            throw new InvalidOperationException("非管理员设备不得构造管理面板（T7 AC7）");
        }

        _client = client;
        _viewerDeviceId = viewerDeviceId;

        Text = "Club N1MM 同步 — 管理";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(760, 480);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildPackagesPage());
        tabs.TabPages.Add(BuildDevicesPage());
        tabs.TabPages.Add(BuildInvitesPage());
        tabs.TabPages.Add(BuildSettingsPage());
        tabs.TabPages.Add(BuildAuditPage());

        _statusLabel.Dock = DockStyle.Bottom;
        _statusLabel.Height = 28;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusLabel.Text = "正在加载管理数据…";

        Controls.Add(tabs);
        Controls.Add(_statusLabel);

        Shown += async (_, _) => await RefreshAllAsync();
    }

    // ---------- 页签构造 ----------

    private TabPage BuildPackagesPage()
    {
        _kindBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _kindBox.Width = 110;
        _kindBox.Items.AddRange(new object[] { "program", "data", "config" });
        _kindBox.SelectedIndex = 0;

        _versionBox.Width = 140;
        _versionBox.PlaceholderText = "版本号，如 1.0.11469";

        _filePathBox.Width = 320;
        _filePathBox.PlaceholderText = "要上传的文件";

        var toolbar = NewToolbar(
            NewLabel("类型"), _kindBox,
            NewLabel("版本"), _versionBox,
            NewLabel("文件"), _filePathBox,
            NewButton("浏览…", OnBrowseFileClicked),
            NewButton("上传", OnUploadClicked),
            NewButton("发布", OnPublishClicked),
            NewButton("撤回", OnArchiveClicked),
            NewButton("设为推荐版", OnPinClicked),
            NewButton("刷新", async (_, _) => await RefreshPackagesAsync()));

        return NewPage("包管理", toolbar, _packagesView);
    }

    private TabPage BuildDevicesPage()
    {
        var toolbar = NewToolbar(
            NewButton("刷新", async (_, _) => await RefreshDevicesAsync()),
            NewButton("撤销所选设备", OnRevokeDeviceClicked));

        return NewPage("设备", toolbar, _devicesView);
    }

    private TabPage BuildInvitesPage()
    {
        _roleBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _roleBox.Width = 150;
        _roleBox.Items.AddRange(new object[] { "member（成员）", "admin（管理员）" });
        _roleBox.SelectedIndex = 0;

        var toolbar = NewToolbar(
            NewLabel("角色"), _roleBox,
            _canUploadBox,
            NewLabel("有效期（分钟）"), _ttlBox,
            NewButton("生成邀请码", OnCreateInviteClicked));

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var hint = NewLabel("邀请码只显示这一次，且只能用一次（D11）。把它交给那台机器的人在首次运行里输入。");
        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(hint, 0, 1);
        layout.Controls.Add(_inviteCodeBox, 0, 2);

        var page = new TabPage("邀请码") { Padding = new Padding(8) };
        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildSettingsPage()
    {
        var weekendRow = NewToolbar(
            NewButton("保存周末开关", OnSaveWeekendClicked),
            _weekendBox);

        _freezeStart.Value = DateTime.Today;
        _freezeEnd.Value = DateTime.Today.AddDays(1);

        var freezeRow = NewToolbar(
            NewLabel("开始"), _freezeStart,
            NewLabel("结束"), _freezeEnd,
            NewButton("添加窗口（整体提交）", OnAddFreezeWindowClicked),
            NewButton("清空全部窗口", OnClearFreezeClicked),
            NewButton("刷新", async (_, _) => await RefreshSettingsAsync()));

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(weekendRow, 0, 0);
        layout.Controls.Add(freezeRow, 0, 1);
        layout.Controls.Add(
            NewLabel("时间按本机时区填写，提交时换算成 UTC（客户端不自行判定冻结，D13）；判定本身属 T6。"),
            0, 2);
        layout.Controls.Add(_freezeView, 0, 3);

        var page = new TabPage("设置") { Padding = new Padding(8) };
        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildAuditPage()
    {
        var toolbar = NewToolbar(
            NewButton("刷新", async (_, _) => await RefreshAuditAsync()),
            NewLabel("每完成一个管理动作，服务端都会落一条审计（上传/发布/撤回/切推荐版/发邀请码/撤设备/改冻结）。"));

        return NewPage("审计", toolbar, _auditView);
    }

    // ---------- 包 ----------

    private void OnBrowseFileClicked(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog { Title = "选择要上传的包" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _filePathBox.Text = dialog.FileName;
        }
    }

    private async void OnUploadClicked(object? sender, EventArgs e)
    {
        try
        {
            var version = _versionBox.Text.Trim();
            if (version.Length == 0)
            {
                SetStatus("先填版本号（程序的 FileVersion / 数据的日期标识 / 配置的批次名）");
                return;
            }

            var path = _filePathBox.Text.Trim();
            if (!File.Exists(path))
            {
                SetStatus("先选一个存在的文件");
                return;
            }

            SetStatus("正在上传…");
            var result = await _client.UploadPackageAsync(SelectedKind(), version, path);
            SetStatus($"已上传：{result.Id}（sha256 {ShortSha(result.Sha256)}）");
            await RefreshPackagesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void OnPublishClicked(object? sender, EventArgs e) => await ChangeSelectedStateAsync(publish: true);

    private async void OnArchiveClicked(object? sender, EventArgs e) => await ChangeSelectedStateAsync(publish: false);

    private async Task ChangeSelectedStateAsync(bool publish)
    {
        try
        {
            if (SelectedPackage() is not { } package)
            {
                SetStatus("先在列表里选一个包");
                return;
            }

            var result = publish
                ? await _client.PublishAsync(package.Id)
                : await _client.ArchiveAsync(package.Id);

            SetStatus($"{package.Version} → {result.State}");
            await RefreshPackagesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void OnPinClicked(object? sender, EventArgs e)
    {
        try
        {
            if (SelectedPackage() is not { } package)
            {
                SetStatus("先在列表里选一个包");
                return;
            }

            if (package.Kind == PackageKind.Config)
            {
                SetStatus("配置包没有单一推荐指针，由客户端自选（D6）");
                return;
            }

            var result = await _client.PinAsync(package.Kind, package.Id);
            SetStatus($"已把 {result.Kind} 的推荐版指向 {result.Version}（{result.PackageId}）");
            await RefreshPackagesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    // ---------- 设备 ----------

    private async void OnRevokeDeviceClicked(object? sender, EventArgs e)
    {
        try
        {
            if (_devicesView.SelectedItems.Count == 0 || _devicesView.SelectedItems[0].Tag is not AdminDevice device)
            {
                SetStatus("先在列表里选一台设备");
                return;
            }

            if (device.RevokedAt is not null)
            {
                SetStatus($"{device.Name} 已经处于撤销状态");
                return;
            }

            var warning = device.Id == _viewerDeviceId
                ? $"你正在撤销**本机**（{device.Name}）。撤销后本机令牌立即失效，管理面板随即不可用，需要新的邀请码才能重新加入。确定继续？"
                : $"撤销 {device.Name}？该机令牌立即失效（再请求一律 401），需要新的邀请码才能重新加入。";

            if (MessageBox.Show(this, warning, "确认撤销", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            {
                return;
            }

            var result = await _client.RevokeDeviceAsync(device.Id);
            SetStatus(result.AlreadyRevoked ? $"{device.Name} 此前已撤销" : $"已撤销 {device.Name}");
            await RefreshDevicesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    // ---------- 邀请码 ----------

    private async void OnCreateInviteClicked(object? sender, EventArgs e)
    {
        try
        {
            var role = _roleBox.SelectedIndex == 1 ? DeviceRole.Admin : DeviceRole.Member;
            var invite = await _client.CreateInviteAsync(role, _canUploadBox.Checked, (int)_ttlBox.Value);
            _inviteCodeBox.Text = invite.Code;
            SetStatus($"已生成邀请码（{role}，can_upload={_canUploadBox.Checked}），" +
                      $"有效期至 {invite.ExpiresAt.ToLocalTime():yyyy-MM-dd HH:mm}");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    // ---------- 设置 / 冻结 ----------

    private async void OnSaveWeekendClicked(object? sender, EventArgs e)
    {
        try
        {
            var result = await _client.UpdateSettingsAsync(uploadsEnabled: null, weekendFreezeEnabled: _weekendBox.Checked);
            SetStatus($"已保存：周末冻结 = {result.WeekendFreezeEnabled}，上传通道 = {result.UploadsEnabled}");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void OnAddFreezeWindowClicked(object? sender, EventArgs e)
    {
        try
        {
            // DateTimePicker 的值是本机时间（Kind=Unspecified）；DateTimeOffset 构造按本机时区解释，再以 UTC 发出（D13）
            var window = new AdminFreezeWindow(
                new DateTimeOffset(_freezeStart.Value),
                new DateTimeOffset(_freezeEnd.Value));

            if (window.EndUtc <= window.StartUtc)
            {
                SetStatus("结束时间必须晚于开始时间");
                return;
            }

            var merged = _freezeWindows.ToList();
            merged.Add(window);
            merged.Sort((left, right) => left.StartUtc.CompareTo(right.StartUtc));

            var result = await _client.SetFreezeAsync(merged);
            _freezeWindows = result.Windows.ToList();
            RenderFreezeWindows();
            SetStatus($"已提交 {_freezeWindows.Count} 个冻结窗口");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void OnClearFreezeClicked(object? sender, EventArgs e)
    {
        try
        {
            var result = await _client.SetFreezeAsync(Array.Empty<AdminFreezeWindow>());
            _freezeWindows = result.Windows.ToList();
            RenderFreezeWindows();
            SetStatus("已清空冻结窗口");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    // ---------- 刷新 ----------

    private async Task RefreshAllAsync()
    {
        var packagesOk = await RefreshPackagesAsync();
        var devicesOk = await RefreshDevicesAsync();
        var settingsOk = await RefreshSettingsAsync();
        var auditOk = await RefreshAuditAsync();

        // 任一页拉失败就保留错误提示（不要用"已连接"盖掉刚刚弹出的错误）
        if (packagesOk && devicesOk && settingsOk && auditOk)
        {
            SetStatus("已连接。所有管理动作由服务端判权（D3）；每个动作完成后会在这里显示服务端返回的结果。");
        }
    }

    private async Task<bool> RefreshPackagesAsync()
    {
        try
        {
            var packages = await _client.ListPackagesAsync();
            _packagesView.BeginUpdate();
            _packagesView.Items.Clear();
            foreach (var package in packages)
            {
                var item = new ListViewItem(package.Kind.ToString()) { Tag = package };
                item.SubItems.Add(package.Version);
                item.SubItems.Add(package.State.ToString());
                item.SubItems.Add(package.Filename);
                item.SubItems.Add(package.UploadedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                _packagesView.Items.Add(item);
            }

            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return false;
        }
        finally
        {
            _packagesView.EndUpdate();
        }
    }

    private async Task<bool> RefreshDevicesAsync()
    {
        try
        {
            var devices = await _client.ListDevicesAsync();
            _devicesView.BeginUpdate();
            _devicesView.Items.Clear();
            foreach (var device in devices)
            {
                var item = new ListViewItem(device.Name) { Tag = device };
                item.SubItems.Add(device.Role.ToString());
                item.SubItems.Add(device.CanUpload ? "是" : "否");
                item.SubItems.Add(device.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                item.SubItems.Add(device.RevokedAt is { } revokedAt
                    ? "已撤销 " + revokedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                    : "有效");
                _devicesView.Items.Add(item);
            }

            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return false;
        }
        finally
        {
            _devicesView.EndUpdate();
        }
    }

    private async Task<bool> RefreshSettingsAsync()
    {
        try
        {
            var settings = await _client.GetSettingsAsync();
            _weekendBox.Checked = settings.WeekendFreezeEnabled;

            var freeze = await _client.GetFreezeAsync();
            _freezeWindows = freeze.Windows.ToList();
            RenderFreezeWindows();
            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return false;
        }
    }

    private async Task<bool> RefreshAuditAsync()
    {
        try
        {
            var events = await _client.ListAuditAsync(200);
            _auditView.BeginUpdate();
            _auditView.Items.Clear();
            foreach (var item in events)
            {
                var row = new ListViewItem(item.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                row.SubItems.Add(item.Action);
                row.SubItems.Add(item.DeviceId?.ToString("N")[..8] ?? "—");
                row.SubItems.Add(item.Payload);
                _auditView.Items.Add(row);
            }

            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return false;
        }
        finally
        {
            _auditView.EndUpdate();
        }
    }

    private void RenderFreezeWindows()
    {
        _freezeView.BeginUpdate();
        _freezeView.Items.Clear();
        foreach (var window in _freezeWindows)
        {
            var item = new ListViewItem(window.StartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            item.SubItems.Add(window.EndUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            _freezeView.Items.Add(item);
        }

        _freezeView.EndUpdate();
    }

    // ---------- 小工具 ----------

    private PackageKind SelectedKind() => _kindBox.SelectedIndex switch
    {
        1 => PackageKind.Data,
        2 => PackageKind.Config,
        _ => PackageKind.Program,
    };

    private AdminPackage? SelectedPackage() =>
        _packagesView.SelectedItems.Count == 0 ? null : _packagesView.SelectedItems[0].Tag as AdminPackage;

    private static string ShortSha(string sha256) => sha256.Length <= 12 ? sha256 : sha256[..12] + "…";

    private void SetStatus(string text) => _statusLabel.Text = text;

    private void ShowError(Exception ex)
    {
        // 403 要能一眼看出是权限问题（服务端判权），而不是"客户端坏了"
        var message = ex is ApiException api
            ? api.StatusCode == System.Net.HttpStatusCode.Forbidden
                ? "服务端拒绝了这次操作（403：该设备不是管理员，D3）"
                : api.Message
            : ex.Message;

        SetStatus(message);
        MessageBox.Show(this, message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static TabPage NewPage(string title, Control toolbar, Control content)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(content, 0, 1);

        var page = new TabPage(title) { Padding = new Padding(8) };
        page.Controls.Add(layout);
        return page;
    }

    private static FlowLayoutPanel NewToolbar(params Control[] controls)
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = true,
            AutoScroll = true,
            Padding = new Padding(2),
        };
        toolbar.Controls.AddRange(controls);
        return toolbar;
    }

    private static Label NewLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(6, 10, 2, 4),
    };

    private static Button NewButton(string text, EventHandler onClick)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(4) };
        button.Click += onClick;
        return button;
    }

    private static ListView NewListView(params (string Text, int Width)[] columns)
    {
        var view = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            Dock = DockStyle.Fill,
            HideSelection = false,
        };

        foreach (var (text, width) in columns)
        {
            view.Columns.Add(text, width);
        }

        return view;
    }

    private static DateTimePicker NewDateTimePicker() => new()
    {
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "yyyy-MM-dd HH:mm",
        ShowUpDown = true,
        Width = 140,
        Margin = new Padding(4),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _client.Dispose();
        }

        base.Dispose(disposing);
    }
}
