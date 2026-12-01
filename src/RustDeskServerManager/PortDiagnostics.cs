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
    /// <summary>自己人：这些进程占着端口，说明服务本来就在跑，不算故障。</summary>
    private static readonly string[] OwnNames = { "hbbs", "hbbr", "RustDeskServerManager" };

    internal sealed record PortStat(int Port, string Proto, bool Free, string Reason, bool Mine = false);

    private static readonly Dictionary<string, string> NetstatCache = new();

    public static List<PortStat> Check(AppConfig cfg)
    {
        lock (NetstatCache) NetstatCache.Clear();   // 一次体检内复用同一份 netstat 输出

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
        // 一、先问系统"谁在那儿听着"。Windows 上 bind 测试不可靠：SO_REUSEADDR 能让同一个
        // 地址:端口被重复绑定（netstat 里两个 LISTENING 并存），光靠"能不能绑上"会把
        // 已被 hbbs 占着的端口误判成可用。所以以 netstat 为准。
        var pid = PidOf(port, proto);
        if (pid > 0)
        {
            var name = ProcessNameOf(pid);
            if (IsOwn(name))
                return new PortStat(port, proto, false,
                    $"已被本程序的 {name}.exe 占用（PID {pid}）——服务正在运行", true);
            return new PortStat(port, proto, false,
                name.Length > 0 ? $"已被 {name}.exe (PID {pid}) 占用" : $"已被 PID {pid} 占用");
        }

        // 二、没人听着，再看能不能绑：绑不上但又没人占，基本就是落在保留段或权限问题
        bool free;
        string reason;
        if (proto == "TCP")
            free = TryTcp(port, out reason);
        else
            free = TryUdp(port, out reason);

        if (excluded.Any(r => port >= r.Start && port <= r.End))
            return new PortStat(port, proto, false,
                "落在 Windows 保留端口段（Hyper-V/WSL/Docker 动态端口），任何程序都绑不上（10013）");

        return new PortStat(port, proto, free, reason);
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
            reason = Describe(ex.SocketErrorCode, port, "TCP");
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
            reason = Describe(ex.SocketErrorCode, port, "UDP");
            return false;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }

    private static string Describe(SocketError code, int port, string proto)
    {
        // 无论 10013 还是 10048，先看看到底是谁占着：Windows 上"对方独占绑定"时报的是 10013，
        // 光看错误码很容易误判成"系统保留"，实际往往是自己上一份 hbbs/hbbr 或旧服务还在跑。
        var owner = Owner(port, proto);
        return code switch
        {
            SocketError.AccessDenied => owner.Length > 0
                ? $"端口被 {owner} 以独占方式占用（10013）"
                : "端口被系统保留或需要特权（10013）",
            SocketError.AddressAlreadyInUse => owner.Length > 0
                ? $"端口已被 {owner} 占用（10048）"
                : "端口已被其他程序占用（10048）",
            _ => $"绑定失败：{code}"
        };
    }

    /// <summary>找出占用该端口的进程，返回形如 "hbbs.exe (PID 6180)"；查不到返回空串。</summary>
    public static string Owner(int port, string proto)
    {
        var pid = PidOf(port, proto);
        if (pid <= 0) return "";
        var name = ProcessNameOf(pid);
        return name.Length == 0 ? $"PID {pid}" : $"{name}.exe (PID {pid})";
    }

    private static string ProcessNameOf(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName; } catch { return ""; }
    }

    private static bool IsOwn(string processName) =>
        processName.Length > 0 &&
        OwnNames.Any(n => n.Equals(processName, StringComparison.OrdinalIgnoreCase));

    /// <summary>结束所有 hbbs/hbbr 进程（界面托管的、上次残留的、服务拉起的都算），返回被结束的 PID。</summary>
    public static List<int> KillStrays()
    {
        var killed = new List<int>();
        foreach (var name in new[] { "hbbs", "hbbr" })
        {
            Process[] list;
            try { list = Process.GetProcessesByName(name); } catch { continue; }
            foreach (var p in list)
            {
                try
                {
                    var pid = p.Id;
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(3000);
                    killed.Add(pid);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }
        return killed;
    }

    /// <summary>用 netstat 反查占用该端口的 PID（IPGlobalProperties 不给 PID）。UDP 没有连接状态，按协议放宽判断。</summary>
    public static int PidOf(int port, string proto)
    {
        var udp = proto.Equals("UDP", StringComparison.OrdinalIgnoreCase);
        try
        {
            var text = Netstat(udp);
            foreach (var line in text.Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith(udp ? "UDP" : "TCP", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < (udp ? 4 : 5)) continue;
                var local = parts[1];
                var idx = local.LastIndexOf(':');
                if (idx < 0) continue;
                if (!int.TryParse(local[(idx + 1)..], out var pt) || pt != port) continue;
                if (!udp)
                {
                    // TCP 只有监听态才是"占着端口"；ESTABLISHED 是已经连上的会话，不算冲突。
                    if (!parts[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
                }
                if (int.TryParse(parts[udp ? 3 : 4], out var pid)) return pid;
            }
        }
        catch { }
        return 0;
    }

    /// <summary>netstat 输出缓存：一次体检里 6 个端口共用同一份快照。</summary>
    private static string Netstat(bool udp)
    {
        var key = udp ? "udp" : "tcp";
        lock (NetstatCache)
        {
            if (NetstatCache.TryGetValue(key, out var cached)) return cached;
        }

        var text = "";
        try
        {
            var psi = new ProcessStartInfo("netstat", $"-ano -p {key}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                text = p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
            }
        }
        catch { }

        lock (NetstatCache) NetstatCache[key] = text;
        return text;
    }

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

        var bad = stats.Where(s => !s.Free && !s.Mine).ToList();
        var mine = stats.Where(s => s.Mine).ToList();
        if (bad.Count == 0)
        {
            sb.AppendLine();
            if (mine.Count > 0)
            {
                sb.AppendLine("端口被本程序自己的 hbbs/hbbr 占着，说明服务已经在运行——不是故障，直接连即可。");
                sb.AppendLine("要在界面上重新启动，先点“停止服务”；要彻底清场，用右下角的“清理残留”。");
            }
            else
            {
                sb.AppendLine("全部端口可绑定。若客户端仍连不上，请检查云服务器安全组与系统防火墙。");
            }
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
            var self = busyHit.Any(s => s.Reason.Contains("hbbs", StringComparison.OrdinalIgnoreCase)
                                     || s.Reason.Contains("hbbr", StringComparison.OrdinalIgnoreCase)
                                     || s.Reason.Contains(AppPaths.ServiceName, StringComparison.OrdinalIgnoreCase)
                                     || s.Reason.Contains("RustDeskServerManager", StringComparison.OrdinalIgnoreCase));
            sb.AppendLine();
            if (self)
            {
                sb.AppendLine("占着端口的就是 RustDesk 自己——上一份进程还没退干净，或 Windows 服务还在跑。");
                sb.AppendLine("先清场，再启动：");
                sb.AppendLine($"  sc stop {AppPaths.ServiceName}");
                sb.AppendLine($"  sc delete {AppPaths.ServiceName}");
                sb.AppendLine("  taskkill /f /im hbbs.exe");
                sb.AppendLine("  taskkill /f /im hbbr.exe");
                sb.AppendLine("然后回到本界面点“启动服务”。界面模式和服务模式只能二选一。");
            }
            else
            {
                sb.AppendLine("有端口被别的程序占着。请先确认没有同时开着界面模式和系统服务：");
                sb.AppendLine("  sc query " + AppPaths.ServiceName);
                sb.AppendLine("  tasklist | findstr /i \"hbbs hbbr\"");
                sb.AppendLine("若确实不是 RustDesk，用 netstat -ano | findstr <端口> 找到 PID 后处理，或换端口。");
            }
        }

        if (tcpReserved.Count > 0)
            sb.AppendLine($"\n当前 TCP 保留段：" + string.Join(", ", tcpReserved.Select(r => $"{r.Start}-{r.End}")));
        if (udpReserved.Count > 0)
            sb.AppendLine($"当前 UDP 保留段：" + string.Join(", ", udpReserved.Select(r => $"{r.Start}-{r.End}")));
        return sb.ToString();
    }
}
