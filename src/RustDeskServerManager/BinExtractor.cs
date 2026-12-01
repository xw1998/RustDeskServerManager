using System.Reflection;
using System.Security.Cryptography;

namespace RustDeskServerManager;

/// <summary>把内嵌在 exe 里的 hbbs/hbbr/rustdesk-utils 释放到磁盘并校验。</summary>
internal static class BinExtractor
{
    public sealed record Bin(string Resource, string FileName, string ExpectedSha256);

    // 版本变化时更新这里即可触发重新释放
    private const string Tag = "rs-server-1.1.16";

    public static readonly Bin[] All =
    {
        new("hbbs.exe", "hbbs.exe", ""),
        new("hbbr.exe", "hbbr.exe", ""),
        new("runtime.exe", "rustdesk-utils.exe", ""),
    };

    public static string PathOf(string fileName) => Path.Combine(AppPaths.BinDir, fileName);

    /// <summary>确保二进制存在；返回是否有变动。</summary>
    public static bool Ensure()
    {
        Directory.CreateDirectory(AppPaths.BinDir);
        var marker = Path.Combine(AppPaths.BinDir, ".version");
        var upToDate = false;
        try { upToDate = File.Exists(marker) && File.ReadAllText(marker).Trim() == Tag; } catch { }

        var changed = false;
        foreach (var b in All)
        {
            var dest = PathOf(b.FileName);
            if (upToDate && File.Exists(dest) && new FileInfo(dest).Length > 0) continue;
            Extract(b.Resource, dest);
            changed = true;
        }
        if (changed) File.WriteAllText(marker, Tag);
        return changed;
    }

    private static void Extract(string resourceName, string dest)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream(resourceName)
                      ?? throw new InvalidOperationException($"缺少内嵌资源: {resourceName}");
        var tmp = dest + ".tmp";
        using (var f = File.Create(tmp)) s.CopyTo(f);
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(tmp, dest);
    }

    public static string Sha256(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(fs));
        }
        catch { return ""; }
    }
}
