using System.Diagnostics;
using System.Text.RegularExpressions;

namespace RustDeskServerManager;

/// <summary>
/// 安装 / 卸载 Windows 服务。
/// 注意：sc 的原始输出里混着一堆"服务尚未启动 1062"这类正常回执，直接甩给用户会被当成报错，
/// 所以这里统一翻译成人话，并实际等它进入 RUNNING 再回报结果。
/// </summary>
internal static class ServiceManager
{
    private static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string Query() => Run($"query {AppPaths.ServiceName}");

    public static bool IsInstalled() => Query().Contains("SERVICE_NAME", StringComparison.OrdinalIgnoreCase);

    public static bool IsRunning() => Query().Contains("RUNNING", StringComparison.OrdinalIgnoreCase);

    /// <summary>服务进程 PID；没跑或取不到时返回 0。</summary>
    public static int Pid()
    {
        var m = Regex.Match(Query(), @"PID\s*:\s*(\d+)");
        return m.Success && int.TryParse(m.Groups[1].Value, out var pid) ? pid : 0;
    }

    public static (bool Ok, string Message, string Raw) Install()
    {
        if (!AppPaths.IsAdministrator())
            throw new InvalidOperationException("安装为系统服务需要管理员权限。");

        var raw = new List<string>();
        if (IsInstalled())
        {
            if (IsRunning())
            {
                raw.Add(Run($"stop {AppPaths.ServiceName}"));
                WaitStopped(8000);
            }
            raw.Add(Run($"delete {AppPaths.ServiceName}"));
            WaitUninstalled(5000);
        }

        // 注意：sc 语法要求 "key=" 后必须有一个空格
        raw.Add(Run($"create {AppPaths.ServiceName} binPath= \"\\\"{ExePath}\\\" --service\" start= auto DisplayName= \"{AppPaths.ServiceDisplayName}\""));
        raw.Add(Run($"description {AppPaths.ServiceName} \"RustDesk hbbs/hbbr 自建服务器（由 RustDeskServerManager 托管）\""));
        raw.Add(Run($"start {AppPaths.ServiceName}"));

        var all = string.Join(Environment.NewLine, raw.Where(s => s.Length > 0));
        if (!IsInstalled())
            return (false, "服务注册失败，没能创建服务。请把日志里的 sc 输出发出来。", all);

        if (!WaitRunning(15000))
            return (false,
                "服务已注册，但 15 秒内没有进入 RUNNING 状态。\n\n" +
                "常见原因：hbbs/hbbr 没能启动（端口被别的程序占着、缺少管理员权限、杀软拦截）。\n" +
                "点“端口自检”看端口是否可用，再看 logs\\service-error.log。", all);

        var pid = Pid();
        return (true,
            $"服务已安装并启动{(pid > 0 ? $"（PID {pid}）" : "")}。\n\n" +
            "hbbs/hbbr 现在由 Windows 服务托管：关掉本窗口、注销登录、服务器重启都不影响。\n" +
            "以后要改回界面托管，先点“卸载服务”。", all);
    }

    public static (bool Ok, string Message, string Raw) Uninstall()
    {
        if (!AppPaths.IsAdministrator())
            throw new InvalidOperationException("卸载系统服务需要管理员权限。");
        if (!IsInstalled()) return (true, "服务未安装，无需卸载。", "");

        var raw = new List<string>();
        var wasRunning = IsRunning();
        if (wasRunning)
        {
            raw.Add(Run($"stop {AppPaths.ServiceName}"));
            WaitStopped(8000);
        }
        raw.Add(Run($"delete {AppPaths.ServiceName}"));
        WaitUninstalled(5000);

        var all = string.Join(Environment.NewLine, raw.Where(s => s.Length > 0));
        if (IsInstalled())
            return (false, "服务删除失败，可能还有进程在跑或者权限不足。", all);

        return (true,
            wasRunning ? "服务已停止并删除，端口已释放。" : "服务本来就没在跑，已直接删除。", all);
    }

    private static bool WaitRunning(int timeoutMs) => WaitFor(() => IsRunning(), timeoutMs);
    private static bool WaitStopped(int timeoutMs) => WaitFor(() => !IsRunning(), timeoutMs);
    private static bool WaitUninstalled(int timeoutMs) => WaitFor(() => !IsInstalled(), timeoutMs);

    private static bool WaitFor(Func<bool> cond, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            Thread.Sleep(400);
        }
        return cond();
    }

    private static string Run(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi)!;
            var text = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Trim();
            p.WaitForExit(15000);
            return text;
        }
        catch (Exception ex) { return "执行 sc.exe 失败: " + ex.Message; }
    }
}
