using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Ui;
using ClubN1MM.Client.Update;

namespace ClubN1MM.Client;

/// <summary>
/// 客户端入口。
///
/// 两条路，判据只有 <c>--check</c> 一个（T12 AC5）：
/// <list type="bullet">
///   <item><c>ClubN1MM.Client.exe --check</c>：跑一次更新周期 → 结局打 stdout → 以退出码收场。
///         这条路**不初始化 WinForms、不建窗体**（AC3），所以计划任务/脚本可以安全地驱动它。</item>
///   <item>其余情况：与 T3 完全一致 —— 首次运行窗体。<b>这里不检查更新</b>：
///         「启动时检查」依赖 D8 未决的"托盘 vs 计划任务"，属下一票。</item>
/// </list>
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // AC5：命令行分支排在 WinForms 初始化之前 —— 命中 --check 时连 SetHighDpiMode 都不执行，
        // 于是"不弹任何窗体"是结构性的，而不是靠每个分支自觉。
        if (UpdateCheckRunner.IsRequested(args))
        {
            return UpdateCheckRunner
                .RunAsync(UpdateCycle.CreateDefault(), Console.Out)
                .GetAwaiter()
                .GetResult();
        }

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
