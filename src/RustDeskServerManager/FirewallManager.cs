using System.Diagnostics;
using System.Text;

namespace RustDeskServerManager;

internal static class FirewallManager
{
    private const string TcpRule = "RustDesk Server (TCP)";
    private const string UdpRule = "RustDesk Server (UDP)";

    /// <summary>生成需要放行的 TCP / UDP 端口列表。</summary>
    public static (string tcp, string udp) PortsOf(AppConfig cfg)
    {
        var tcp = new[]
        {
            cfg.IdPort - 1, cfg.IdPort, cfg.RelayPort,
            cfg.IdPort + 2, cfg.RelayPort + 2
        }.Distinct().OrderBy(x => x);
        return (string.Join(",", tcp), cfg.IdPort.ToString());
    }

    /// <summary>删除同名旧规则并重建（需要管理员权限）。</summary>
    public static string Apply(AppConfig cfg)
    {
        if (!AppPaths.IsAdministrator())
            throw new InvalidOperationException("放行防火墙端口需要管理员权限，请右键以管理员身份运行本程序。");

        var (tcp, udp) = PortsOf(cfg);
        var sb = new StringBuilder();
        foreach (var rule in new[] { TcpRule, UdpRule })
            sb.AppendLine(Run($"advfirewall firewall delete rule name=\"{rule}\""));
        sb.AppendLine(Run($"advfirewall firewall add rule name=\"{TcpRule}\" dir=in action=allow protocol=TCP localport={tcp} profile=any"));
        sb.AppendLine(Run($"advfirewall firewall add rule name=\"{UdpRule}\" dir=in action=allow protocol=UDP localport={udp} profile=any"));
        // 程序级放行，避免首次运行时弹出“Windows Defender 防火墙已阻止”的询问框
        foreach (var exe in new[] { "hbbs.exe", "hbbr.exe" })
        {
            var path = BinExtractor.PathOf(exe);
            sb.AppendLine(Run($"advfirewall firewall add rule name=\"RustDesk Server ({exe})\" dir=in action=allow program=\"{path}\" enable=yes profile=any"));
        }
        return sb.ToString().Trim();
    }

    public static bool RulesExist()
    {
        var outText = Run("advfirewall firewall show rule name=\"RustDesk Server (TCP)\"");
        return outText.Contains("RustDesk Server", StringComparison.Ordinal) && !outText.Contains("No rules match", StringComparison.OrdinalIgnoreCase);
    }

    private static string Run(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return text.Trim();
        }
        catch (Exception ex) { return "执行 netsh 失败: " + ex.Message; }
    }
}
