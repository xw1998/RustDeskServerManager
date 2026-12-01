using System.Diagnostics;
using System.Text;

namespace RustDeskServerManager;

/// <summary>负责拉起/停止 hbbs 与 hbbr，并把它们的输出转成日志事件。</summary>
internal sealed class ServerController : IDisposable
{
    private readonly object _gate = new();
    private Process? _hbbs;
    private Process? _hbbr;
    private readonly Dictionary<string, StringBuilder> _buffers = new();

    public event Action<string, string>? LogReceived;   // (source, line)
    public event Action? StatusChanged;

    public bool HbbsRunning { get { lock (_gate) return _hbbs is { HasExited: false }; } }
    public bool HbbrRunning { get { lock (_gate) return _hbbr is { HasExited: false }; } }
    public int HbbsPid { get { lock (_gate) return _hbbs is { HasExited: false } p ? p.Id : 0; } }
    public int HbbrPid { get { lock (_gate) return _hbbr is { HasExited: false } p ? p.Id : 0; } }
    public bool IsRunning => HbbsRunning || HbbrRunning;

    public string LogText(string source)
    {
        lock (_gate) return _buffers.TryGetValue(source, out var sb) ? sb.ToString() : "";
    }

    public void Start(AppConfig cfg)
    {
        var key = KeyManager.EnsureKey();
        Stop();          // 避免重复占用端口
        ClearBuffers();

        var host = string.IsNullOrWhiteSpace(cfg.PublicHost) ? "127.0.0.1" : cfg.PublicHost.Trim();
        var relay = $"{host}:{cfg.RelayPort}";

        _hbbs = Launch("hbbs", "hbbs.exe",
            $"-k {key} -r {relay} -p {cfg.IdPort}");
        _hbbr = Launch("hbbr", "hbbr.exe",
            $"-k {key} -p {cfg.RelayPort}");

        StatusChanged?.Invoke();
    }

    private Process Launch(string source, string exeName, string args)
    {
        var exe = BinExtractor.PathOf(exeName);
        if (!File.Exists(exe)) throw new FileNotFoundException($"缺少 {exeName}，请检查安装是否完整。", exe);

        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = AppPaths.DataDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["DB_URL"] = AppPaths.DbFile;
        psi.Environment["RUST_LOG"] = "info";

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => Append(source, e.Data);
        p.ErrorDataReceived += (_, e) => Append(source, e.Data);
        p.Exited += (_, _) =>
        {
            Append(source, $"进程已退出，退出码 {SafeExitCode(p)}");
            StatusChanged?.Invoke();
        };

        Append(source, $"启动 {exeName} {args}");
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; } catch { return -1; }
    }

    private void ClearBuffers()
    {
        lock (_gate)
        {
            _buffers.Clear();
            _buffers["hbbs"] = new StringBuilder();
            _buffers["hbbr"] = new StringBuilder();
        }
    }

    private void Append(string source, string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (_gate)
        {
            if (!_buffers.TryGetValue(source, out var sb)) _buffers[source] = sb = new StringBuilder();
            sb.AppendLine(line);
            if (sb.Length > 4_000_000) sb.Remove(0, 2_000_000);
        }
        try
        {
            File.AppendAllText(Path.Combine(AppPaths.LogDir, $"{source}-{DateTime.Now:yyyyMMdd}.log"),
                $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        }
        catch { }
        LogReceived?.Invoke(source, line);
    }

    public void Stop()
    {
        Kill(ref _hbbs, "hbbs");
        Kill(ref _hbbr, "hbbr");
        StatusChanged?.Invoke();
    }

    private void Kill(ref Process? p, string name)
    {
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                Append(name, "正在停止…");
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
        }
        catch { }
        finally
        {
            try { p.Dispose(); } catch { }
            p = null;
        }
    }

    public void Dispose() => Stop();
}
