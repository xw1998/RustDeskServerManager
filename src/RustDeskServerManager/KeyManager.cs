using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RustDeskServerManager;

internal static class KeyManager
{
    /// <summary>读取公钥；没有则返回空串。</summary>
    public static string ReadPublicKey()
    {
        try { return File.Exists(AppPaths.PublicKeyFile) ? File.ReadAllText(AppPaths.PublicKeyFile).Trim() : ""; }
        catch { return ""; }
    }

    /// <summary>调用 rustdesk-utils genkeypair 生成一对新密钥并写入 data 目录。</summary>
    public static string Generate()
    {
        var utils = BinExtractor.PathOf("rustdesk-utils.exe");
        if (!File.Exists(utils)) throw new FileNotFoundException("缺少 rustdesk-utils.exe", utils);

        var psi = new ProcessStartInfo(utils, "genkeypair")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppPaths.DataDir
        };
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(10000);

        var pub = Regex.Match(output, @"Public Key:\s*(\S+)");
        var sec = Regex.Match(output, @"Secret Key:\s*(\S+)");
        if (!pub.Success || !sec.Success)
            throw new InvalidOperationException("密钥生成失败，请检查 rustdesk-utils.exe 是否可执行。\n" + output.Trim());

        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllText(AppPaths.PublicKeyFile, pub.Groups[1].Value.Trim());
        File.WriteAllText(AppPaths.SecretKeyFile, sec.Groups[1].Value.Trim());
        return pub.Groups[1].Value.Trim();
    }

    public static string EnsureKey() => ReadPublicKey() is { Length: > 0 } k ? k : Generate();
}

internal static class NetUtil
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    /// <summary>多个来源轮询获取公网 IP。</summary>
    public static async Task<string> DetectPublicIpAsync()
    {
        var sources = new[]
        {
            "https://myip.ipip.net",
            "https://api.ipify.org",
            "https://ipv4.icanhazip.com",
            "http://ip.3322.net"
        };
        foreach (var url in sources)
        {
            try
            {
                var text = await Http.GetStringAsync(url).ConfigureAwait(false);
                var m = Regex.Match(text, @"\b(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\b");
                if (m.Success) return m.Groups[1].Value;
            }
            catch { }
        }
        return "";
    }

    public static List<string> LocalIPv4()
    {
        var list = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        list.Add($"{ua.Address}  ({ni.Name})");
                }
            }
        }
        catch { }
        return list;
    }

    public static bool IsIpv4(string s) => IPAddress.TryParse(s, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;

    /// <summary>检查本机某 TCP 端口是否已被占用。</summary>
    public static bool IsTcpPortBusy(int port)
    {
        try
        {
            using var c = new TcpListener(IPAddress.Any, port);
            c.Start();
            c.Stop();
            return false;
        }
        catch { return true; }
    }
}
