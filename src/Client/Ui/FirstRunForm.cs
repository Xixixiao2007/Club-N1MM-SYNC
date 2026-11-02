using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Ui;

/// <summary>
/// 首次运行窗口（SPEC §5.2 / 5.7 的最小集）：两个输入框 + 一个提交按钮 + 一行状态。
///
/// 这里刻意只做"能填、能提交、能看结果"，不碰托盘/定时器/更新 —— 那些属 T4/T5。
/// 全部行为都在 <see cref="FirstRunController"/> 里，本类只做赋值与线程切换。
/// </summary>
public sealed class FirstRunForm : Form
{
    private readonly FirstRunController _controller;
    private readonly TextBox _serverUrlBox = new();
    private readonly TextBox _inviteCodeBox = new();
    private readonly Button _submitButton = new();
    private readonly Label _statusLabel = new();

    /// <summary>「管理」入口（T10）。非管理员为 <c>null</c> —— 控件压根没创建（AC2 选"不创建"）。</summary>
    private readonly Button? _adminButton;

    public FirstRunForm(FirstRunController controller, ClientSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(store);

        _controller = controller;

        Text = "Club N1MM 同步 — 首次运行";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 220);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            Padding = new Padding(12),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _serverUrlBox.Dock = DockStyle.Fill;
        _serverUrlBox.PlaceholderText = "http://club.example:8080";

        _inviteCodeBox.Dock = DockStyle.Fill;
        _inviteCodeBox.PlaceholderText = "管理员给的一次性邀请码";

        _submitButton.Text = "加入俱乐部";
        _submitButton.Dock = DockStyle.Left;
        _submitButton.Width = 140;
        _submitButton.Click += OnSubmitClicked;

        // 按钮行：提交按钮 + （仅管理员才有）「管理」入口。用 FlowLayoutPanel 而不是固定单元格，
        // 这样非管理员根本不会多出一格空白 —— 入口不存在时这一行跟原来长得一模一样。
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        actions.Controls.Add(_submitButton);

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.AutoSize = false;
        _statusLabel.Text = "填写服务器地址与邀请码后点击「加入俱乐部」。";

        layout.Controls.Add(MakeLabel("服务器地址"), 0, 0);
        layout.Controls.Add(_serverUrlBox, 1, 0);
        layout.Controls.Add(MakeLabel("邀请码"), 0, 1);
        layout.Controls.Add(_inviteCodeBox, 1, 1);
        layout.Controls.Add(actions, 1, 2);
        layout.Controls.Add(_statusLabel, 0, 3);
        layout.SetColumnSpan(_statusLabel, 2);

        Controls.Add(layout);

        // 续跑：本机已加入过就把地址填好，并说清"再提交会用新邀请码覆盖"
        var existing = store.Load();
        if (existing is not null)
        {
            _serverUrlBox.Text = existing.ServerUrl;
            _statusLabel.Text =
                $"本机已加入（设备 {existing.DeviceId}，角色 {existing.Role}）。" +
                "如需重新加入，请填写新的邀请码后再次提交。";
        }

        // 「管理」入口（T10 / Q26 选 A）。是"有没有"由 AdminPanelPolicy 一处决定，
        // 非管理员这里拿到 null：控件不创建，不是 Visible=false（AC2）。
        _adminButton = AdminEntryPresenter.Attach(
            actions,
            AdminEntry.ForStore(existing, store),
            panel => panel.Show(this));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _serverUrlBox.Dispose();
            _inviteCodeBox.Dispose();
            _submitButton.Dispose();
            _statusLabel.Dispose();
            _adminButton?.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private async void OnSubmitClicked(object? sender, EventArgs e)
    {
        _submitButton.Enabled = false;
        _statusLabel.Text = "正在加入…";
        try
        {
            var result = await _controller.SubmitAsync(_serverUrlBox.Text, _inviteCodeBox.Text);
            _statusLabel.Text = result.Message;
        }
        finally
        {
            _submitButton.Enabled = true;
        }
    }
}
