using System.ServiceProcess;
using System.Windows.Forms;

namespace RustDeskServerManager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppPaths.Init();
        BinExtractor.Ensure();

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

        using var mutex = new Mutex(true, "RustDeskServerManager.SingleInstance", out var created);
        if (!created)
        {
            MessageBox.Show("程序已经在运行，请在系统托盘查看。", "RustDesk 自建服务器",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.Run(new MainForm());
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
