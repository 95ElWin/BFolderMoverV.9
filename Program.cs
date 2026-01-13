using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;

class Program
{
    static RootConfig config;

    static string debugRoot = @"C:\Abak\DebugSource\debug";
    static TimeSpan checkInterval = TimeSpan.FromSeconds(10);

    static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("🖥 AZS Combined Monitor v2 başladı...\n");

        config = LoadConfig();

        while (true)
        {
            try
            {
                CheckDebugSource();
            }
            catch (Exception ex)
            {
                Console.WriteLine("❌ Xəta: " + ex.Message);
            }

            Thread.Sleep(checkInterval);
        }
    }

    // ================= CONFIG =================
    static RootConfig LoadConfig()
    {
        var json = File.ReadAllText("KassaMap.json");
        return JsonSerializer.Deserialize<RootConfig>(json)!;
    }

    // ================= MAIN =================
    static void CheckDebugSource()
    {
        if (!Directory.Exists(debugRoot))
            return;

        string iniPath = Path.Combine(debugRoot, "target.ini");

        if (!File.Exists(iniPath))
            return;

        var kassalar = ReadKassalarFromIni(iniPath);
        Console.WriteLine($"📥 Yeni debug tapıldı → {string.Join(", ", kassalar)}");

        bool allSuccess = true;

        foreach (var kassa in kassalar)
        {
            if (!config.Kassalar.ContainsKey(kassa))
            {
                Console.WriteLine($"⚠️ {kassa} config-də tapılmadı");
                allSuccess = false;
                continue;
            }

            try
            {
                DeployFlow(kassa, debugRoot);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ {kassa} üçün xəta: {ex.Message}");
                allSuccess = false;
            }
        }

        if (allSuccess)
        {
            Directory.Delete(debugRoot, true);
            Console.WriteLine("🧹 Debug qovluğu silindi (bütün kassalar tamamlandı)\n");
        }
        else
        {
            Console.WriteLine("⚠️ Bəzi kassalar tamamlanmadı — debug saxlanıldı\n");
        }
    }

    // ================= DEPLOY =================
    static void DeployFlow(string kassa, string sourceDebug)
    {
        var cfg = config.Kassalar[kassa];

        string cDisk = cfg.CDiskPath;
        string activeDebug = Path.Combine(cDisk, "Debug");
        string updateDebug = Path.Combine(cDisk, "UpDate", "debug");
        string backupRoot = Path.Combine(cDisk, "BackUp");

        Console.WriteLine($"🔁 Deploy hazırlanır → {kassa}");

        if (Directory.Exists(updateDebug))
            Directory.Delete(updateDebug, true);

        CopyDirectory(sourceDebug, updateDebug);
        PreserveConfig(activeDebug, updateDebug);

        Console.WriteLine("⏳ SQL yoxlanılır...");

        using var con = new SqlConnection(cfg.SqlConnection);
        con.Open();

        while (!IsSafeToDeploy(con))
        {
            Console.WriteLine("⛔ Satış aktivdir (status ≠ 0/4). Gözlənilir...");
            Thread.Sleep(5000);
        }

        Console.WriteLine("✅ SQL uyğun — deploy edilir");

        Directory.CreateDirectory(backupRoot);

        if (Directory.Exists(activeDebug))
        {
            string backup = Path.Combine(
                backupRoot,
                "Debug_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));

            Directory.Move(activeDebug, backup);
            Console.WriteLine("📦 Köhnə debug backup-a köçürüldü");
        }

        Directory.Move(updateDebug, activeDebug);
        StartAzs(activeDebug);
    }

    // ================= HELPERS =================
    static List<string> ReadKassalarFromIni(string path)
    {
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith("KASSA=", StringComparison.OrdinalIgnoreCase))
            {
                return line
                    .Split('=')[1]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .ToList();
            }
        }

        throw new Exception("target.ini içində KASSA tapılmadı");
    }

    static bool IsSafeToDeploy(SqlConnection con)
    {
        using var cmd = new SqlCommand(
            "SELECT COUNT(*) FROM SALES WHERE status NOT IN (0,4)", con);

        int count = (int)cmd.ExecuteScalar();
        return count == 0;
    }

    static void PreserveConfig(string activeDebug, string updateDebug)
    {
        string src = Path.Combine(activeDebug, "AZS.exe.config");
        string dst = Path.Combine(updateDebug, "AZS.exe.config");

        if (File.Exists(src))
        {
            File.Copy(src, dst, true);
            Console.WriteLine("🧩 AZS.exe.config qorundu");
        }
    }

    static void StartAzs(string debugPath)
    {
        string exe = Path.Combine(debugPath, "AnyDesk.exe");

        if (File.Exists(exe))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = debugPath
            });

            Console.WriteLine("🚀 AZS.exe işə salındı");
        }
    }

    static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);

        foreach (var f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);

        foreach (var d in Directory.GetDirectories(src))
            CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
    }
}

// ================= MODELS =================
class RootConfig
{
    public Dictionary<string, KassaConfig> Kassalar { get; set; }
}

class KassaConfig
{
    public string CDiskPath { get; set; }
    public string SqlConnection { get; set; }
}
