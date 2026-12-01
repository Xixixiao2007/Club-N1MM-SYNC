using ClubN1MM.Client.Config;
using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Ui;
using ClubN1MM.Client.Update;

namespace ClubN1MM.Client;

/// <summary>
/// 客户端入口。
///
/// 四条命令行路（判据都是精确匹配的开关），与一条 UI 路：
/// <list type="bullet">
///   <item><c>ClubN1MM.Client.exe --check</c>：跑一次更新周期 → 结局打 stdout → 以退出码收场（T12 AC5）。</item>
///   <item><c>ClubN1MM.Client.exe --register-task</c>：注册（或覆盖）那条驱动 <c>--check</c> 的计划任务（T13 AC4）。</item>
///   <item><c>ClubN1MM.Client.exe --unregister-task</c>：移除它（T13 AC4）。</item>
///   <item><c>ClubN1MM.Client.exe --export-shared &lt;out.ini&gt;</c>：把本机 ini 导出成一份**干净**的共享层
///         （剥离个人层与凭据）→ <c>KEPT=n STRIPPED=m</c> + 结局 → 以退出码收场（C13 AC7）。</item>
///   <item>其余情况：与 T3 完全一致 —— 首次运行窗体。</item>
/// </list>
///
/// 四条命令行分支都排在 <c>Application.SetHighDpiMode</c> 之前：它们**不初始化 WinForms、不建窗体**，
/// 所以计划任务/脚本可以安全地驱动它们（"不弹窗"是结构性的，而不是靠每个分支自觉）。
/// 「启动时检查 + 定时检查」由计划任务的两个触发器提供（D8 拍板：计划任务，不做常驻托盘）——
/// 这里没有托盘、没有常驻定时器。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 命令行分支必须排在 WinForms 初始化之前（见类注释）。
        if (UpdateCheckRunner.IsRequested(args))
        {
            // T15 AC3：结局同时落一份有界日志（%LOCALAPPDATA%\ClubN1MM\update-check.log）。
            // 只多这一个命名实参：分支顺序、退出码语义、stdout 形状都不动。
            return UpdateCheckRunner
                .RunAsync(UpdateCycle.CreateDefault(), Console.Out, log: UpdateCheckLog.CreateDefault())
                .GetAwaiter()
                .GetResult();
        }

        if (ScheduledTaskCommandRunner.IsRequested(args))
        {
            // 生产装配：真 schtasks + 当前 exe + 当前登录用户（DPAPI 令牌只在这个身份下能解开）。
            return ScheduledTaskCommandRunner
                .RunAsync(
                    args,
                    ScheduledTaskRegistrar.CreateDefault(),
                    ScheduledTaskDefinition.CreateDefault(),
                    Console.Out)
                .GetAwaiter()
                .GetResult();
        }

        if (SharedLayerExportRunner.IsRequested(args))
        {
            // C13 AC7：管理员产出一份**干净**的共享层（剥离个人层与凭据）。
            // 只读本机 ini、只新建输出文件 —— 不碰本机 ini，所以不需要"N1MM 未运行"的闸（那是合成器的纪律）。
            return SharedLayerExportRunner.Run(
                args,
                new N1mmUserDirectoryLocator(),
                PhysicalConfigFileSystem.Instance,
                Console.Out);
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
