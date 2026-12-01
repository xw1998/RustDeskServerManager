using System.Reflection;
using System.Security.Principal;

namespace RustDeskServerManager;

/// <summary>程序用到的所有路径与轻量工具方法。</summary>
internal static class AppPaths
{
    public static string Root { get; private set; } = "";
    public static string BinDir => Path.Combine(Root, "bin");
    public static string DataDir => Path.Combine(Root, "data");
    public static string LogDir => Path.Combine(Root, "logs");
    public static string ConfigFile => Path.Combine(Root, "config.json");
    public static string DbFile => Path.Combine(DataDir, "db_v2.sqlite3");
    public static string PublicKeyFile => Path.Combine(DataDir, "id_ed25519.pub");
    public static string SecretKeyFile => Path.Combine(DataDir, "id_ed25519");

    public const string ServiceName = "RustDeskServerManager";
    public const string ServiceDisplayName = "RustDesk 自建服务器";

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>初始化工作目录：优先 ProgramData，不可写时退回到 exe 同级目录。</summary>
    public static void Init()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RustDeskServerManager"),
            Path.Combine(AppContext.BaseDirectory, "data-root")
        };
        foreach (var c in candidates)
        {
            try
            {
                Directory.CreateDirectory(c);
                var probe = Path.Combine(c, ".write-probe");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                Root = c;
                break;
            }
            catch { /* 尝试下一个 */ }
        }
        if (string.IsNullOrEmpty(Root))
        {
            Root = Path.Combine(Path.GetTempPath(), "RustDeskServerManager");
            Directory.CreateDirectory(Root);
        }
        Directory.CreateDirectory(BinDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogDir);
    }

    public static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var p = new WindowsPrincipal(id);
            return p.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}
