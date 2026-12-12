using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilhubGames;

internal static class NativeProcessTools
{
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

    public const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x00008000;
}

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\BilhubGames_Launcher_SingleInstance_v20";
    private const string CloseExistingEventName = @"Local\BilhubGames_Launcher_CloseExisting_v20";

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        bool createdNew = false;
        Mutex? instanceMutex = null;
        EventWaitHandle? closeEvent = null;

        try
        {
            closeEvent = new EventWaitHandle(false, EventResetMode.ManualReset, CloseExistingEventName);
            instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);

            if (!createdNew)
            {
                closeEvent.Set();
                bool acquired = false;
                try { acquired = instanceMutex.WaitOne(TimeSpan.FromMilliseconds(3500)); }
                catch (AbandonedMutexException) { acquired = true; }

                if (!acquired)
                {
                    int currentPid = Environment.ProcessId;
                    foreach (var proc in Process.GetProcessesByName("BilhubGamesApp"))
                    {
                        if (proc.Id != currentPid)
                        {
                            try { proc.Kill(true); proc.WaitForExit(1000); } catch { }
                        }
                    }
                    try { instanceMutex.WaitOne(1000); } catch { }
                }
                closeEvent.Reset();
            }

            GameEngine.GetBilhubGamesRoot();
            Application.Run(new MainForm(closeEvent));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "خطأ غير متوقع - بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            try { instanceMutex?.ReleaseMutex(); } catch { }
            try { instanceMutex?.Dispose(); } catch { }
            try { closeEvent?.Dispose(); } catch { }
        }
    }
}

public sealed class GameEntry
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Exe { get; set; } = "";
    public string LaunchArgs { get; set; } = "";
    public string EngineType { get; set; } = "تلقائي (Auto)";
    public string Source { get; set; } = "بيل هاب قيمز";
    public bool IsSteam { get; set; }
    public bool HighPriority { get; set; } = true;
    public bool AutoFallbackSearch { get; set; } = true;
    public bool Favorite { get; set; } = false;
    public string Notes { get; set; } = "";
    public int PlayCount { get; set; } = 0;
}

internal static class GameEngine
{
    private static readonly HashSet<string> IgnoredExeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "unins", "uninstall", "setup", "crash", "report", "redist",
        "ue4prereq", "dxsetup", "vcredist", "launcher", "easyanticheat",
        "eac", "unitycrashhandler", "bilhubgames", "bilhubgamesapp", "bilhublauncher"
    };

    private static readonly HashSet<string> PureTrackerFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad_handler.exe",
        "unitycrashhandler64.exe",
        "unitycrashhandler32.exe",
        "sentry-crashpad.exe"
    };

    private static readonly string[] TelemetryFolderNames =
    {
        "telemetry",
        "analytics",
        "crashreports",
        "crashdumps"
    };

    public static string GetBilhubGamesRoot()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string root = System.IO.Path.Combine(docs, "BILHUB GAMES");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string GetLibraryDbPath()
    {
        return System.IO.Path.Combine(GetBilhubGamesRoot(), "bilhub_library.json");
    }

    public static List<GameEntry> LoadSavedLibrary()
    {
        string dbPath = GetLibraryDbPath();
        if (!File.Exists(dbPath)) return new List<GameEntry>();
        try
        {
            string json = File.ReadAllText(dbPath, Encoding.UTF8);
            var raw = JsonSerializer.Deserialize<List<GameEntry>>(json) ?? new List<GameEntry>();
            var valid = raw.Where(x =>
                !string.IsNullOrWhiteSpace(x.Path) &&
                Directory.Exists(x.Path) &&
                !IsSelfLauncherFolder(x.Path)
            ).ToList();

            if (valid.Count != raw.Count)
                SaveLibraryList(valid);

            return valid;
        }
        catch { return new List<GameEntry>(); }
    }

    public static void SaveLibraryList(List<GameEntry> entries)
    {
        try
        {
            File.WriteAllText(
                GetLibraryDbPath(),
                JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }),
                Encoding.UTF8
            );
        }
        catch { }
    }

    public static void UpsertSavedGame(GameEntry entry)
    {
        try
        {
            var list = LoadSavedLibrary();
            int idx = list.FindIndex(x => string.Equals(x.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) list[idx] = entry;
            else list.Add(entry);
            SaveLibraryList(list);
        }
        catch { }
    }

    public static void RemoveSavedGameByPath(string gamePath)
    {
        try
        {
            var list = LoadSavedLibrary();
            var filtered = list.Where(x => !string.Equals(x.Path, gamePath, StringComparison.OrdinalIgnoreCase)).ToList();
            SaveLibraryList(filtered);
        }
        catch { }
    }

    public static void RemoveDeletedGamesFromDb()
    {
        try
        {
            var list = LoadSavedLibrary();
            var cleaned = list.Where(x => !string.IsNullOrWhiteSpace(x.Path) && Directory.Exists(x.Path)).ToList();
            if (cleaned.Count != list.Count)
                SaveLibraryList(cleaned);
        }
        catch { }
    }

    private static bool IsSelfLauncherFolder(string dir)
    {
        try
        {
            string fullDir = System.IO.Path.GetFullPath(dir).TrimEnd('\\', '/');
            string bilhubRoot = System.IO.Path.GetFullPath(GetBilhubGamesRoot()).TrimEnd('\\', '/');
            if (string.Equals(fullDir, bilhubRoot, StringComparison.OrdinalIgnoreCase))
                return true;

            string baseDir = System.IO.Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\', '/');
            if (string.Equals(fullDir, baseDir, StringComparison.OrdinalIgnoreCase))
                return true;

            string? procPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(procPath))
            {
                string? procDir = System.IO.Path.GetDirectoryName(procPath);
                if (!string.IsNullOrWhiteSpace(procDir) && string.Equals(fullDir, System.IO.Path.GetFullPath(procDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static string DetectEngineName(string gameDir)
    {
        try
        {
            if (!Directory.Exists(gameDir)) return "تلقائي (Auto)";
            if (Directory.EnumerateFiles(gameDir, "UnityPlayer.dll", SearchOption.AllDirectories).Any())
                return "محرك Unity";
            if (Directory.EnumerateFiles(gameDir, "*UE4*.dll", SearchOption.AllDirectories).Any() ||
                Directory.EnumerateFiles(gameDir, "*UE5*.dll", SearchOption.AllDirectories).Any() ||
                Directory.EnumerateDirectories(gameDir, "Engine", SearchOption.TopDirectoryOnly).Any())
                return "محرك Unreal";
            if (Directory.EnumerateFiles(gameDir, "*.pck", SearchOption.AllDirectories).Any() ||
                Directory.EnumerateFiles(gameDir, "*godot*.exe", SearchOption.AllDirectories).Any())
                return "محرك Godot";
            if (Directory.EnumerateFiles(gameDir, "Game.rgss3a", SearchOption.AllDirectories).Any() ||
                Directory.EnumerateFiles(gameDir, "package.nw", SearchOption.AllDirectories).Any() ||
                File.Exists(System.IO.Path.Combine(gameDir, "www", "index.html")))
                return "محرك RPG Maker / Web";
            if (Directory.EnumerateFiles(gameDir, "*.py", SearchOption.AllDirectories).Any())
                return "محرك Python / Ren'Py";
        }
        catch { }
        return "تشغيل مباشر (Native)";
    }

    private static IEnumerable<string> SafeEnumerateFiles(string rootDir)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            string[] subDirs = Array.Empty<string>();
            try { subDirs = Directory.GetDirectories(current); }
            catch { }

            foreach (string sd in subDirs)
            {
                string dname = System.IO.Path.GetFileName(sd);
                if (!string.IsNullOrEmpty(dname) && !dname.StartsWith(".", StringComparison.Ordinal))
                    stack.Push(sd);
            }

            string[] files = Array.Empty<string>();
            try { files = Directory.GetFiles(current); }
            catch { }

            foreach (string f in files)
                yield return f;
        }
    }

    public static List<string> FindAllLaunchableCandidates(string gameDir)
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(gameDir)) return list;
            string? selfExePath = Environment.ProcessPath;
            var all = SafeEnumerateFiles(gameDir)
                .Where(p =>
                {
                    try
                    {
                        string ext = System.IO.Path.GetExtension(p);
                        return string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(ext, ".bat", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(ext, ".cmd", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(ext, ".py", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                })
                .Where(p => string.IsNullOrWhiteSpace(selfExePath) || !string.Equals(p, selfExePath, StringComparison.OrdinalIgnoreCase))
                .Where(p => !string.Equals(System.IO.Path.GetFileNameWithoutExtension(p), "BilhubGamesApp", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var filtered = all.Where(p =>
            {
                string stem = System.IO.Path.GetFileNameWithoutExtension(p);
                return !IgnoredExeKeywords.Any(k => stem.Contains(k, StringComparison.OrdinalIgnoreCase));
            }).ToList();

            var pool = filtered.Count > 0 ? filtered : all;
            return pool
                .OrderBy(p => string.Equals(System.IO.Path.GetExtension(p), ".exe", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => string.Equals(System.IO.Path.GetDirectoryName(p), gameDir, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenByDescending(p => { try { return new FileInfo(p).Length; } catch { return 0L; } })
                .ToList();
        }
        catch { return list; }
    }

    public static string PickMainExe(string gameDir)
    {
        return FindAllLaunchableCandidates(gameDir).FirstOrDefault() ?? "";
    }

    public static List<GameEntry> ScanBilhubLibraryGames()
    {
        RemoveDeletedGamesFromDb();
        var result = new List<GameEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string bilhubRoot = GetBilhubGamesRoot();

        try
        {
            foreach (string dir in Directory.EnumerateDirectories(bilhubRoot).OrderBy(d => System.IO.Path.GetFileName(d)))
            {
                if (IsSelfLauncherFolder(dir)) continue;
                string fname = System.IO.Path.GetFileName(dir) ?? "";
                if (fname.StartsWith(".", StringComparison.Ordinal)) continue;

                string exe = PickMainExe(dir);
                if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe) && seen.Add(dir))
                {
                    result.Add(new GameEntry
                    {
                        Name = fname,
                        Path = dir,
                        Exe = exe,
                        EngineType = "تلقائي (Auto)",
                        Source = "بيل هاب قيمز",
                        IsSteam = false
                    });
                }
            }
        }
        catch { }

        foreach (var saved in LoadSavedLibrary())
        {
            if (string.IsNullOrWhiteSpace(saved.Path) || !Directory.Exists(saved.Path)) continue;
            if (IsSelfLauncherFolder(saved.Path)) continue;
            if (seen.Add(saved.Path))
            {
                if (string.IsNullOrWhiteSpace(saved.Exe) || !File.Exists(saved.Exe))
                    saved.Exe = PickMainExe(saved.Path);

                if (!string.IsNullOrWhiteSpace(saved.Exe) && File.Exists(saved.Exe))
                {
                    saved.Source = "بيل هاب قيمز";
                    if (string.IsNullOrWhiteSpace(saved.EngineType))
                        saved.EngineType = "تلقائي (Auto)";
                    result.Add(saved);
                }
            }
        }

        return result;
    }

    private static List<(string CommonDir, string SteamAppsDir)> GetSteamLibraryDirs()
    {
        var result = new List<(string CommonDir, string SteamAppsDir)>();
        var steamBases = new List<string>();

        // Explicit priority path provided by user
        steamBases.Add(@"C:\Program Files (x86)\Steam");

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            string? regPath = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(regPath))
                steamBases.Add(regPath.Replace('/', '\\'));
        }
        catch { }

        // Check across all ready drives (any drive letter)
        try
        {
            foreach (var drv in DriveInfo.GetDrives())
            {
                if (!drv.IsReady) continue;
                string root = drv.RootDirectory.FullName;
                foreach (string rel in new[]
                {
                    @"Program Files (x86)\Steam",
                    @"Program Files\Steam",
                    @"Steam",
                    @"SteamLibrary"
                })
                {
                    steamBases.Add(System.IO.Path.Combine(root, rel));
                }
            }
        }
        catch { }

        // Also check letters A-Z even if DriveInfo has any quirk
        foreach (char letter in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        {
            string dRoot = letter + ":\\";
            foreach (string rel in new[]
            {
                @"Program Files (x86)\Steam",
                @"Program Files\Steam",
                @"Steam",
                @"SteamLibrary"
            })
            {
                steamBases.Add(System.IO.Path.Combine(dRoot, rel));
            }
        }

        foreach (string baseDir in steamBases.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string steamApps = System.IO.Path.Combine(baseDir, "steamapps");
            string commonDir = System.IO.Path.Combine(steamApps, "common");
            if (Directory.Exists(commonDir) && Directory.Exists(steamApps))
                result.Add((commonDir, steamApps));

            string libVdf = System.IO.Path.Combine(steamApps, "libraryfolders.vdf");
            if (File.Exists(libVdf))
            {
                try
                {
                    foreach (string line in File.ReadAllLines(libVdf, Encoding.UTF8))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(line, @"^\s*""path""\s+""([^""]+)""$");
                        if (m.Success)
                        {
                            string libPath = m.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                            string extraApps = System.IO.Path.Combine(libPath, "steamapps");
                            string extraCommon = System.IO.Path.Combine(extraApps, "common");
                            if (Directory.Exists(extraCommon) && Directory.Exists(extraApps))
                                result.Add((extraCommon, extraApps));
                        }
                    }
                }
                catch { }
            }
        }

        return result
            .GroupBy(x => x.CommonDir, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static Dictionary<string, string> ReadSteamManifestNames(string steamAppsDir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string acf in Directory.EnumerateFiles(steamAppsDir, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
            {
                string? installDir = null;
                string? gameName = null;
                foreach (string line in File.ReadAllLines(acf, Encoding.UTF8))
                {
                    var mInstall = System.Text.RegularExpressions.Regex.Match(line, @"^\s*""installdir""\s+""([^""]+)""$");
                    if (mInstall.Success) installDir = mInstall.Groups[1].Value;

                    var mName = System.Text.RegularExpressions.Regex.Match(line, @"^\s*""name""\s+""([^""]+)""$");
                    if (mName.Success) gameName = mName.Groups[1].Value;
                }
                if (!string.IsNullOrWhiteSpace(installDir) && !string.IsNullOrWhiteSpace(gameName))
                {
                    string fullGameDir = System.IO.Path.Combine(steamAppsDir, "common", installDir);
                    map[fullGameDir] = gameName;
                }
            }
        }
        catch { }
        return map;
    }

    public static List<GameEntry> ScanLocalFoldersForImport()
    {
        var result = new List<GameEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var steamLib in GetSteamLibraryDirs())
        {
            var manifestNames = ReadSteamManifestNames(steamLib.SteamAppsDir);
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(steamLib.CommonDir).OrderBy(d => System.IO.Path.GetFileName(d)))
                {
                    if (IsSelfLauncherFolder(dir)) continue;
                    string fname = System.IO.Path.GetFileName(dir) ?? "";
                    if (string.IsNullOrWhiteSpace(fname) || fname.StartsWith(".", StringComparison.Ordinal)) continue;
                    if (string.Equals(fname, "Steamworks Shared", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(fname, "Steam Controller Configs", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(fname, "SteamVR", StringComparison.OrdinalIgnoreCase)) continue;

                    string exe = PickMainExe(dir);
                    bool hasManifest = manifestNames.TryGetValue(dir, out var mName) && !string.IsNullOrWhiteSpace(mName);
                    if (!hasManifest && (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))) continue;
                    if (!seen.Add(dir)) continue;

                    string displayName = hasManifest ? mName! : fname;

                    result.Add(new GameEntry
                    {
                        Name = displayName,
                        Path = dir,
                        Exe = exe,
                        EngineType = "تلقائي (Auto)",
                        Source = "Steam",
                        IsSteam = true
                    });
                }
            }
            catch { }
        }

        var roots = new List<(string Path, string Source)>();
        try
        {
            foreach (var drv in DriveInfo.GetDrives())
            {
                if (!drv.IsReady) continue;
                string root = drv.RootDirectory.FullName;
                foreach (var spec in new[]
                {
                    ("Games", "مجلد ألعاب"),
                    ("Game", "مجلد ألعاب"),
                    ("Epic Games", "Epic Games"),
                    ("XboxGames", "XboxGames"),
                    ("Rockstar Games", "Rockstar")
                })
                {
                    string p = System.IO.Path.Combine(root, spec.Item1);
                    if (Directory.Exists(p)) roots.Add((p, spec.Item2));
                }
            }
        }
        catch { }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string sub in new[] { "Downloads", "Desktop" })
        {
            string p = System.IO.Path.Combine(userProfile, sub);
            if (Directory.Exists(p)) roots.Add((p, sub));
        }

        foreach (var rt in roots)
        {
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(rt.Path).OrderBy(d => System.IO.Path.GetFileName(d)))
                {
                    if (IsSelfLauncherFolder(dir)) continue;
                    string fname = System.IO.Path.GetFileName(dir) ?? "";
                    if (fname.StartsWith(".", StringComparison.Ordinal)) continue;
                    if (fname.StartsWith("BilhubGames", StringComparison.OrdinalIgnoreCase) ||
                        fname.StartsWith("bilhub-games", StringComparison.OrdinalIgnoreCase) ||
                        fname.StartsWith("bilhub_games", StringComparison.OrdinalIgnoreCase) ||
                        fname.StartsWith("dist_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(dir)) continue;

                    string exe = PickMainExe(dir);
                    if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                    {
                        result.Add(new GameEntry
                        {
                            Name = fname,
                            Path = dir,
                            Exe = exe,
                            EngineType = "تلقائي (Auto)",
                            Source = rt.Source,
                            IsSteam = false
                        });
                    }
                }
            }
            catch { }
        }

        return result;
    }

    public static void GrantFullPermissions(string targetDir, Action<string, string>? log = null)
    {
        try
        {
            Directory.CreateDirectory(targetDir);
            var info = new DirectoryInfo(targetDir);
            var security = info.GetAccessControl();
            var currentUser = WindowsIdentity.GetCurrent().User;
            if (currentUser != null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    currentUser,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow
                ));
                info.SetAccessControl(security);
            }
            string userName = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var psi = new ProcessStartInfo("icacls", "\"" + targetDir + "\" /grant \"" + userName + ":(OI)(CI)F\" /T /Q")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(4000);
            }
        }
        catch { }
    }

    public static int HardenAndCleanGameDirectory(string gameDir, Action<string, string>? log = null)
    {
        if (!Directory.Exists(gameDir)) return 0;
        int removedCount = 0;

        foreach (string file in Directory.EnumerateFiles(gameDir, "*", SearchOption.AllDirectories))
        {
            string fname = System.IO.Path.GetFileName(file);
            if (PureTrackerFiles.Contains(fname))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    removedCount++;
                }
                catch { }
            }
        }

        foreach (string dir in Directory.EnumerateDirectories(gameDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList())
        {
            string dname = System.IO.Path.GetFileName(dir);
            if (TelemetryFolderNames.Any(t => string.Equals(dname, t, StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    DeleteDirectorySafe(dir);
                    removedCount++;
                }
                catch { }
            }
        }

        var (savesDir, _) = PrepareSavesAndMods(gameDir, log);
        string cleanCfg =
            "# BILHUB GAMES - Native Launch Profile\n" +
            "LocalSaveDirectory=" + savesDir + "\n";
        File.WriteAllText(System.IO.Path.Combine(gameDir, "bilhub_local_profile.ini"), cleanCfg, Encoding.UTF8);

        GrantFullPermissions(gameDir, log);
        if (removedCount > 0)
            log?.Invoke("تم تنظيف " + removedCount + " عنصر تتبع وضبط الصلاحيات", gameDir);

        return removedCount;
    }

    public static int CopyGameFilesToBilhubNamedFolder(string sourceGameDir, string bilhubDestDir, Action<string, string>? log = null)
    {
        string fullSrc = System.IO.Path.GetFullPath(sourceGameDir).TrimEnd('\\', '/');
        string fullDst = System.IO.Path.GetFullPath(bilhubDestDir).TrimEnd('\\', '/');
        if (string.Equals(fullSrc, fullDst, StringComparison.OrdinalIgnoreCase))
            return 0;

        Directory.CreateDirectory(fullDst);
        int copied = 0;

        foreach (string file in Directory.EnumerateFiles(fullSrc, "*", SearchOption.AllDirectories))
        {
            string rel = System.IO.Path.GetRelativePath(fullSrc, file);
            string destFile = System.IO.Path.Combine(fullDst, rel);
            string? destSubDir = System.IO.Path.GetDirectoryName(destFile);
            if (!string.IsNullOrWhiteSpace(destSubDir))
                Directory.CreateDirectory(destSubDir);

            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            File.Copy(file, destFile, true);
            copied++;
        }

        HardenAndCleanGameDirectory(fullDst, log);
        log?.Invoke("تم نسخ ملفات اللعبة إلى المكتبة (" + copied + " ملف)", fullDst);
        return copied;
    }

    public static string ExtractZipIntoBilhubLibrary(string zipFilePath, Action<string, string>? log = null)
    {
        string stem = SanitizeFileName(System.IO.Path.GetFileNameWithoutExtension(zipFilePath) ?? "ZipGame");
        string tempExtract = System.IO.Path.Combine(GetBilhubGamesRoot(), ".tmp_extract_" + Guid.NewGuid().ToString("N")[..8]);
        string destGameDir = System.IO.Path.Combine(GetBilhubGamesRoot(), stem);

        try
        {
            Directory.CreateDirectory(tempExtract);
            ZipFile.ExtractToDirectory(zipFilePath, tempExtract, true);

            var subDirs = Directory.GetDirectories(tempExtract);
            var topFiles = Directory.GetFiles(tempExtract);
            string actualSource = (subDirs.Length == 1 && topFiles.Length == 0) ? subDirs[0] : tempExtract;

            if (Directory.Exists(destGameDir))
                DeleteDirectorySafe(destGameDir);

            CopyGameFilesToBilhubNamedFolder(actualSource, destGameDir, log);
            PrepareSavesAndMods(destGameDir, log);
            log?.Invoke("تم فك ضغط ملف ZIP وإضافة اللعبة تلقائياً إلى المكتبة", destGameDir);
            return destGameDir;
        }
        finally
        {
            try { if (Directory.Exists(tempExtract)) DeleteDirectorySafe(tempExtract); } catch { }
        }
    }

    public static (string SavesDir, string ModsDir) PrepareSavesAndMods(string gameDir, Action<string, string>? log = null)
    {
        string savesDir = System.IO.Path.Combine(gameDir, "Saves");
        string modsDir = System.IO.Path.Combine(gameDir, "Mods");
        string appDataLocal = System.IO.Path.Combine(savesDir, "AppData_Local");
        string appDataRoaming = System.IO.Path.Combine(savesDir, "AppData_Roaming");

        Directory.CreateDirectory(savesDir);
        Directory.CreateDirectory(modsDir);
        Directory.CreateDirectory(appDataLocal);
        Directory.CreateDirectory(appDataRoaming);

        GrantFullPermissions(savesDir, log);
        GrantFullPermissions(modsDir, log);
        return (savesDir, modsDir);
    }

    public static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
            File.Copy(file, System.IO.Path.Combine(destDir, System.IO.Path.GetFileName(file)), true);
        foreach (string subDir in Directory.GetDirectories(sourceDir))
            CopyDirectoryRecursive(subDir, System.IO.Path.Combine(destDir, System.IO.Path.GetFileName(subDir)));
    }

    public static void DeleteDirectorySafe(string dirPath)
    {
        if (!Directory.Exists(dirPath)) return;
        foreach (string file in Directory.EnumerateFiles(dirPath, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(dirPath, true);
    }

    public static string InstallMods(string gameDir, IEnumerable<string> modPaths, Action<string, string>? log = null)
    {
        var (_, modsDir) = PrepareSavesAndMods(gameDir, log);
        foreach (string mp in modPaths)
        {
            if (string.IsNullOrWhiteSpace(mp)) continue;
            if (File.Exists(mp))
            {
                if (string.Equals(System.IO.Path.GetExtension(mp), ".zip", StringComparison.OrdinalIgnoreCase))
                {
                    string extractDir = System.IO.Path.Combine(modsDir, System.IO.Path.GetFileNameWithoutExtension(mp));
                    Directory.CreateDirectory(extractDir);
                    ZipFile.ExtractToDirectory(mp, extractDir, true);
                    log?.Invoke("تم فك ضغط المود داخل مجلد المودات", extractDir);
                }
                else
                {
                    string destFile = System.IO.Path.Combine(modsDir, System.IO.Path.GetFileName(mp));
                    File.Copy(mp, destFile, true);
                    log?.Invoke("تم إضافة ملف المود إلى اللعبة", destFile);
                }
            }
            else if (Directory.Exists(mp))
            {
                string destDir = System.IO.Path.Combine(modsDir, System.IO.Path.GetFileName(mp));
                CopyDirectoryRecursive(mp, destDir);
                log?.Invoke("تم نسخ مجلد المود إلى اللعبة", destDir);
            }
        }
        GrantFullPermissions(modsDir, log);
        return modsDir;
    }

    public static string SanitizeFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
        {
            if (ch == '\\' || ch == '/' || ch == ':' || ch == '*' || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|')
                sb.Append('_');
            else
                sb.Append(ch);
        }
        string clean = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Game" : clean;
    }

    public static string ExportGameToZip(string gameDir, Action<string, string>? log = null)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string cleanName = SanitizeFileName(System.IO.Path.GetFileName(gameDir) ?? "Game");
        string zipPath = System.IO.Path.Combine(desktop, cleanName + ".zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        log?.Invoke("جاري ضغط مجلد اللعبة إلى ZIP", zipPath);
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (string file in Directory.EnumerateFiles(gameDir, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(System.IO.Path.GetFullPath(file), System.IO.Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase)) continue;
                string rel = System.IO.Path.GetRelativePath(gameDir, file);
                string entryName = System.IO.Path.Combine(cleanName, rel).Replace('\\', '/');
                archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
            }
        }
        log?.Invoke("تم إنشاء ملف ZIP بنجاح", zipPath);
        return zipPath;
    }

    public static void ApplyEnvToStartInfo(ProcessStartInfo psi, string savesDir, string modsDir, string engineType)
    {
        if (psi.UseShellExecute) return;
        string appDataLocal = System.IO.Path.Combine(savesDir, "AppData_Local");
        string appDataRoaming = System.IO.Path.Combine(savesDir, "AppData_Roaming");
        Directory.CreateDirectory(appDataLocal);
        Directory.CreateDirectory(appDataRoaming);

        psi.Environment["LOCALAPPDATA"] = appDataLocal;
        psi.Environment["APPDATA"] = appDataRoaming;
        psi.Environment["LOCAL_GAME_SAVES"] = savesDir;
        psi.Environment["BILHUB_SAVES_DIR"] = savesDir;
        psi.Environment["BILHUB_MODS_DIR"] = modsDir;
        psi.Environment["BILHUB_ENGINE"] = engineType;
        psi.Environment["SAVE_PATH"] = savesDir;
    }

    public static ProcessStartInfo BuildLaunchStartInfo(string targetPath, string workingDir, string savesDir, string modsDir, string engineType, string extraArgs)
    {
        string ext = System.IO.Path.GetExtension(targetPath).ToLowerInvariant();
        ProcessStartInfo psi;

        if (ext == ".py" || ext == ".pyw")
        {
            string pyBin = ext == ".pyw" ? "pythonw" : "python";
            psi = new ProcessStartInfo(pyBin, "\"" + targetPath + "\" " + extraArgs)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false
            };
        }
        else if (ext == ".bat" || ext == ".cmd")
        {
            string args = string.IsNullOrWhiteSpace(extraArgs) ? "/c \"" + targetPath + "\"" : "/c \"\"" + targetPath + "\" " + extraArgs + "\"";
            psi = new ProcessStartInfo("cmd.exe", args)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false
            };
        }
        else if (ext == ".ps1")
        {
            psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + targetPath + "\" " + extraArgs)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false
            };
        }
        else if (ext == ".html" || ext == ".htm")
        {
            psi = new ProcessStartInfo(targetPath)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = true
            };
        }
        else
        {
            string engineArgs = engineType switch
            {
                "محرك Unity" => "-screen-fullscreen 0",
                "محرك Unreal" => "-windowed",
                _ => ""
            };
            string combinedArgs = (engineArgs + " " + extraArgs).Trim();
            psi = new ProcessStartInfo(targetPath, combinedArgs)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false
            };
        }

        ApplyEnvToStartInfo(psi, savesDir, modsDir, engineType);
        return psi;
    }

    public static string DescribeExitCode(int code)
    {
        unchecked
        {
            if (code == (int)0xC0000135)
                return "0xC0000135 (مكتبة DLL مفقودة من مجلد اللعبة)";
            if (code == (int)0xC000007B)
                return "0xC000007B (تعارض معمارية 32/64 بت أو مكتبات DirectX / VC++)";
            if (code == (int)0xC0000005)
                return "0xC0000005 (خطأ وصول للذاكرة داخل اللعبة)";
        }
        return "0x" + code.ToString("X8") + " (" + code + ")";
    }
}

public sealed class MainForm : Form
{
    private readonly EventWaitHandle? _closeExistingEvent;
    private System.Windows.Forms.Timer? _closeSignalWatcher;

    // Refined obsidian-slate gaming palette with cyan/gold accents and clean borders
    private readonly Color _bg = Color.FromArgb(11, 15, 23);
    private readonly Color _panel = Color.FromArgb(17, 24, 39);
    private readonly Color _card = Color.FromArgb(24, 33, 51);
    private readonly Color _cardHover = Color.FromArgb(33, 45, 69);
    private readonly Color _steamBlue = Color.FromArgb(14, 165, 233);
    private readonly Color _steamCyan = Color.FromArgb(56, 189, 248);
    private readonly Color _gold = Color.FromArgb(250, 204, 21);
    private readonly Color _emerald = Color.FromArgb(16, 185, 129);
    private readonly Color _rose = Color.FromArgb(244, 63, 94);
    private readonly Color _border = Color.FromArgb(51, 65, 85);
    private readonly Color _text = Color.FromArgb(248, 250, 252);
    private readonly Color _muted = Color.FromArgb(148, 163, 184);

    private List<GameEntry> _libraryGames = new();
    private List<GameEntry> _filteredLibraryGames = new();
    private GameEntry? _selectedLibraryGame;
    private bool _onlyFavoritesFilter = false;

    private List<GameEntry> _detectedGames = new();
    private List<GameEntry> _filteredDetectedGames = new();
    private GameEntry? _selectedDetectedGame;

    private FileSystemWatcher? _libraryWatcher;
    private System.Windows.Forms.Timer? _debounceRefreshTimer;

    private Panel _mainContent = null!;
    private Panel _viewLibrary = null!;
    private Panel _viewStore = null!;
    private Panel _viewSettings = null!;
    private Panel _viewLog = null!;

    private Button _btnTabLib = null!;
    private Button _btnTabStore = null!;
    private Button _btnTabSettings = null!;
    private Button _btnTabLog = null!;
    private Button _btnFavFilter = null!;

    private TextBox _txtSearchLib = null!;
    private ListBox _lstLibrary = null!;
    private TextBox _txtSearchDetected = null!;
    private ListBox _lstDetected = null!;

    private Panel _libShowcasePanel = null!;
    private Panel _libEmptyPanel = null!;

    private RichTextBox _rtbLog = null!;
    private Label _lblHeroSource = null!;
    private Label _lblHeroTitle = null!;
    private Label _lblHeroPath = null!;
    private Label _lblHeroExe = null!;
    private Label _lblHeroEngine = null!;
    private Label _lblHeroModsCount = null!;
    private Label _lblHeroPlays = null!;
    private Button _btnFavToggle = null!;
    private TextBox _txtGameNotes = null!;

    private Label _lblAddSource = null!;
    private Label _lblAddTitle = null!;
    private Label _lblAddPath = null!;
    private Label _lblAddExe = null!;

    private Label _lblSettingsGameName = null!;
    private Label _lblSettingsGamePath = null!;
    private ComboBox _cmbEngine = null!;
    private TextBox _txtLaunchArgs = null!;
    private CheckBox _chkHighPriority = null!;
    private CheckBox _chkAutoFallback = null!;

    public MainForm(EventWaitHandle? closeExistingEvent = null)
    {
        _closeExistingEvent = closeExistingEvent;
        Text = "بيل هاب قيمز";
        Size = new Size(1260, 780);
        MinimumSize = new Size(1020, 650);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        BackColor = _bg;
        ForeColor = _text;
        Font = new Font("Segoe UI", 9.5f);
        DoubleBuffered = true;

        BuildUi();
        SetupCloseExistingInstanceWatcher();
        SetupLiveLibraryWatcher();
        RefreshAllLists();
        SwitchTab("library");
    }

    private void SetupCloseExistingInstanceWatcher()
    {
        if (_closeExistingEvent == null) return;
        _closeSignalWatcher = new System.Windows.Forms.Timer { Interval = 120 };
        _closeSignalWatcher.Tick += (_, _) =>
        {
            if (_closeExistingEvent.WaitOne(0))
            {
                _closeSignalWatcher.Stop();
                Close();
            }
        };
        _closeSignalWatcher.Start();
    }

    private void SetupLiveLibraryWatcher()
    {
        try
        {
            string root = GameEngine.GetBilhubGamesRoot();
            _debounceRefreshTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _debounceRefreshTimer.Tick += (_, _) =>
            {
                _debounceRefreshTimer.Stop();
                GameEngine.RemoveDeletedGamesFromDb();
                _libraryGames = GameEngine.ScanBilhubLibraryGames();
                ApplyLibraryFilter();
                Log("تم تحديث المكتبة تلقائياً.");
            };

            _libraryWatcher = new FileSystemWatcher(root)
            {
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };

            FileSystemEventHandler onFsChanged = (_, _) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() => { _debounceRefreshTimer?.Stop(); _debounceRefreshTimer?.Start(); });
            };

            RenamedEventHandler onFsRenamed = (_, _) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() => { _debounceRefreshTimer?.Stop(); _debounceRefreshTimer?.Start(); });
            };

            _libraryWatcher.Created += onFsChanged;
            _libraryWatcher.Deleted += onFsChanged;
            _libraryWatcher.Renamed += onFsRenamed;
        }
        catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try
        {
            _closeSignalWatcher?.Dispose();
            _libraryWatcher?.Dispose();
            _debounceRefreshTimer?.Dispose();
        }
        catch { }
        base.OnFormClosed(e);
    }

    private Panel MakeCard(int height, Padding? padding = null)
    {
        var pnl = new Panel
        {
            Dock = DockStyle.Top,
            Height = height,
            BackColor = _card,
            Padding = padding ?? new Padding(18, 14, 18, 14)
        };
        pnl.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, pnl.Width - 1, pnl.Height - 1);
            using var accentPen = new Pen(Color.FromArgb(90, _steamCyan), 2f);
            e.Graphics.DrawLine(accentPen, 1, 1, pnl.Width - 2, 1);
        };
        return pnl;
    }

    private Button MakeButton(string text, EventHandler onClick, Color bg, Color fg, int width = 0, int height = 38, bool bold = true, Color? borderColor = null)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = bg,
            ForeColor = fg,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", bold ? 9.5f : 9f, bold ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            Height = height,
            UseVisualStyleBackColor = false
        };
        if (width > 0) btn.Width = width;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = borderColor ?? _border;
        btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(
            Math.Min(255, bg.R + 18),
            Math.Min(255, bg.G + 18),
            Math.Min(255, bg.B + 24)
        );
        btn.Click += onClick;
        return btn;
    }

    private void BuildUi()
    {
        // 1) Top Steam-style header bar
        var headerBar = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = _panel, Padding = new Padding(22, 0, 22, 0) };
        var lblBrand = new Label
        {
            Text = "بيل هاب قيمز",
            Dock = DockStyle.Right,
            Width = 185,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = _gold
        };
        var lblSub = new Label
        {
            Text = "مشغّل الألعاب وإدارة الحفظ والمودات  •  STEAM SYNC",
            Dock = DockStyle.Left,
            Width = 370,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _steamCyan,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        headerBar.Controls.Add(lblSub);
        headerBar.Controls.Add(lblBrand);

        // 2) Navigation & quick action bar
        var navBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = _bg, Padding = new Padding(16, 8, 16, 8) };

        _btnTabLib = MakeButton("المكتبة", (_, _) => SwitchTab("library"), _steamBlue, Color.White, 118, 36, true, _steamCyan);
        _btnTabStore = MakeButton("المتجر", (_, _) => SwitchTab("store"), _card, _text, 118, 36, true);
        _btnTabSettings = MakeButton("الإعدادات", (_, _) => SwitchTab("settings"), _card, _text, 124, 36, true);
        _btnTabLog = MakeButton("السجل", (_, _) => SwitchTab("log"), _card, _text, 108, 36, true);

        _btnTabLib.Dock = DockStyle.Right;
        _btnTabStore.Dock = DockStyle.Right;
        _btnTabSettings.Dock = DockStyle.Right;
        _btnTabLog.Dock = DockStyle.Right;

        var btnAddZip = MakeButton("+ إضافة ZIP", OnAddGameFromZip, _steamBlue, Color.White, 124, 36, true, _steamCyan);
        var btnChooseFolder = MakeButton("+ مجلد لعبة", OnChooseCustomFolder, _gold, Color.FromArgb(15, 23, 42), 124, 36, true, _gold);
        var btnRunAnyFile = MakeButton("تشغيل ملف", OnLaunchAnyFileOrScript, _emerald, Color.FromArgb(10, 20, 16), 118, 36, true, _emerald);
        var btnRefresh = MakeButton("↻ تحديث", (_, _) => RefreshAllLists(), _card, _text, 96, 36, false);

        btnAddZip.Dock = DockStyle.Left;
        btnChooseFolder.Dock = DockStyle.Left;
        btnRunAnyFile.Dock = DockStyle.Left;
        btnRefresh.Dock = DockStyle.Left;

        navBar.Controls.Add(btnAddZip);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
        navBar.Controls.Add(btnChooseFolder);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
        navBar.Controls.Add(btnRunAnyFile);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
        navBar.Controls.Add(btnRefresh);

        navBar.Controls.Add(_btnTabLog);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        navBar.Controls.Add(_btnTabSettings);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        navBar.Controls.Add(_btnTabStore);
        navBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        navBar.Controls.Add(_btnTabLib);

        _mainContent = new Panel { Dock = DockStyle.Fill, BackColor = _bg, Padding = new Padding(16, 6, 16, 16) };
        BuildLibraryView();
        BuildStoreView();
        BuildSettingsView();
        BuildLogView();

        _mainContent.Controls.Add(_viewLibrary);
        _mainContent.Controls.Add(_viewStore);
        _mainContent.Controls.Add(_viewSettings);
        _mainContent.Controls.Add(_viewLog);

        Controls.Add(_mainContent);
        Controls.Add(navBar);
        Controls.Add(headerBar);
    }

    private void BuildLibraryView()
    {
        _viewLibrary = new Panel { Dock = DockStyle.Fill, BackColor = _bg };

        var sidebar = new Panel { Dock = DockStyle.Right, Width = 315, BackColor = _panel, Padding = new Padding(14) };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, sidebar.Width - 1, sidebar.Height - 1);
        };

        var libHeaderRow = new Panel { Dock = DockStyle.Top, Height = 34 };
        var lblGamesHeader = new Label { Text = "ألعاب المكتبة", Dock = DockStyle.Right, Width = 150, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight };
        _btnFavFilter = MakeButton("★ المفضلة", OnToggleFavoritesFilter, _card, _muted, 110, 30, true);
        _btnFavFilter.Dock = DockStyle.Left;
        libHeaderRow.Controls.Add(_btnFavFilter);
        libHeaderRow.Controls.Add(lblGamesHeader);

        _txtSearchLib = new TextBox { Dock = DockStyle.Top, Height = 32, BackColor = _bg, ForeColor = _text, BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "ابحث عن لعبة..." };
        _txtSearchLib.TextChanged += (_, _) => ApplyLibraryFilter();

        _lstLibrary = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = _card,
            ForeColor = _text,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10.5f),
            ItemHeight = 36,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false
        };
        _lstLibrary.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= _filteredLibraryGames.Count) return;
            var item = _filteredLibraryGames[e.Index];
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using var bgBrush = new SolidBrush(selected ? _steamBlue : _card);
            e.Graphics.FillRectangle(bgBrush, e.Bounds);

            string prefix = item.Favorite ? "★ " : "";
            TextRenderer.DrawText(
                e.Graphics,
                prefix + item.Name,
                new Font(e.Font ?? Font, selected ? FontStyle.Bold : FontStyle.Regular),
                new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 4, e.Bounds.Width - 20, e.Bounds.Height - 8),
                selected ? Color.White : _text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            );
        };
        _lstLibrary.SelectedIndexChanged += (_, _) =>
        {
            int idx = _lstLibrary.SelectedIndex;
            if (idx >= 0 && idx < _filteredLibraryGames.Count)
                SelectLibraryGame(_filteredLibraryGames[idx]);
            else
                ClearLibrarySelection();
        };

        sidebar.Controls.Add(_lstLibrary);
        sidebar.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        sidebar.Controls.Add(_txtSearchLib);
        sidebar.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        sidebar.Controls.Add(libHeaderRow);

        var rightHost = new Panel { Dock = DockStyle.Fill, BackColor = _panel };
        rightHost.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, rightHost.Width - 1, rightHost.Height - 1);
        };

        _libEmptyPanel = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(36) };
        var emptyCard = MakeCard(220, new Padding(24));
        var lblEmptyTitle = new Label { Text = "لم يتم تحديد لعبة", Dock = DockStyle.Top, Height = 36, Font = new Font("Segoe UI", 15.5f, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter };
        var lblEmptyDesc = new Label
        {
            Text = "اختر لعبة من القائمة، أو أضف مجلد لعبة أو ملف ZIP للبدء.",
            Dock = DockStyle.Top,
            Height = 40,
            Font = new Font("Segoe UI", 10f),
            ForeColor = _muted,
            TextAlign = ContentAlignment.MiddleCenter
        };
        var btnGoStore = MakeButton("+ المتجر والإضافة", (_, _) => SwitchTab("store"), _steamBlue, Color.White, 190, 40, true, _steamCyan);
        var btnWrap = new Panel { Dock = DockStyle.Top, Height = 54, Padding = new Padding(0, 8, 0, 0) };
        btnGoStore.Location = new Point((emptyCard.Width - 190) / 2, 8);
        btnWrap.Resize += (_, _) => { btnGoStore.Left = Math.Max(0, (btnWrap.Width - btnGoStore.Width) / 2); };
        btnWrap.Controls.Add(btnGoStore);

        emptyCard.Controls.Add(btnWrap);
        emptyCard.Controls.Add(lblEmptyDesc);
        emptyCard.Controls.Add(lblEmptyTitle);
        _libEmptyPanel.Controls.Add(emptyCard);

        _libShowcasePanel = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Visible = false };

        // Non-overlapping stacked children inside banner (DockStyle.Top with exact heights)
        var banner = new Panel { Dock = DockStyle.Top, Height = 128, BackColor = Color.FromArgb(24, 34, 52), Padding = new Padding(22, 14, 22, 12) };
        _lblHeroSource = new Label { Text = "بيل هاب قيمز", Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = _gold, TextAlign = ContentAlignment.MiddleRight };
        _lblHeroTitle = new Label { Text = "", Dock = DockStyle.Top, Height = 44, Font = new Font("Segoe UI", 21f, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight };
        _lblHeroEngine = new Label { Text = "المحرك: تلقائي (Auto)", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = _steamCyan, TextAlign = ContentAlignment.MiddleRight };
        banner.Controls.Add(_lblHeroEngine);
        banner.Controls.Add(_lblHeroTitle);
        banner.Controls.Add(_lblHeroSource);

        // Action strip right below banner with generous height & clean spacing
        var actionStrip = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = _card, Padding = new Padding(18, 12, 18, 12) };
        var btnPlay = MakeButton("▶  تشغيل (Play)", OnPlayGameDirect, _emerald, Color.FromArgb(10, 20, 16), 175, 40, true, _emerald);
        btnPlay.Dock = DockStyle.Right;

        _btnFavToggle = MakeButton("☆ مفضلة", OnToggleSelectedFavorite, _cardHover, _gold, 102, 38, true);
        _btnFavToggle.Dock = DockStyle.Right;

        var btnAddMods = MakeButton("+ مودات", OnAddModsSelected, _gold, Color.FromArgb(15, 23, 42), 100, 38, true, _gold);
        btnAddMods.Dock = DockStyle.Right;

        var btnOpenGame = MakeButton("مجلد اللعبة", OnOpenGameDir, _cardHover, _text, 102, 38, false);
        btnOpenGame.Dock = DockStyle.Right;

        var btnOpenSaves = MakeButton("الحفظ Saves", OnOpenSavesDir, _cardHover, _text, 104, 38, false);
        btnOpenSaves.Dock = DockStyle.Right;

        var btnOpenMods = MakeButton("المودات Mods", OnOpenModsDir, _cardHover, _text, 104, 38, false);
        btnOpenMods.Dock = DockStyle.Right;

        actionStrip.Controls.Add(btnPlay);
        actionStrip.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        actionStrip.Controls.Add(_btnFavToggle);
        actionStrip.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        actionStrip.Controls.Add(btnAddMods);
        actionStrip.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        actionStrip.Controls.Add(btnOpenGame);
        actionStrip.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        actionStrip.Controls.Add(btnOpenSaves);
        actionStrip.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        actionStrip.Controls.Add(btnOpenMods);

        var infoArea = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(22, 16, 22, 16) };

        // Details card (height 172 so all 5 child rows fit cleanly without clipping)
        var cardDetails = MakeCard(172, new Padding(18, 12, 18, 12));
        var lblPathTitle = new Label { Text = "مسار مجلد اللعبة:", Dock = DockStyle.Top, Height = 20, ForeColor = _muted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _lblHeroPath = new Label { Text = "---", Dock = DockStyle.Top, Height = 24, ForeColor = _steamCyan, Font = new Font("Consolas", 9.5f), TextAlign = ContentAlignment.MiddleLeft };
        var lblExeTitle = new Label { Text = "ملف التشغيل الرئيسي:", Dock = DockStyle.Top, Height = 20, ForeColor = _muted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _lblHeroExe = new Label { Text = "---", Dock = DockStyle.Top, Height = 24, ForeColor = _text, Font = new Font("Consolas", 9.5f), TextAlign = ContentAlignment.MiddleLeft };

        var statsRow = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(0, 6, 0, 0) };
        _lblHeroModsCount = new Label { Text = "عناصر مجلد Mods: 0", Dock = DockStyle.Right, Width = 230, ForeColor = _gold, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _lblHeroPlays = new Label { Text = "مرات التشغيل: 0", Dock = DockStyle.Left, Width = 210, ForeColor = _emerald, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        statsRow.Controls.Add(_lblHeroModsCount);
        statsRow.Controls.Add(_lblHeroPlays);

        cardDetails.Controls.Add(statsRow);
        cardDetails.Controls.Add(_lblHeroExe);
        cardDetails.Controls.Add(lblExeTitle);
        cardDetails.Controls.Add(_lblHeroPath);
        cardDetails.Controls.Add(lblPathTitle);

        // Notes card (height 102 with label + textbox)
        var notesCard = MakeCard(102, new Padding(18, 10, 18, 12));
        var lblNotesTitle = new Label { Text = "ملاحظات اللعبة:", Dock = DockStyle.Top, Height = 22, ForeColor = _muted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _txtGameNotes = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            BackColor = _bg,
            ForeColor = _text,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "اكتب ملاحظاتك أو إعداداتك الخاصة بهذه اللعبة..."
        };
        _txtGameNotes.TextChanged += (_, _) =>
        {
            if (_selectedLibraryGame != null)
            {
                _selectedLibraryGame.Notes = _txtGameNotes.Text;
                GameEngine.UpsertSavedGame(_selectedLibraryGame);
            }
        };
        notesCard.Controls.Add(_txtGameNotes);
        notesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4 });
        notesCard.Controls.Add(lblNotesTitle);

        // Operations buttons row
        var opsRow = new Panel { Dock = DockStyle.Top, Height = 54, Padding = new Padding(0, 12, 0, 0) };
        var btnCleanTrackers = MakeButton("تنظيف التتبع والصلاحيات", OnHardenSelected, _steamBlue, Color.White, 195, 38, true, _steamCyan);
        btnCleanTrackers.Dock = DockStyle.Right;

        var btnZip = MakeButton("تصدير ZIP", OnExportZipSelected, _gold, Color.FromArgb(15, 23, 42), 130, 38, true, _gold);
        btnZip.Dock = DockStyle.Right;

        var btnRemoveGame = MakeButton("إزالة من المكتبة", OnRemoveSelectedFromLibrary, _cardHover, _rose, 145, 38, true, _rose);
        btnRemoveGame.Dock = DockStyle.Left;

        opsRow.Controls.Add(btnCleanTrackers);
        opsRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        opsRow.Controls.Add(btnZip);
        opsRow.Controls.Add(btnRemoveGame);

        infoArea.Controls.Add(opsRow);
        infoArea.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        infoArea.Controls.Add(notesCard);
        infoArea.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        infoArea.Controls.Add(cardDetails);

        _libShowcasePanel.Controls.Add(infoArea);
        _libShowcasePanel.Controls.Add(actionStrip);
        _libShowcasePanel.Controls.Add(banner);

        rightHost.Controls.Add(_libShowcasePanel);
        rightHost.Controls.Add(_libEmptyPanel);

        _viewLibrary.Controls.Add(rightHost);
        _viewLibrary.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 12 });
        _viewLibrary.Controls.Add(sidebar);
    }

    private void BuildStoreView()
    {
        _viewStore = new Panel { Dock = DockStyle.Fill, BackColor = _bg };

        var sidebar = new Panel { Dock = DockStyle.Right, Width = 330, BackColor = _panel, Padding = new Padding(14) };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, sidebar.Width - 1, sidebar.Height - 1);
        };

        var lblHeader = new Label { Text = "الألعاب والمجلدات المكتشفة", Dock = DockStyle.Top, Height = 32, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight };
        _txtSearchDetected = new TextBox { Dock = DockStyle.Top, Height = 32, BackColor = _bg, ForeColor = _text, BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "ابحث عن لعبة أو مجلد..." };
        _txtSearchDetected.TextChanged += (_, _) => ApplyDetectedFilter();

        _lstDetected = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = _card,
            ForeColor = _text,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10f),
            ItemHeight = 38,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false
        };
        _lstDetected.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= _filteredDetectedGames.Count) return;
            var item = _filteredDetectedGames[e.Index];
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using var bgBrush = new SolidBrush(selected ? _steamBlue : (e.Index % 2 == 0 ? _card : Color.FromArgb(22, 30, 47)));
            e.Graphics.FillRectangle(bgBrush, e.Bounds);

            string tag = item.IsSteam ? "◆ [Steam] " : "[" + item.Source + "] ";
            Color textCol = selected ? Color.White : (item.IsSteam ? _steamCyan : _text);
            TextRenderer.DrawText(
                e.Graphics,
                tag + item.Name,
                new Font(e.Font ?? Font, selected || item.IsSteam ? FontStyle.Bold : FontStyle.Regular),
                new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 4, e.Bounds.Width - 20, e.Bounds.Height - 8),
                textCol,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            );
        };
        _lstDetected.SelectedIndexChanged += (_, _) => { int idx = _lstDetected.SelectedIndex; if (idx >= 0 && idx < _filteredDetectedGames.Count) SelectDetectedGame(_filteredDetectedGames[idx]); };

        sidebar.Controls.Add(_lstDetected);
        sidebar.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        sidebar.Controls.Add(_txtSearchDetected);
        sidebar.Controls.Add(lblHeader);

        var rightPane = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(24) };
        rightPane.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, rightPane.Width - 1, rightPane.Height - 1);
        };

        var cardInfo = MakeCard(182, new Padding(20, 14, 20, 14));
        _lblAddSource = new Label { Text = "المصدر: ---", Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = _gold, TextAlign = ContentAlignment.MiddleRight };
        _lblAddTitle = new Label { Text = "اختر لعبة لإضافتها إلى المكتبة", Dock = DockStyle.Top, Height = 36, Font = new Font("Segoe UI", 16.5f, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight };
        var lblSrcPathTitle = new Label { Text = "مسار اللعبة الحالي:", Dock = DockStyle.Top, Height = 20, ForeColor = _muted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _lblAddPath = new Label { Text = "---", Dock = DockStyle.Top, Height = 24, ForeColor = _steamCyan, Font = new Font("Consolas", 9.5f), TextAlign = ContentAlignment.MiddleLeft };
        var lblSrcExeTitle = new Label { Text = "ملف التشغيل:", Dock = DockStyle.Top, Height = 20, ForeColor = _muted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        _lblAddExe = new Label { Text = "---", Dock = DockStyle.Top, Height = 24, ForeColor = _text, Font = new Font("Consolas", 9.5f), TextAlign = ContentAlignment.MiddleLeft };

        cardInfo.Controls.Add(_lblAddExe);
        cardInfo.Controls.Add(lblSrcExeTitle);
        cardInfo.Controls.Add(_lblAddPath);
        cardInfo.Controls.Add(lblSrcPathTitle);
        cardInfo.Controls.Add(_lblAddTitle);
        cardInfo.Controls.Add(_lblAddSource);

        var buttonsPanel = new Panel { Dock = DockStyle.Top, Height = 174, Padding = new Padding(0, 14, 0, 0) };

        var btnAddZipStore = MakeButton(
            "إضافة لعبة من ملف ZIP (فك تلقائي)",
            OnAddGameFromZip,
            _gold, Color.FromArgb(15, 23, 42), 0, 44, true, _gold
        );
        btnAddZipStore.Dock = DockStyle.Top;

        var btnMoveToBilhub = MakeButton(
            "إضافة إلى المكتبة وحذف النسخة الأصلية",
            (_, _) => AddDetectedGameToBilhub(deleteOriginal: true),
            _steamBlue, Color.White, 0, 46, true, _steamCyan
        );
        btnMoveToBilhub.Dock = DockStyle.Top;

        var btnCopyToBilhub = MakeButton(
            "إضافة نسخة إلى المكتبة مع الإبقاء على الأصلية",
            (_, _) => AddDetectedGameToBilhub(deleteOriginal: false),
            _emerald, Color.FromArgb(10, 20, 16), 0, 46, true, _emerald
        );
        btnCopyToBilhub.Dock = DockStyle.Top;

        buttonsPanel.Controls.Add(btnCopyToBilhub);
        buttonsPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        buttonsPanel.Controls.Add(btnMoveToBilhub);
        buttonsPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        buttonsPanel.Controls.Add(btnAddZipStore);

        rightPane.Controls.Add(buttonsPanel);
        rightPane.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        rightPane.Controls.Add(cardInfo);

        _viewStore.Controls.Add(rightPane);
        _viewStore.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 12 });
        _viewStore.Controls.Add(sidebar);
    }

    private void BuildSettingsView()
    {
        _viewSettings = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(24) };
        _viewSettings.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, _viewSettings.Width - 1, _viewSettings.Height - 1);
        };

        var lblHeader = new Label
        {
            Text = "إعدادات اللعبة المحددة",
            Dock = DockStyle.Top,
            Height = 36,
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleRight
        };

        var cardGame = MakeCard(88, new Padding(18, 12, 18, 12));
        _lblSettingsGameName = new Label
        {
            Text = "اللعبة المحددة: لا توجد لعبة محددة",
            Dock = DockStyle.Top,
            Height = 28,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = _gold,
            TextAlign = ContentAlignment.MiddleRight
        };
        _lblSettingsGamePath = new Label
        {
            Text = "المسار: ---",
            Dock = DockStyle.Top,
            Height = 24,
            Font = new Font("Consolas", 9.5f),
            ForeColor = _steamCyan,
            TextAlign = ContentAlignment.MiddleLeft
        };
        cardGame.Controls.Add(_lblSettingsGamePath);
        cardGame.Controls.Add(_lblSettingsGameName);

        var cardOptions = MakeCard(292, new Padding(18, 14, 18, 14));

        var rowEngine = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(0, 0, 0, 6) };
        var lblEngine = new Label { Text = "محرك التشغيل:", Dock = DockStyle.Right, Width = 160, TextAlign = ContentAlignment.MiddleRight, ForeColor = _text };
        _cmbEngine = new ComboBox
        {
            Dock = DockStyle.Right,
            Width = 250,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = _bg,
            ForeColor = _text,
            FlatStyle = FlatStyle.Flat
        };
        _cmbEngine.Items.AddRange(new object[]
        {
            "تلقائي (Auto)",
            "تشغيل مباشر (Native)",
            "محرك Unity",
            "محرك Unreal",
            "محرك Godot",
            "محرك RPG Maker / Web",
            "محرك Python / Ren'Py"
        });
        _cmbEngine.SelectedIndexChanged += (_, _) =>
        {
            if (_selectedLibraryGame != null && _cmbEngine.SelectedItem != null)
            {
                _selectedLibraryGame.EngineType = _cmbEngine.SelectedItem.ToString() ?? "تلقائي (Auto)";
                GameEngine.UpsertSavedGame(_selectedLibraryGame);
                _lblHeroEngine.Text = "المحرك: " + _selectedLibraryGame.EngineType;
            }
        };
        rowEngine.Controls.Add(_cmbEngine);
        rowEngine.Controls.Add(lblEngine);

        var rowArgs = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        var lblArgs = new Label { Text = "وسائط التشغيل (Args):", Dock = DockStyle.Right, Width = 160, TextAlign = ContentAlignment.MiddleRight, ForeColor = _text };
        _txtLaunchArgs = new TextBox
        {
            Dock = DockStyle.Right,
            Width = 340,
            BackColor = _bg,
            ForeColor = _text,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "مثال: -windowed أو اتركه فارغاً"
        };
        _txtLaunchArgs.TextChanged += (_, _) =>
        {
            if (_selectedLibraryGame != null)
            {
                _selectedLibraryGame.LaunchArgs = _txtLaunchArgs.Text;
                GameEngine.UpsertSavedGame(_selectedLibraryGame);
            }
        };
        rowArgs.Controls.Add(_txtLaunchArgs);
        rowArgs.Controls.Add(lblArgs);

        _chkHighPriority = new CheckBox
        {
            Text = "رفع أولوية المعالج للعبة تلقائياً أثناء التشغيل",
            Dock = DockStyle.Top,
            Height = 30,
            Checked = true,
            ForeColor = _emerald,
            Font = new Font("Segoe UI", 9.5f)
        };
        _chkHighPriority.CheckedChanged += (_, _) =>
        {
            if (_selectedLibraryGame != null)
            {
                _selectedLibraryGame.HighPriority = _chkHighPriority.Checked;
                GameEngine.UpsertSavedGame(_selectedLibraryGame);
            }
        };

        _chkAutoFallback = new CheckBox
        {
            Text = "البحث التلقائي عن ملف تشغيل بديل داخل المجلد إذا فشل الملف الأساسي",
            Dock = DockStyle.Top,
            Height = 30,
            Checked = true,
            ForeColor = _text,
            Font = new Font("Segoe UI", 9.5f)
        };
        _chkAutoFallback.CheckedChanged += (_, _) =>
        {
            if (_selectedLibraryGame != null)
            {
                _selectedLibraryGame.AutoFallbackSearch = _chkAutoFallback.Checked;
                GameEngine.UpsertSavedGame(_selectedLibraryGame);
            }
        };

        var buttonsRow = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(0, 14, 0, 0) };
        var btnStripSteam = MakeButton("تنظيف التتبع والصلاحيات", OnHardenSelected, _steamBlue, Color.White, 200, 38, true, _steamCyan);
        btnStripSteam.Dock = DockStyle.Right;

        var btnAddModsSettings = MakeButton("+ إضافة مودات", OnAddModsSelected, _gold, Color.FromArgb(15, 23, 42), 145, 38, true, _gold);
        btnAddModsSettings.Dock = DockStyle.Right;

        var btnExportZipSettings = MakeButton("تصدير ZIP", OnExportZipSelected, _cardHover, _text, 135, 38, true);
        btnExportZipSettings.Dock = DockStyle.Right;

        buttonsRow.Controls.Add(btnStripSteam);
        buttonsRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        buttonsRow.Controls.Add(btnAddModsSettings);
        buttonsRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        buttonsRow.Controls.Add(btnExportZipSettings);

        cardOptions.Controls.Add(buttonsRow);
        cardOptions.Controls.Add(_chkAutoFallback);
        cardOptions.Controls.Add(_chkHighPriority);
        cardOptions.Controls.Add(rowArgs);
        cardOptions.Controls.Add(rowEngine);

        _viewSettings.Controls.Add(cardOptions);
        _viewSettings.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        _viewSettings.Controls.Add(cardGame);
        _viewSettings.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        _viewSettings.Controls.Add(lblHeader);
    }

    private void BuildLogView()
    {
        _viewLog = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(20) };
        _viewLog.Paint += (_, e) =>
        {
            using var pen = new Pen(_border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, _viewLog.Width - 1, _viewLog.Height - 1);
        };

        var topRow = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        var lblLogTitle = new Label { Text = "سجل العمليات", Dock = DockStyle.Right, Width = 180, Font = new Font("Segoe UI", 11f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
        var btnClear = MakeButton("مسح السجل", (_, _) => _rtbLog.Clear(), _cardHover, _text, 115, 32, false);
        btnClear.Dock = DockStyle.Left;
        topRow.Controls.Add(lblLogTitle);
        topRow.Controls.Add(btnClear);

        _rtbLog = new RichTextBox { Dock = DockStyle.Fill, BackColor = _bg, ForeColor = _text, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f) };
        _viewLog.Controls.Add(_rtbLog);
        _viewLog.Controls.Add(topRow);
    }

    private void SwitchTab(string tab)
    {
        _viewLibrary.Visible = tab == "library";
        _viewStore.Visible = tab == "store";
        _viewSettings.Visible = tab == "settings";
        _viewLog.Visible = tab == "log";

        _btnTabLib.BackColor = tab == "library" ? _steamBlue : _card;
        _btnTabStore.BackColor = tab == "store" ? _steamBlue : _card;
        _btnTabSettings.BackColor = tab == "settings" ? _steamBlue : _card;
        _btnTabLog.BackColor = tab == "log" ? _steamBlue : _card;

        SyncSelectedGameUi();
    }

    private void Log(string arMessage, string enDetail = "")
    {
        if (_rtbLog.InvokeRequired) { _rtbLog.Invoke(() => Log(arMessage, enDetail)); return; }
        _rtbLog.SelectionStart = _rtbLog.TextLength;
        _rtbLog.SelectionAlignment = HorizontalAlignment.Right;
        _rtbLog.SelectionColor = _text;
        _rtbLog.AppendText("• " + arMessage + "\n");
        if (!string.IsNullOrWhiteSpace(enDetail))
        {
            _rtbLog.SelectionStart = _rtbLog.TextLength;
            _rtbLog.SelectionAlignment = HorizontalAlignment.Left;
            _rtbLog.SelectionColor = _steamCyan;
            _rtbLog.AppendText(enDetail + "\n");
        }
        _rtbLog.SelectionAlignment = HorizontalAlignment.Right;
        _rtbLog.ScrollToCaret();
    }

    private void RefreshAllLists()
    {
        _libraryGames = GameEngine.ScanBilhubLibraryGames();
        _detectedGames = GameEngine.ScanLocalFoldersForImport();
        ApplyLibraryFilter();
        ApplyDetectedFilter();
        Log("تم تحديث القوائم (" + _libraryGames.Count + " في المكتبة | " + _detectedGames.Count + " في المتجر)");
    }

    private void ClearLibrarySelection()
    {
        _selectedLibraryGame = null;
        _libShowcasePanel.Visible = false;
        _libEmptyPanel.Visible = true;
        SyncSelectedGameUi();
    }

    private void OnToggleFavoritesFilter(object? sender, EventArgs e)
    {
        _onlyFavoritesFilter = !_onlyFavoritesFilter;
        _btnFavFilter.BackColor = _onlyFavoritesFilter ? _gold : _card;
        _btnFavFilter.ForeColor = _onlyFavoritesFilter ? Color.FromArgb(15, 23, 42) : _muted;
        ApplyLibraryFilter();
    }

    private void OnToggleSelectedFavorite(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        _selectedLibraryGame.Favorite = !_selectedLibraryGame.Favorite;
        GameEngine.UpsertSavedGame(_selectedLibraryGame);
        UpdateFavoriteButtonLabel();
        _lstLibrary.Invalidate();
    }

    private void UpdateFavoriteButtonLabel()
    {
        if (_selectedLibraryGame == null) return;
        _btnFavToggle.Text = _selectedLibraryGame.Favorite ? "★ مفضلة" : "☆ مفضلة";
    }

    private void ApplyLibraryFilter()
    {
        string q = _txtSearchLib.Text.Trim();
        var baseList = _libraryGames.AsEnumerable();
        if (_onlyFavoritesFilter)
            baseList = baseList.Where(g => g.Favorite);
        if (!string.IsNullOrWhiteSpace(q))
            baseList = baseList.Where(g => g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || g.Path.Contains(q, StringComparison.OrdinalIgnoreCase));

        _filteredLibraryGames = baseList.ToList();

        _lstLibrary.Items.Clear();
        foreach (var g in _filteredLibraryGames)
            _lstLibrary.Items.Add(g.Name);

        if (_filteredLibraryGames.Count > 0)
        {
            _lstLibrary.SelectedIndex = 0;
            SelectLibraryGame(_filteredLibraryGames[0]);
        }
        else
        {
            ClearLibrarySelection();
        }
    }

    private void ApplyDetectedFilter()
    {
        string q = _txtSearchDetected.Text.Trim();
        _filteredDetectedGames = string.IsNullOrWhiteSpace(q)
            ? new List<GameEntry>(_detectedGames)
            : _detectedGames.Where(g => g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || g.Source.Contains(q, StringComparison.OrdinalIgnoreCase) || g.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        _lstDetected.Items.Clear();
        foreach (var g in _filteredDetectedGames)
            _lstDetected.Items.Add("[" + g.Source + "] " + g.Name);

        if (_filteredDetectedGames.Count > 0)
        {
            _lstDetected.SelectedIndex = 0;
            SelectDetectedGame(_filteredDetectedGames[0]);
        }
        else
        {
            _selectedDetectedGame = null;
            _lblAddSource.Text = "المصدر: ---";
            _lblAddTitle.Text = "لم يتم العثور على ألعاب إضافية";
            _lblAddPath.Text = "---";
            _lblAddExe.Text = "---";
        }
    }

    private int CountInstalledMods(string gameDir)
    {
        try
        {
            string modsDir = System.IO.Path.Combine(gameDir, "Mods");
            if (!Directory.Exists(modsDir)) return 0;
            return Directory.EnumerateFileSystemEntries(modsDir).Count();
        }
        catch { return 0; }
    }

    private void SyncSelectedGameUi()
    {
        if (_selectedLibraryGame == null)
        {
            _lblSettingsGameName.Text = "اللعبة المحددة: لا توجد لعبة محددة";
            _lblSettingsGamePath.Text = "المسار: ---";
            return;
        }
        _lblSettingsGameName.Text = "اللعبة المحددة: " + _selectedLibraryGame.Name;
        _lblSettingsGamePath.Text = _selectedLibraryGame.Path;
        _chkHighPriority.Checked = _selectedLibraryGame.HighPriority;
        _chkAutoFallback.Checked = _selectedLibraryGame.AutoFallbackSearch;
        _txtLaunchArgs.Text = _selectedLibraryGame.LaunchArgs;
        _txtGameNotes.Text = _selectedLibraryGame.Notes;
        _lblHeroModsCount.Text = "عناصر مجلد Mods: " + CountInstalledMods(_selectedLibraryGame.Path);
        _lblHeroPlays.Text = "مرات التشغيل: " + _selectedLibraryGame.PlayCount;
        UpdateFavoriteButtonLabel();

        string eng = string.IsNullOrWhiteSpace(_selectedLibraryGame.EngineType) ? "تلقائي (Auto)" : _selectedLibraryGame.EngineType;
        int idx = _cmbEngine.Items.IndexOf(eng);
        _cmbEngine.SelectedIndex = idx >= 0 ? idx : 0;
        _lblHeroEngine.Text = "المحرك: " + (_cmbEngine.SelectedItem?.ToString() ?? eng);
    }

    private void SelectLibraryGame(GameEntry game)
    {
        _selectedLibraryGame = game;
        _libEmptyPanel.Visible = false;
        _libShowcasePanel.Visible = true;
        _lblHeroSource.Text = "بيل هاب قيمز";
        _lblHeroTitle.Text = game.Name;
        _lblHeroPath.Text = game.Path;
        _lblHeroExe.Text = string.IsNullOrWhiteSpace(game.Exe) ? "---" : game.Exe;
        SyncSelectedGameUi();
    }

    private void SelectDetectedGame(GameEntry game)
    {
        _selectedDetectedGame = game;
        _lblAddSource.Text = "المصدر: " + game.Source;
        _lblAddTitle.Text = game.Name;
        _lblAddPath.Text = game.Path;
        _lblAddExe.Text = string.IsNullOrWhiteSpace(game.Exe) ? "---" : game.Exe;
    }

    private async void OnPlayGameDirect(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        var game = _selectedLibraryGame;

        GameEngine.HardenAndCleanGameDirectory(game.Path, Log);
        var (savesDir, modsDir) = GameEngine.PrepareSavesAndMods(game.Path, Log);

        string primaryExe = game.Exe;
        if (string.IsNullOrWhiteSpace(primaryExe) || !File.Exists(primaryExe))
            primaryExe = GameEngine.PickMainExe(game.Path);

        if (string.IsNullOrWhiteSpace(primaryExe) || !File.Exists(primaryExe))
        {
            MessageBox.Show("لم يتم العثور على ملف تشغيل صالح داخل مجلد اللعبة.", "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var candidates = new List<string> { primaryExe };
        if (game.AutoFallbackSearch)
        {
            foreach (var c in GameEngine.FindAllLaunchableCandidates(game.Path))
                if (!candidates.Contains(c, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(c);
        }

        string effectiveEngine = string.Equals(game.EngineType, "تلقائي (Auto)", StringComparison.OrdinalIgnoreCase)
            ? GameEngine.DetectEngineName(game.Path)
            : game.EngineType;

        Log("تشغيل اللعبة (" + effectiveEngine + "): " + game.Name, primaryExe);

        foreach (string candidate in candidates)
        {
            var psi = GameEngine.BuildLaunchStartInfo(candidate, game.Path, savesDir, modsDir, effectiveEngine, game.LaunchArgs);
            Process? proc = null;
            try
            {
                proc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log("فشل تشغيل الملف: " + System.IO.Path.GetFileName(candidate), ex.Message);
                continue;
            }

            if (proc == null) continue;

            if (game.HighPriority && !psi.UseShellExecute)
            {
                try
                {
                    if (!proc.HasExited)
                        NativeProcessTools.SetPriorityClass(proc.Handle, NativeProcessTools.ABOVE_NORMAL_PRIORITY_CLASS);
                }
                catch { }
            }

            game.PlayCount++;
            GameEngine.UpsertSavedGame(game);
            _lblHeroPlays.Text = "مرات التشغيل: " + game.PlayCount;

            if (psi.UseShellExecute)
            {
                Log("تم إرسال أمر التشغيل للنظام بنجاح", candidate);
                return;
            }

            await Task.Run(async () =>
            {
                await Task.Delay(1400);
                if (proc.HasExited)
                {
                    int code = proc.ExitCode;
                    string desc = GameEngine.DescribeExitCode(code);
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(() => Log("إغلاق اللعبة — " + desc, candidate));
                }
                else
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(() => Log("اللعبة قيد التشغيل الآن", game.Name));
                }
            });

            if (!proc.HasExited)
                return;
        }
    }

    private void OnAddGameFromZip(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "اختر ملف ZIP للعبة ليتم فك ضغطه وإضافته إلى المكتبة",
            Filter = "ZIP Archive (*.zip)|*.zip|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;

        SwitchTab("log");
        try
        {
            string gameDir = GameEngine.ExtractZipIntoBilhubLibrary(ofd.FileName, Log);
            string exe = GameEngine.PickMainExe(gameDir);

            var entry = new GameEntry
            {
                Name = System.IO.Path.GetFileName(gameDir) ?? "ZipGame",
                Path = gameDir,
                Exe = exe,
                EngineType = "تلقائي (Auto)",
                Source = "بيل هاب قيمز",
                IsSteam = false
            };
            GameEngine.UpsertSavedGame(entry);

            RefreshAllLists();
            SwitchTab("library");
            int idx = _filteredLibraryGames.FindIndex(g => string.Equals(g.Path, gameDir, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _lstLibrary.SelectedIndex = idx;
                SelectLibraryGame(_filteredLibraryGames[idx]);
            }

            MessageBox.Show("تم فك ضغط ملف ZIP وإضافة اللعبة إلى المكتبة بنجاح:\n" + gameDir, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log("فشل فك ضغط ملف ZIP", ex.Message);
            MessageBox.Show(ex.Message, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnLaunchAnyFileOrScript(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "اختر ملف تشغيل لعبة أو سكربت (.exe, .bat, .cmd, .py, .html, .zip)",
            Filter = "All Supported (*.exe;*.bat;*.cmd;*.py;*.html;*.zip)|*.exe;*.bat;*.cmd;*.py;*.html;*.zip|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;

        string target = ofd.FileName;
        if (string.Equals(System.IO.Path.GetExtension(target), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            string extractedDir = GameEngine.ExtractZipIntoBilhubLibrary(target, Log);
            string exe = GameEngine.PickMainExe(extractedDir);
            if (!string.IsNullOrWhiteSpace(exe))
            {
                var (sDir, mDir) = GameEngine.PrepareSavesAndMods(extractedDir, Log);
                var psiZip = GameEngine.BuildLaunchStartInfo(exe, extractedDir, sDir, mDir, GameEngine.DetectEngineName(extractedDir), "");
                Process.Start(psiZip);
            }
            RefreshAllLists();
            return;
        }

        string dir = System.IO.Path.GetDirectoryName(target) ?? GameEngine.GetBilhubGamesRoot();
        var (savesDir, modsDir) = GameEngine.PrepareSavesAndMods(dir, Log);
        string engine = GameEngine.DetectEngineName(dir);
        var psi = GameEngine.BuildLaunchStartInfo(target, dir, savesDir, modsDir, engine, "");

        try
        {
            Process.Start(psi);
            Log("تم تشغيل الملف/السكربت بنجاح: " + System.IO.Path.GetFileName(target), target);
        }
        catch (Exception ex)
        {
            Log("فشل تشغيل الملف", ex.Message);
            MessageBox.Show(ex.Message, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenGameDir(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame != null && Directory.Exists(_selectedLibraryGame.Path))
            Process.Start(new ProcessStartInfo("explorer.exe", _selectedLibraryGame.Path) { UseShellExecute = true });
    }

    private void OnOpenSavesDir(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        var (savesDir, _) = GameEngine.PrepareSavesAndMods(_selectedLibraryGame.Path, Log);
        Process.Start(new ProcessStartInfo("explorer.exe", savesDir) { UseShellExecute = true });
    }

    private void OnOpenModsDir(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        var (_, modsDir) = GameEngine.PrepareSavesAndMods(_selectedLibraryGame.Path, Log);
        Process.Start(new ProcessStartInfo("explorer.exe", modsDir) { UseShellExecute = true });
    }

    private void AddDetectedGameToBilhub(bool deleteOriginal)
    {
        if (_selectedDetectedGame == null)
        {
            MessageBox.Show("اختر لعبة من القائمة أولاً.", "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SwitchTab("log");
        string srcDir = _selectedDetectedGame.Path;
        string folderName = System.IO.Path.GetFileName(srcDir.TrimEnd('\\', '/')) ?? _selectedDetectedGame.Name;
        string bilhubDest = System.IO.Path.Combine(GameEngine.GetBilhubGamesRoot(), folderName);

        try
        {
            GameEngine.CopyGameFilesToBilhubNamedFolder(srcDir, bilhubDest, Log);
            var (savesDir, modsDir) = GameEngine.PrepareSavesAndMods(bilhubDest, Log);

            string mainExe = GameEngine.PickMainExe(bilhubDest);
            if (string.IsNullOrWhiteSpace(mainExe) || !File.Exists(mainExe))
            {
                using var ofd = new OpenFileDialog { Title = "اختر ملف تشغيل اللعبة", InitialDirectory = bilhubDest, Filter = "All files (*.*)|*.*" };
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                mainExe = ofd.FileName;
            }

            var addedEntry = new GameEntry
            {
                Name = folderName,
                Path = bilhubDest,
                Exe = mainExe,
                EngineType = "تلقائي (Auto)",
                Source = "بيل هاب قيمز",
                IsSteam = false
            };
            GameEngine.UpsertSavedGame(addedEntry);

            if (deleteOriginal)
            {
                string fullSrc = System.IO.Path.GetFullPath(srcDir).TrimEnd('\\', '/');
                string fullDst = System.IO.Path.GetFullPath(bilhubDest).TrimEnd('\\', '/');
                if (!string.Equals(fullSrc, fullDst, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullSrc))
                {
                    Log("حذف النسخة الأصلية والإبقاء على نسخة بيل هاب قيمز", fullSrc);
                    GameEngine.DeleteDirectorySafe(fullSrc);
                }
            }

            RefreshAllLists();
            SwitchTab("library");
            int idx = _filteredLibraryGames.FindIndex(g => string.Equals(g.Path, bilhubDest, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _lstLibrary.SelectedIndex = idx;
                SelectLibraryGame(_filteredLibraryGames[idx]);
            }

            MessageBox.Show("تمت إضافة اللعبة إلى المكتبة بنجاح:\n" + bilhubDest + "\n\nSaves: " + savesDir + "\nMods: " + modsDir, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log("حدث خطأ أثناء إضافة اللعبة", ex.Message);
            MessageBox.Show(ex.Message, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnChooseCustomFolder(object? sender, EventArgs e)
    {
        using var fbd = new FolderBrowserDialog { Description = "اختر مجلد اللعبة", UseDescriptionForTitle = true };
        if (fbd.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(fbd.SelectedPath)) return;

        string dir = fbd.SelectedPath;
        string folderName = System.IO.Path.GetFileName(dir.TrimEnd('\\', '/')) ?? "Game";
        string bilhubDest = System.IO.Path.Combine(GameEngine.GetBilhubGamesRoot(), folderName);

        SwitchTab("log");
        GameEngine.CopyGameFilesToBilhubNamedFolder(dir, bilhubDest, Log);
        GameEngine.PrepareSavesAndMods(bilhubDest, Log);

        string exe = GameEngine.PickMainExe(bilhubDest);
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            using var ofd = new OpenFileDialog { Title = "اختر ملف تشغيل اللعبة", InitialDirectory = bilhubDest, Filter = "All files (*.*)|*.*" };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            exe = ofd.FileName;
        }

        var entry = new GameEntry
        {
            Name = folderName,
            Path = bilhubDest,
            Exe = exe,
            EngineType = "تلقائي (Auto)",
            Source = "بيل هاب قيمز",
            IsSteam = false
        };
        GameEngine.UpsertSavedGame(entry);
        RefreshAllLists();
        SwitchTab("library");
        int idx = _filteredLibraryGames.FindIndex(g => string.Equals(g.Path, bilhubDest, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            _lstLibrary.SelectedIndex = idx;
            SelectLibraryGame(_filteredLibraryGames[idx]);
        }
    }

    private void OnRemoveSelectedFromLibrary(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        var game = _selectedLibraryGame;
        var res = MessageBox.Show(
            "هل تريد إزالة «" + game.Name + "» من قائمة المكتبة؟",
            "بيل هاب قيمز",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question
        );
        if (res != DialogResult.Yes) return;

        GameEngine.RemoveSavedGameByPath(game.Path);
        _libraryGames.RemoveAll(g => string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase));
        ApplyLibraryFilter();
        Log("تمت إزالة اللعبة من قائمة المكتبة: " + game.Name);
    }

    private void OnHardenSelected(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        SwitchTab("log");
        int removed = GameEngine.HardenAndCleanGameDirectory(_selectedLibraryGame.Path, Log);
        MessageBox.Show("تم تنظيف " + removed + " عنصر تتبع وضبط صلاحيات المجلد.", "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnAddModsSelected(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        using var ofd = new OpenFileDialog
        {
            Title = "اختر ملفات المودات أو أرشيف ZIP",
            Multiselect = true,
            Filter = "Mods & ZIP (*.zip;*.pak;*.dll;*.json;*.lua;*.mod)|*.zip;*.pak;*.dll;*.json;*.lua;*.mod|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || ofd.FileNames.Length == 0) return;
        SwitchTab("log");
        string modsDir = GameEngine.InstallMods(_selectedLibraryGame.Path, ofd.FileNames, Log);
        SyncSelectedGameUi();
        MessageBox.Show("تم تركيب المودات في:\n" + modsDir, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnExportZipSelected(object? sender, EventArgs e)
    {
        if (_selectedLibraryGame == null) return;
        SwitchTab("log");
        try
        {
            string zipPath = GameEngine.ExportGameToZip(_selectedLibraryGame.Path, Log);
            MessageBox.Show("تم تصدير ملف ZIP:\n" + zipPath, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { Log("فشل تصدير ZIP", ex.Message); MessageBox.Show(ex.Message, "بيل هاب قيمز", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
