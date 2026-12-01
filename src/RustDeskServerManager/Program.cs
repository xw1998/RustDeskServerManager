using System.ServiceProcess;
using System.Threading;
using System.Text;
using System.Windows.Forms;

namespace RustDeskServerManager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppPaths.Init();
        BinExtractor.Ensure();

        // 无界面自检：RustDeskServerManager.exe --check-ports
        // 结果写到 logs\portcheck.txt，便于在云主机上用批处理/远程终端排查。
        if (args.Any(a => a.Equals("--check-ports", StringComparison.OrdinalIgnoreCase)))
        {
            var cfg = AppConfig.Load();
            var stats = PortDiagnostics.Check(cfg);
            var report = PortDiagnostics.Report(cfg, stats,
                PortDiagnostics.ExcludedRanges("tcp"), PortDiagnostics.ExcludedRanges("udp"));
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 公网地址 {cfg.PublicHost}{Environment.NewLine}" + report;
            try { File.WriteAllText(Path.Combine(AppPaths.LogDir, "portcheck.txt"), text, Encoding.UTF8); } catch { }
            Environment.ExitCode = stats.All(s => s.Free || s.Mine) ? 0 : 2;   // 被自己的 hbbs/hbbr 占着不算失败
            return;
        }

        if (args.Any(a => a.Equals("--service", StringComparison.OrdinalIgnoreCase)))
        {
            ServiceBase.Run(new RustDeskService());
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "未处理的错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            MessageBox.Show(e.ExceptionObject?.ToString() ?? "未知错误", "未处理的错误", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // 单实例：再双击一次 exe，不该是弹个"请去托盘找"，而应该把已经在跑的那个窗口叫出来
        using var mutex = new Mutex(true, "RustDeskServerManager.SingleInstance", out var created);
        if (!created)
        {
            try
            {
                using var h = EventWaitHandle.OpenExisting("RustDeskServerManager.Activate");
                h.Set();          // 通知第一个实例：有人找你，把窗口亮出来
                return;
            }
            catch
            {
                MessageBox.Show("程序已经在运行，请在系统托盘查看。", "RustDesk 自建服务器",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }

        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, "RustDeskServerManager.Activate");
        Application.Run(new MainForm(activate));
    }
}

/// <summary>以 Windows 服务方式常驻时使用的宿主。</summary>
internal sealed class RustDeskService : ServiceBase
{
    private ServerController? _controller;

    public RustDeskService()
    {
        ServiceName = AppPaths.ServiceName;
        CanStop = true;
        CanShutdown = true;
        AutoLog = true;
    }

    protected override void OnStart(string[] args)
    {
        try
        {
            BinExtractor.Ensure();
            var cfg = AppConfig.Load();
            if (string.IsNullOrWhiteSpace(cfg.PublicHost))
                cfg.PublicHost = "127.0.0.1";
            _controller = new ServerController();
            _controller.LogReceived += (src, line) =>
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppPaths.LogDir, $"service-{DateTime.Now:yyyyMMdd}.log"),
                        $"[{DateTime.Now:HH:mm:ss}] {src} {line}{Environment.NewLine}");
                }
                catch { }
            };
            _controller.Start(cfg);
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppPaths.LogDir, "service-error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 启动失败: {ex}{Environment.NewLine}");
            }
            catch { }
            throw;
        }
    }

    protected override void OnStop()
    {
        try { _controller?.Stop(); }
        finally { _controller?.Dispose(); _controller = null; }
    }

    protected override void OnShutdown() => OnStop();
}
