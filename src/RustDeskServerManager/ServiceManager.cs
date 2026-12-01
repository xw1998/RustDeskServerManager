using System.Diagnostics;

namespace RustDeskServerManager;

internal static class ServiceManager
{
    private static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string Query()
    {
        var text = Run($"query {AppPaths.ServiceName}");
        return text;
    }

    public static bool IsInstalled() => Query().Contains("SERVICE_NAME", StringComparison.OrdinalIgnoreCase);

    public static bool IsRunning()
    {
        var q = Query();
        return q.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    public static string Install()
    {
        if (!AppPaths.IsAdministrator())
            throw new InvalidOperationException("安装为系统服务需要管理员权限。");

        var sb = new List<string>();
        if (IsInstalled())
        {
            sb.Add(Run($"stop {AppPaths.ServiceName}"));
            sb.Add(Run($"delete {AppPaths.ServiceName}"));
        }

        // 注意：sc 语法要求 "key=" 后必须有一个空格
        sb.Add(Run($"create {AppPaths.ServiceName} binPath= \"\\\"{ExePath}\\\" --service\" start= auto DisplayName= \"{AppPaths.ServiceDisplayName}\""));
        sb.Add(Run($"description {AppPaths.ServiceName} \"RustDesk hbbs/hbbr 自建服务器（由 RustDeskServerManager 托管）\""));
        sb.Add(Run($"start {AppPaths.ServiceName}"));
        return string.Join(Environment.NewLine, sb.Where(s => s.Length > 0));
    }

    public static string Uninstall()
    {
        if (!AppPaths.IsAdministrator())
            throw new InvalidOperationException("卸载系统服务需要管理员权限。");
        if (!IsInstalled()) return "服务未安装。";
        var a = Run($"stop {AppPaths.ServiceName}");
        var b = Run($"delete {AppPaths.ServiceName}");
        return a + Environment.NewLine + b;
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
