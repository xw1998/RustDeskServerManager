using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RustDeskServerManager;

internal sealed record DeviceRow(string Id, string Hostname, string Platform, string Version, string User, string LastSeen);

internal static class DeviceStore
{
    /// <summary>从 hbbs 的 sqlite 库读取已注册设备（复制一份快照，避免与运行中的 hbbs 抢锁）。</summary>
    public static List<DeviceRow> Load(out string error)
    {
        error = "";
        var list = new List<DeviceRow>();
        if (!File.Exists(AppPaths.DbFile))
        {
            error = "还没有设备注册记录（数据库尚未生成）。";
            return list;
        }

        var tmp = Path.Combine(Path.GetTempPath(), $"rdm-gui-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(AppPaths.DbFile, tmp, true);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var src = AppPaths.DbFile + suffix;
                if (File.Exists(src)) { try { File.Copy(src, tmp + suffix, true); } catch { } }
            }

            using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly");
            conn.Open();

            var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(peers)";
                using var r = cmd.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(1));
            }
            if (cols.Count == 0) { error = "数据库里还没有 peers 表。"; return list; }

            var hasInfo = cols.Contains("info");
            var hasStatus = cols.Contains("status");
            var hasCreated = cols.Contains("created_at");

            using var q = conn.CreateCommand();
            q.CommandText = "SELECT id" +
                            (hasInfo ? ", info" : "") +
                            (hasStatus ? ", status" : "") +
                            (hasCreated ? ", created_at" : "") +
                            " FROM peers ORDER BY id LIMIT 2000";
            using var rd = q.ExecuteReader();
            while (rd.Read())
            {
                var id = rd.IsDBNull(0) ? "" : rd.GetString(0);
                string host = "", platform = "", version = "", user = "";
                if (hasInfo && rd.FieldCount > 1 && !rd.IsDBNull(1))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(rd.GetString(1));
                        var root = doc.RootElement;
                        host = Str(root, "hostname");
                        platform = Str(root, "platform");
                        version = Str(root, "version");
                        user = Str(root, "username");
                    }
                    catch { }
                }
                var seen = hasCreated ? "已注册" : "";
                var online = hasStatus && rd.FieldCount > 3 ? (rd.GetInt64(3) == 1 ? "在线" : "离线") : "";
                list.Add(new DeviceRow(id, host, platform, version, user,
                    string.Join(" ", new[] { online, seen }.Where(s => s.Length > 0))));
            }
        }
        catch (Exception ex)
        {
            error = "读取设备库失败: " + ex.Message;
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
        return list;
    }

    private static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
}
