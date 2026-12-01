using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace RustDeskServerManager;

/// <summary>
/// 启动前的端口体检：能绑上才算可用。
/// Windows 上常见失败原因有两个——端口被别的进程占着，或端口落在 Hyper-V/WSL/Docker 保留的动态端口段里（bind 返回 10013）。
/// </summary>
internal static class PortDiagnostics
{
    internal sealed record PortStat(int Port, string Proto, bool Free, string Reason);

    public static List<PortStat> Check(AppConfig cfg)
    {
        var tcp = new List<int> { cfg.NatTestPort, cfg.IdPort, cfg.RelayPort, cfg.IdWebSocketPort, cfg.RelayWebSocketPort };
        var result = new List<PortStat>();
        var tcpExcluded = ExcludedRanges("tcp");
        var udpExcluded = ExcludedRanges("udp");

        foreach (var port in tcp.Distinct().OrderBy(p => p))
            result.Add(Probe(port, "TCP", tcpExcluded));

        result.Add(Probe(cfg.IdPort, "UDP", udpExcluded));
        return result;
    }

    private static PortStat Probe(int port, string proto, List<(int Start, int End)> excluded)
    {
        var inRange = excluded.Any(r => port >= r.Start && port <= r.End);
        bool free;
        string reason;
        if (proto == "TCP")
            free = TryTcp(port, out reason);
        else
            free = TryUdp(port, out reason);

        if (inRange)
        {
            // 保留段里的端口，即使这一刻绑得上，也可能被随机分配走
            return new PortStat(port, proto, false,
                "落在 Windows 保留端口段（Hyper-V/WSL/Docker 动态端口），连接会被拒绝（10013）");
        }
        return new PortStat(port, proto, free, free ? "可用" : reason);
    }

    private static bool TryTcp(int port, out string reason)
    {
        try
        {
            using var l = new TcpListener(IPAddress.Any, port);
            l.Start();
            l.Stop();
            reason = "可用";
            return true;
        }
        catch (SocketException ex)
        {
            reason = Describe(ex.SocketErrorCode);
            return false;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }

    private static bool TryUdp(int port, out string reason)
    {
        try
        {
            using var u = new UdpClient(port);
            reason = "可用";
            return true;
        }
        catch (SocketException ex)
        {
            reason = Describe(ex.SocketErrorCode);
            return false;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }

    private static string Describe(SocketError code) => code switch
    {
        SocketError.AccessDenied => "端口被系统保留或需要特权（10013）",
        SocketError.AddressAlreadyInUse => "端口已被其他程序占用（10048，可能是界面/服务双开或别的软件）",
        _ => $"绑定失败：{code}"
    };

    /// <summary>读取 netsh 的保留端口段，例如 Hyper-V 开机后占掉的一大段动态端口。</summary>
    public static List<(int Start, int End)> ExcludedRanges(string proto)
    {
        var list = new List<(int, int)>();
        try
        {
            var psi = new ProcessStartInfo("netsh", $"int ipv4 show excludedportrange protocol={proto}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p == null) return list;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            foreach (Match m in Regex.Matches(text, @"^\s*(\d{2,5})\s+(\d{2,5})\b.*$", RegexOptions.Multiline))
            {
                var a = int.Parse(m.Groups[1].Value);
                var b = int.Parse(m.Groups[2].Value);
                if (b >= a) list.Add((a, b));
            }
        }
        catch { }
        return list;
    }

    /// <summary>把体检结果拼成给人看的文本。</summary>
    public static string Report(AppConfig cfg, List<PortStat> stats, List<(int Start, int End)> tcpReserved, List<(int Start, int End)> udpReserved)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"端口体检（{cfg.NatTestPort}~{cfg.RelayWebSocketPort}）");
        foreach (var s in stats)
            sb.AppendLine($"  {(s.Free ? "√" : "×")} {s.Proto,-3} {s.Port,-6} {s.Reason}");

        var bad = stats.Where(s => !s.Free).ToList();
        if (bad.Count == 0)
        {
            sb.AppendLine();
            sb.AppendLine("全部端口可绑定。若客户端仍连不上，请检查云服务器安全组与系统防火墙。");
            return sb.ToString();
        }

        var reservedHit = bad.Where(s => s.Reason.Contains("保留")).ToList();
        sb.AppendLine();
        if (reservedHit.Count > 0)
        {
            sb.AppendLine("有端口被 Windows 保留段占用。常见原因是机器装了 Hyper-V / WSL2 / Docker / 某些安全软件，");
            sb.AppendLine("它们开机时会占掉一段动态端口，落在里面的端口任何程序都绑不上（报 10013）。");
            sb.AppendLine();
            sb.AppendLine("解决办法（任选其一，需管理员命令行）：");
            sb.AppendLine("  A. 换个端口：把 ID 端口改成保留段之外的号（如 41116），点“启动服务”即可；");
            sb.AppendLine("  B. 先腾出来再启动：net stop winnat && net start winnat，然后立刻点“启动服务”；");
            sb.AppendLine("  C. 永久保留给自己（重启不丢）：");
            sb.AppendLine($"     netsh int ipv4 add excludedportrange protocol=tcp startport={cfg.NatTestPort} numberofports={cfg.RelayWebSocketPort - cfg.NatTestPort + 1} store=persistent");
            sb.AppendLine($"     netsh int ipv4 add excludedportrange protocol=udp startport={cfg.IdPort} numberofports=1 store=persistent");
            sb.AppendLine("     执行后重启一次系统，再启动服务。");
        }

        var busyHit = bad.Where(s => s.Reason.Contains("占用")).ToList();
        if (busyHit.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("有端口已被占用。请先确认没有同时开着界面模式和系统服务：");
            sb.AppendLine("  sc query " + AppPaths.ServiceName);
            sb.AppendLine("  tasklist | findstr /i \"hbbs hbbr\"");
            sb.AppendLine("若是别的软件占用，用 netstat -ano | findstr <端口> 找到 PID 后处理，或换端口。");
        }

        if (tcpReserved.Count > 0)
            sb.AppendLine($"\n当前 TCP 保留段：" + string.Join(", ", tcpReserved.Select(r => $"{r.Start}-{r.End}")));
        if (udpReserved.Count > 0)
            sb.AppendLine($"当前 UDP 保留段：" + string.Join(", ", udpReserved.Select(r => $"{r.Start}-{r.End}")));
        return sb.ToString();
    }
}
