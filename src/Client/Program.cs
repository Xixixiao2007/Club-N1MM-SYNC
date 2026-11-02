using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Ui;

namespace ClubN1MM.Client;

/// <summary>
/// 客户端入口（SPEC §5.1 的两种形态里，本票只做「首次运行」这一条）。
///
/// T3 边界：填地址 + 邀请码 → enroll → 令牌加密落盘 → 报本机版本。
/// 托盘常驻、定时检查、下载与安装属 T4/T5；本入口**不**触碰安装器。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 唯一出处：目录 %LOCALAPPDATA%\ClubN1MM，令牌只以 DPAPI 密文过磁盘
        var store = new ClientSettingsStore(new DpapiTokenProtector());
        var service = EnrollmentService.CreateDefault(store);

        Application.Run(new FirstRunForm(new FirstRunController(service), store));
        return 0;
    }
}
