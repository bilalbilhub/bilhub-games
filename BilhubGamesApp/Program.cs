using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace BilhubGamesApp;

internal sealed class GameItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Unknown Game";
    public string Source { get; set; } = "Local"; // Steam, Rockstar, Delisted Steam, Smart Store, Local
    public string Platform { get; set; } = "PC / Steam";
    public string FolderPath { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string SteamAppId { get; set; } = "";
    public bool IsInstalled { get; set; }
    public bool InStore { get; set; }
    public bool KeepInSteam { get; set; }
    public bool IsDelistedFromSteam { get; set; }
    public string LastPlayed { get; set; } = "Never";
    public int PlayMinutes { get; set; }
    public string SizeLabel { get; set; } = "500 MB";
    public string Category { get; set; } = "UNCATEGORIZED";
    public string PriceLabel { get; set; } = "FREE";
    public string RatingLabel { get; set; } = "Very Positive";
    public string Tagline { get; set; } = "Ready in Bilhub Steam-style launcher";
    public string SmartNote { get; set; } = "Smart engine ready";
}

internal sealed class LauncherSettings
{
    public bool LowSpecMode { get; set; } = true;
    public bool AutoCleanTemp { get; set; } = true;
    public bool UseSteamProtocolWhenAvailable { get; set; } = true;
    public string EngineMode { get; set; } = "Bilhub Smart Engine v2.4 (Fast Sync + Local Build)";
    public string ActiveAddonProfile { get; set; } = "FPS Boost + Mod Guard + Auto Backup";
}

internal sealed class SaveData
{
    public List<GameItem> Library { get; set; } = new();
    public List<GameItem> CustomStoreItems { get; set; } = new();
    public List<string> RecentLog { get; set; } = new();
    public LauncherSettings Settings { get; set; } = new();
    public string Username { get; set; } = "BILALROBLOX";
}

internal static class VisualEngine
{
    public static Icon GetAppExeIcon()
    {
        try
        {
            string? exePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return (Icon)extracted.Clone();
            }
        }
        catch { }

        return CreateFallbackIcon();
    }

    public static Icon ExtractIconForFileOrDefault(string? filePath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                var ext = Icon.ExtractAssociatedIcon(filePath);
                if (ext != null) return (Icon)ext.Clone();
            }
        }
        catch { }
        return GetAppExeIcon();
    }

    private static Icon CreateFallbackIcon()
    {
        using var bmp = new Bitmap(64, 64);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var grad = new LinearGradientBrush(
            new Rectangle(0, 0, 64, 64),
            Color.FromArgb(26, 159, 255),
            Color.FromArgb(20, 24, 32),
            45f
        );
        g.FillEllipse(grad, 4, 4, 56, 56);
        using var pen = new Pen(Color.FromArgb(102, 192, 244), 3);
        g.DrawEllipse(pen, 4, 4, 56, 56);
        using var fnt = new Font("Segoe UI", 22, FontStyle.Bold);
        using var br = new SolidBrush(Color.White);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("B", fnt, br, new RectangleF(0, 2, 64, 64), sf);
        return Icon.FromHandle(bmp.GetHicon());
    }

    public static (Color Dominant, Color Accent) ExtractDominantColors(Image? img)
    {
        if (img == null)
            return (Color.FromArgb(27, 40, 56), Color.FromArgb(26, 159, 255));

        try
        {
            using var small = new Bitmap(img, new Size(16, 16));
            long rSum = 0, gSum = 0, bSum = 0, count = 0;
            for (int y = 0; y < small.Height; y++)
            {
                for (int x = 0; x < small.Width; x++)
                {
                    Color c = small.GetPixel(x, y);
                    if (c.A < 30) continue;
                    rSum += c.R;
                    gSum += c.G;
                    bSum += c.B;
                    count++;
                }
            }
            if (count > 0)
            {
                int r = (int)(rSum / count);
                int g = (int)(gSum / count);
                int b = (int)(bSum / count);
                var dom = Color.FromArgb(Math.Clamp(r / 2 + 16, 18, 90), Math.Clamp(g / 2 + 22, 24, 100), Math.Clamp(b / 2 + 32, 32, 120));
                var acc = Color.FromArgb(Math.Clamp(r + 45, 50, 255), Math.Clamp(g + 45, 90, 255), Math.Clamp(b + 45, 130, 255));
                return (dom, acc);
            }
        }
        catch { }

        return (Color.FromArgb(27, 40, 56), Color.FromArgb(26, 159, 255));
    }

    public static Bitmap BuildAnimatedHeroBanner(
        int width,
        int height,
        string badgeText,
        string title,
        string subtitle,
        Image? iconImage,
        double phase,
        float slideOffsetX
    )
    {
        int w = Math.Max(400, width);
        int h = Math.Max(140, height);
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var (dom, acc) = ExtractDominantColors(iconImage);

        // Animated gradient shift
        float wave = (float)((Math.Sin(phase) + 1.0) * 0.5);
        int r1 = Math.Clamp(dom.R + (int)(wave * 18), 15, 110);
        int g1 = Math.Clamp(dom.G + (int)(wave * 24), 20, 125);
        int b1 = Math.Clamp(dom.B + (int)(wave * 32), 28, 150);

        using var bgBrush = new LinearGradientBrush(
            new Rectangle(0, 0, w, h),
            Color.FromArgb(r1, g1, b1),
            Color.FromArgb(15, 19, 27),
            (float)(10.0 + Math.Sin(phase * 0.7) * 8.0)
        );
        g.FillRectangle(bgBrush, 0, 0, w, h);

        // Moving luminous orbs inspired by Steam + EXE icon palette
        float orb1X = (float)(w - 280 + Math.Cos(phase * 1.1) * 42);
        float orb1Y = (float)(-55 + Math.Sin(phase * 1.4) * 24);
        using var orb1 = new SolidBrush(Color.FromArgb(56, acc));
        g.FillEllipse(orb1, orb1X, orb1Y, 340, 260);

        float orb2X = (float)(160 + Math.Sin(phase * 0.9) * 55);
        float orb2Y = (float)(h - 110 + Math.Cos(phase * 1.2) * 18);
        using var orb2 = new SolidBrush(Color.FromArgb(40, Color.FromArgb(102, 192, 244)));
        g.FillEllipse(orb2, orb2X, orb2Y, 300, 190);

        // Animated scan / light sweep beam
        int sweepX = (int)(((phase % (Math.PI * 2)) / (Math.PI * 2)) * (w + 260)) - 130;
        using var sweepBrush = new LinearGradientBrush(
            new Rectangle(sweepX, 0, 130, h),
            Color.FromArgb(0, acc),
            Color.FromArgb(34, Color.White),
            0f
        );
        g.FillRectangle(sweepBrush, sweepX, 0, 130, h);

        // Subtle grid lines
        using var gridPen = new Pen(Color.FromArgb(16, 255, 255, 255), 1);
        for (int x = 0; x < w; x += 52)
            g.DrawLine(gridPen, x, 0, x, h);
        for (int y = 0; y < h; y += 52)
            g.DrawLine(gridPen, 0, y, w, y);

        float shift = slideOffsetX;

        // Icon badge on left with gentle pulse
        if (iconImage != null)
        {
            float pulse = (float)(Math.Sin(phase * 2.2) * 2.5);
            var badgeRect = new RectangleF(32 + shift, 36 + pulse * 0.4f, 114, 114);
            using var badgeBg = new SolidBrush(Color.FromArgb(190, 13, 17, 24));
            using var badgeBorder = new Pen(Color.FromArgb(185, acc), 2.2f);
            FillRoundedRect(g, badgeBg, badgeRect, 14);
            DrawRoundedRect(g, badgeBorder, badgeRect, 14);
            g.DrawImage(iconImage, new RectangleF(49 + shift, 53 + pulse * 0.4f, 80, 80));
        }

        float textX = 166 + shift;
        using var pillFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var titleFont = new Font("Segoe UI", 23f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 10.5f, FontStyle.Regular);

        var pillRect = new RectangleF(textX, 36, Math.Min(340, w - textX - 30), 24);
        using var pillBg = new SolidBrush(Color.FromArgb(72, acc));
        FillRoundedRect(g, pillBg, pillRect, 5);
        using var pillFg = new SolidBrush(Color.FromArgb(205, 236, 255));
        g.DrawString(badgeText, pillFont, pillFg, pillRect.X + 10, pillRect.Y + 4);

        using var titleFg = new SolidBrush(Color.White);
        g.DrawString(title, titleFont, titleFg, new RectangleF(textX, 66, Math.Max(200, w - textX - 28), 48));

        using var subFg = new SolidBrush(Color.FromArgb(220, 230, 240));
        g.DrawString(subtitle, subFont, subFg, new RectangleF(textX, 118, Math.Max(200, w - textX - 28), 46));

        // Bottom fade & animated energy bar
        using var bottomFade = new LinearGradientBrush(
            new Rectangle(0, h - 38, w, 38),
            Color.FromArgb(0, 23, 26, 33),
            Color.FromArgb(240, 23, 26, 33),
            90f
        );
        g.FillRectangle(bottomFade, 0, h - 38, w, 38);

        int barW = (int)(w * (0.28 + 0.14 * ((Math.Sin(phase * 1.5) + 1.0) * 0.5)));
        using var barBrush = new SolidBrush(Color.FromArgb(215, acc));
        g.FillRectangle(barBrush, 0, h - 3, barW, 3);

        return bmp;
    }

    public static void FillRoundedRect(Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = MakeRoundedPath(rect, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRect(Graphics g, Pen pen, RectangleF rect, float radius)
    {
        using var path = MakeRoundedPath(rect, radius);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath MakeRoundedPath(RectangleF bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        if (d <= 0 || bounds.Width < d || bounds.Height < d)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal static class DataAndCatalogService
{
    private static readonly HashSet<string> IgnoredSteamFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Steamworks Shared",
        "Steam Controller Configs",
        "SteamVR",
        "Proton Experimental",
        "Proton Hotfix"
    };

    private static readonly string[] IgnoredNamePrefixes =
    {
        "BilhubGames",
        "bilhub-games",
        "bilhub_games",
        "dist_"
    };

    public static string GetDataDir()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BilhubGames"
        );
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static SaveData LoadSave()
    {
        string file = Path.Combine(GetDataDir(), "steam_library_v2.json");
        if (File.Exists(file))
        {
            try
            {
                var s = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(file, Encoding.UTF8));
                if (s != null) return s;
            }
            catch { }
        }

        return new SaveData
        {
            Username = (Environment.UserName ?? "BILALROBLOX").ToUpperInvariant(),
            RecentLog = new List<string>
            {
                "EXE icon synced as launcher badge & animated backdrop",
                "Store includes Steam, Rockstar & Delisted Steam titles",
                "SETTINGS & Engine add-ons ready"
            }
        };
    }

    public static void Save(SaveData data)
    {
        try
        {
            string file = Path.Combine(GetDataDir(), "steam_library_v2.json");
            File.WriteAllText(file, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch { }
    }

    public static List<GameItem> ScanLocalGames()
    {
        var items = new List<GameItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var commonDir in GetSteamCommonDirs())
        {
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(commonDir).OrderBy(Path.GetFileName))
                {
                    string folderName = Path.GetFileName(dir) ?? "";
                    if (string.IsNullOrWhiteSpace(folderName) || folderName.StartsWith(".")) continue;
                    if (IgnoredSteamFolders.Contains(folderName)) continue;
                    if (!seen.Add(dir)) continue;

                    string exe = FindBestExe(dir);
                    if (string.IsNullOrWhiteSpace(exe)) continue;

                    items.Add(new GameItem
                    {
                        Name = folderName,
                        Source = "Steam",
                        Platform = "Steam",
                        FolderPath = dir,
                        ExePath = exe,
                        IsInstalled = true,
                        KeepInSteam = true,
                        SizeLabel = EstimateFolderSize(dir),
                        LastPlayed = "Ready",
                        Tagline = "Installed via Steam Library",
                        SmartNote = "Can launch directly or keep in Steam"
                    });
                }
            }
            catch { }
        }

        var roots = new List<(string Path, string Source, string Platform)>();
        try
        {
            foreach (var drv in DriveInfo.GetDrives())
            {
                if (!drv.IsReady) continue;
                string root = drv.RootDirectory.FullName;
                foreach (var (sub, src, plat) in new[]
                {
                    ("Games", "Local Games", "PC"),
                    ("Game", "Local Games", "PC"),
                    ("Rockstar Games", "Rockstar", "Rockstar"),
                    ("Epic Games", "Epic", "Epic"),
                    ("XboxGames", "Xbox", "Xbox")
                })
                {
                    string p = Path.Combine(root, sub);
                    if (Directory.Exists(p)) roots.Add((p, src, plat));
                }
            }
        }
        catch { }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string sub in new[] { "Downloads", "Desktop" })
        {
            string p = Path.Combine(profile, sub);
            if (Directory.Exists(p)) roots.Add((p, sub, "PC"));
        }

        foreach (var (rootPath, source, platform) in roots)
        {
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(rootPath).OrderBy(Path.GetFileName))
                {
                    string folderName = Path.GetFileName(dir) ?? "";
                    if (string.IsNullOrWhiteSpace(folderName) || folderName.StartsWith(".")) continue;
                    if (IgnoredNamePrefixes.Any(prefix => folderName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!seen.Add(dir)) continue;

                    string exe = FindBestExe(dir);
                    if (string.IsNullOrWhiteSpace(exe)) continue;

                    items.Add(new GameItem
                    {
                        Name = folderName,
                        Source = source,
                        Platform = platform,
                        FolderPath = dir,
                        ExePath = exe,
                        IsInstalled = true,
                        SizeLabel = EstimateFolderSize(dir),
                        LastPlayed = "Ready",
                        Tagline = $"Detected in {source}",
                        SmartNote = "Ready to run or push to Store"
                    });
                }
            }
            catch { }
        }

        return items;
    }

    private static List<string> GetSteamCommonDirs()
    {
        var dirs = new List<string>();
        var bases = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam")
        };

        try
        {
            foreach (var drv in DriveInfo.GetDrives())
            {
                if (!drv.IsReady) continue;
                bases.Add(Path.Combine(drv.RootDirectory.FullName, "Steam"));
                bases.Add(Path.Combine(drv.RootDirectory.FullName, "SteamLibrary"));
            }
        }
        catch { }

        foreach (string b in bases.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string common = Path.Combine(b, "steamapps", "common");
            if (Directory.Exists(common) && !dirs.Contains(common, StringComparer.OrdinalIgnoreCase))
                dirs.Add(common);
        }

        return dirs;
    }

    private static string FindBestExe(string folderPath)
    {
        try
        {
            var exes = Directory.EnumerateFiles(folderPath, "*.exe", SearchOption.AllDirectories)
                .Where(p =>
                {
                    string n = Path.GetFileName(p).ToLowerInvariant();
                    return !n.Contains("unins") &&
                           !n.Contains("setup") &&
                           !n.Contains("crash") &&
                           !n.Contains("redist") &&
                           !n.Contains("unitycrashhandler") &&
                           !n.Contains("bilhubgamesloader");
                })
                .OrderByDescending(p => new FileInfo(p).Length)
                .ToList();

            return exes.FirstOrDefault() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string EstimateFolderSize(string folderPath)
    {
        try
        {
            long bytes = 0;
            int checkedCount = 0;
            foreach (var f in Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories))
            {
                bytes += new FileInfo(f).Length;
                checkedCount++;
                if (checkedCount > 250) break;
            }
            double mb = bytes / (1024.0 * 1024.0);
            return mb >= 1024 ? $"{mb / 1024.0:0.00} GB" : $"{mb:0.0} MB";
        }
        catch
        {
            return "—";
        }
    }

    public static List<GameItem> GetBuiltInStoreCatalog()
    {
        return new List<GameItem>
        {
            // Steam titles
            new()
            {
                Name = "DELTARUNE (Chapter 1-2)",
                Source = "Steam",
                Platform = "Steam",
                SteamAppId = "1671210",
                Category = "STEAM / RPG",
                SizeLabel = "420.5 MB",
                PriceLabel = "FREE",
                RatingLabel = "Overwhelmingly Positive",
                InStore = true,
                KeepInSteam = true,
                Tagline = "Classic Steam RPG adventure with crisp pixel art & memorable battles.",
                SmartNote = "Option: Keep in Steam or add directly to Bilhub Store/Library"
            },
            new()
            {
                Name = "WorldBox - God Simulator",
                Source = "Steam",
                Platform = "Steam",
                SteamAppId = "1206560",
                Category = "STEAM / SANDBOX",
                SizeLabel = "684.6 MB",
                PriceLabel = "$19.99",
                RatingLabel = "Overwhelmingly Positive",
                InStore = true,
                KeepInSteam = true,
                Tagline = "Simulate kingdoms, civilizations, disasters, and creative worlds on Steam.",
                SmartNote = "Smooth performance with low-spec & mod add-ons enabled"
            },
            // Rockstar titles
            new()
            {
                Name = "Grand Theft Auto V Enhanced",
                Source = "Rockstar",
                Platform = "Rockstar",
                Category = "ROCKSTAR / OPEN WORLD",
                SizeLabel = "86.4 GB",
                PriceLabel = "$29.99",
                RatingLabel = "Very Positive",
                InStore = true,
                KeepInSteam = false,
                Tagline = "Action-packed open world in Los Santos & Blaine County with story & online modes.",
                SmartNote = "Rockstar catalog pick — tune graphics for smooth frame pacing"
            },
            new()
            {
                Name = "Red Dead Redemption 2",
                Source = "Rockstar",
                Platform = "Rockstar",
                Category = "ROCKSTAR / STORY",
                SizeLabel = "112.0 GB",
                PriceLabel = "$39.99",
                RatingLabel = "Overwhelmingly Positive",
                InStore = true,
                KeepInSteam = false,
                Tagline = "Epic frontier story with rich world details, camp life, and dynamic encounters.",
                SmartNote = "Rockstar catalog pick — smart preset optimizer available in Settings"
            },
            // Delisted / Removed from Steam titles
            new()
            {
                Name = "Deadpool (Delisted Steam Classic)",
                Source = "Delisted Steam",
                Platform = "Removed from Steam",
                Category = "DELISTED STEAM / ACTION",
                SizeLabel = "6.8 GB",
                PriceLabel = "ARCHIVE",
                RatingLabel = "Very Positive (Delisted)",
                InStore = true,
                IsDelistedFromSteam = true,
                Tagline = "Action-comedy title previously removed from the Steam store.",
                SmartNote = "Removed from Steam — preserved inside Bilhub Store catalog"
            },
            new()
            {
                Name = "Spec Ops: The Line (Delisted Steam)",
                Source = "Delisted Steam",
                Platform = "Removed from Steam",
                Category = "DELISTED STEAM / SHOOTER",
                SizeLabel = "7.4 GB",
                PriceLabel = "ARCHIVE",
                RatingLabel = "Overwhelmingly Positive (Delisted)",
                InStore = true,
                IsDelistedFromSteam = true,
                Tagline = "Story-driven military shooter delisted from Steam storefronts.",
                SmartNote = "Removed from Steam — quick-link local EXE/ZIP anytime"
            },
            new()
            {
                Name = "Blur (Delisted Steam Racing)",
                Source = "Delisted Steam",
                Platform = "Removed from Steam",
                Category = "DELISTED STEAM / RACING",
                SizeLabel = "7.9 GB",
                PriceLabel = "ARCHIVE",
                RatingLabel = "Very Positive (Delisted)",
                InStore = true,
                IsDelistedFromSteam = true,
                Tagline = "Arcade power-up racing game no longer listed on Steam.",
                SmartNote = "Removed from Steam — archived in Bilhub Store"
            }
        };
    }
}

internal sealed class SteamMainFormV2 : Form
{
    private readonly Color _bgOuter = Color.FromArgb(23, 26, 33);
    private readonly Color _bgSidebar = Color.FromArgb(27, 31, 39);
    private readonly Color _bgPanel = Color.FromArgb(30, 35, 44);
    private readonly Color _bgRowSelected = Color.FromArgb(50, 62, 79);
    private readonly Color _steamBlue = Color.FromArgb(26, 159, 255);
    private readonly Color _steamCyan = Color.FromArgb(102, 192, 244);
    private readonly Color _textBright = Color.FromArgb(236, 241, 246);
    private readonly Color _textMuted = Color.FromArgb(143, 152, 160);

    private readonly SaveData _save;
    private readonly Icon _appIcon;
    private readonly Image _appIconImage;
    private readonly List<GameItem> _libraryGames = new();
    private readonly List<GameItem> _storeCatalog = new();

    private readonly Timer _animTimer;
    private double _animPhase = 0.0;
    private float _slideOffset = 0.0f;
    private string _lastBannerKey = "";
    private Bitmap? _currentBannerBmp;

    private string _activeTab = "LIBRARY";
    private string _storeFilter = "All Store";
    private string _searchQuery = "";
    private GameItem? _selectedGame;

    // Top bar
    private readonly Panel _topNav;
    private readonly Label _lblTabStore;
    private readonly Label _lblTabLibrary;
    private readonly Label _lblTabSettings;
    private readonly Panel _tabUnderline;
    private readonly Label _lblUserBadge;

    // Sidebar
    private readonly Panel _sidebar;
    private readonly ComboBox _cmbFilter;
    private readonly TextBox _txtSearch;
    private readonly Label _lblCategoryHeader;
    private readonly ListBox _lstGames;

    // Main stage
    private readonly Panel _mainStage;
    private readonly PictureBox _heroBanner;
    private readonly Panel _actionBar;
    private readonly Button _btnPrimary;
    private readonly Button _btnStoreOrSteam;
    private readonly Label _lblStat1Title;
    private readonly Label _lblStat1Val;
    private readonly Label _lblStat2Title;
    private readonly Label _lblStat2Val;
    private readonly Label _lblStat3Title;
    private readonly Label _lblStat3Val;
    private readonly Label _lblStat4Title;
    private readonly Label _lblStat4Val;

    private readonly Panel _subNavBar;
    private readonly Panel _workspaceCard;
    private readonly Label _lblCardTitle;
    private readonly Label _lblCardBody;
    private readonly FlowLayoutPanel _addonsPanel;

    public SteamMainFormV2()
    {
        _save = DataAndCatalogService.LoadSave();
        _appIcon = VisualEngine.GetAppExeIcon();
        _appIconImage = _appIcon.ToBitmap();

        Text = "BILHUB — Steam Style Launcher & Smart Store";
        Icon = _appIcon;
        Size = new Size(1240, 760);
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = _bgOuter;
        ForeColor = _textBright;
        Font = new Font("Segoe UI", 9.5f);
        DoubleBuffered = true;

        // Top Navigation Bar: STORE | LIBRARY | SETTINGS (with animated underline & EXE icon badge)
        _topNav = new Panel
        {
            Dock = DockStyle.Top,
            Height = 70,
            BackColor = Color.FromArgb(23, 26, 33)
        };

        var pbExeBadge = new PictureBox
        {
            Image = _appIconImage,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(36, 36),
            Location = new Point(16, 16),
            Cursor = Cursors.Hand
        };
        pbExeBadge.Click += (_, _) => SwitchTab("LIBRARY");

        var btnBack = new Label
        {
            Text = "←",
            Location = new Point(62, 18),
            Size = new Size(28, 32),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = _textMuted,
            Font = new Font("Segoe UI", 13, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnBack.Click += (_, _) => SwitchTab("LIBRARY");

        var btnForward = new Label
        {
            Text = "→",
            Location = new Point(92, 18),
            Size = new Size(28, 32),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = _textMuted,
            Font = new Font("Segoe UI", 13, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnForward.Click += (_, _) => SwitchTab("STORE");

        _lblTabStore = MakeTopTab("STORE", 138, 86, () => SwitchTab("STORE"));
        _lblTabLibrary = MakeTopTab("LIBRARY", 232, 98, () => SwitchTab("LIBRARY"));
        _lblTabSettings = MakeTopTab("SETTINGS", 338, 106, () => SwitchTab("SETTINGS"));

        _tabUnderline = new Panel
        {
            Location = new Point(232, 50),
            Size = new Size(98, 3),
            BackColor = _steamCyan
        };

        _lblUserBadge = new Label
        {
            Text = $"▾  {_save.Username}",
            Location = new Point(Width - 210, 22),
            Size = new Size(180, 26),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _steamCyan,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _lblUserBadge.Click += (_, _) => SwitchTab("SETTINGS");

        _topNav.Controls.AddRange(new Control[]
        {
            pbExeBadge, btnBack, btnForward,
            _lblTabStore, _lblTabLibrary, _lblTabSettings,
            _tabUnderline, _lblUserBadge
        });

        // Bottom Bar
        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            BackColor = Color.FromArgb(20, 23, 29)
        };

        var btnAddBottom = new Label
        {
            Text = "+  Add a Game",
            Location = new Point(14, 6),
            Size = new Size(135, 24),
            ForeColor = Color.FromArgb(195, 204, 214),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnAddBottom.Click += (_, _) => AddGameFromDisk();

        var btnRescanBottom = new Label
        {
            Text = "⟳  Rescan & Engine Sync",
            Location = new Point(Width / 2 - 105, 6),
            Size = new Size(210, 24),
            Anchor = AnchorStyles.Top,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = _textMuted,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnRescanBottom.Click += (_, _) => ReloadAll();

        var btnEngineBottom = new Label
        {
            Text = "Engine & Add-ons",
            Location = new Point(Width - 175, 6),
            Size = new Size(160, 24),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _steamCyan,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnEngineBottom.Click += (_, _) => SwitchTab("SETTINGS");

        bottomBar.Controls.AddRange(new Control[] { btnAddBottom, btnRescanBottom, btnEngineBottom });

        // Left Sidebar
        _sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 270,
            BackColor = _bgSidebar
        };

        var btnHome = new Button
        {
            Text = "Home",
            Location = new Point(12, 10),
            Size = new Size(246, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(37, 43, 54),
            ForeColor = _textBright,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnHome.FlatAppearance.BorderSize = 0;
        btnHome.Click += (_, _) => SwitchTab("LIBRARY");

        _cmbFilter = new ComboBox
        {
            Location = new Point(12, 46),
            Size = new Size(246, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(37, 43, 54),
            ForeColor = _textBright,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f)
        };
        _cmbFilter.Items.AddRange(new object[]
        {
            "Games",
            "All Store",
            "Steam",
            "Rockstar",
            "Delisted Steam"
        });
        _cmbFilter.SelectedIndex = 0;
        _cmbFilter.SelectedIndexChanged += (_, _) =>
        {
            string val = _cmbFilter.SelectedItem?.ToString() ?? "Games";
            if (val == "All Store" || val == "Steam" || val == "Rockstar" || val == "Delisted Steam")
            {
                _storeFilter = val;
                SwitchTab("STORE");
            }
            else
            {
                SwitchTab("LIBRARY");
            }
        };

        _txtSearch = new TextBox
        {
            Location = new Point(12, 78),
            Size = new Size(246, 26),
            BackColor = Color.FromArgb(20, 23, 29),
            ForeColor = _textBright,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9.5f)
        };
        _txtSearch.TextChanged += (_, _) =>
        {
            _searchQuery = _txtSearch.Text.Trim();
            RefreshList();
        };

        _lblCategoryHeader = new Label
        {
            Text = "▾  UNCATEGORIZED",
            Location = new Point(14, 112),
            Size = new Size(240, 22),
            ForeColor = _textMuted,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
        };

        _lstGames = new ListBox
        {
            Location = new Point(10, 136),
            Size = new Size(250, 470),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            BackColor = _bgSidebar,
            ForeColor = _textBright,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 30,
            Font = new Font("Segoe UI", 9.5f)
        };
        _lstGames.DrawItem += OnDrawGameItem;
        _lstGames.SelectedIndexChanged += (_, _) => OnItemSelected();

        _sidebar.Controls.AddRange(new Control[] { btnHome, _cmbFilter, _txtSearch, _lblCategoryHeader, _lstGames });

        // Main Stage
        _mainStage = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _bgPanel
        };

        _heroBanner = new PictureBox
        {
            Location = new Point(0, 0),
            Size = new Size(_mainStage.Width, 225),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            SizeMode = PictureBoxSizeMode.StretchImage,
            BackColor = Color.FromArgb(24, 34, 48)
        };

        _actionBar = new Panel
        {
            Location = new Point(0, 225),
            Size = new Size(_mainStage.Width, 62),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.FromArgb(34, 40, 50)
        };

        _btnPrimary = new Button
        {
            Text = "▶  PLAY",
            Location = new Point(18, 11),
            Size = new Size(155, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = _steamBlue,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnPrimary.FlatAppearance.BorderSize = 0;
        _btnPrimary.Click += (_, _) => OnPrimaryClicked();

        _btnStoreOrSteam = new Button
        {
            Text = "Store / Steam",
            Location = new Point(183, 14),
            Size = new Size(155, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(52, 62, 78),
            ForeColor = _textBright,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnStoreOrSteam.FlatAppearance.BorderSize = 0;
        _btnStoreOrSteam.Click += (_, _) => OnStoreOrSteamActionClicked();

        (_lblStat1Title, _lblStat1Val) = MakeStatPair(_actionBar, 355, "SOURCE", "Steam");
        (_lblStat2Title, _lblStat2Val) = MakeStatPair(_actionBar, 475, "SIZE / PRICE", "—");
        (_lblStat3Title, _lblStat3Val) = MakeStatPair(_actionBar, 595, "STEAM MODE", "Auto");
        (_lblStat4Title, _lblStat4Val) = MakeStatPair(_actionBar, 725, "ENGINE", "Active");

        _actionBar.Controls.AddRange(new Control[] { _btnPrimary, _btnStoreOrSteam });

        // Quick Store / Filter / Add-on Strip
        _subNavBar = new Panel
        {
            Location = new Point(0, 287),
            Size = new Size(_mainStage.Width, 38),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.FromArgb(27, 31, 39)
        };

        string[] quickChips = { "All Store", "Steam", "Rockstar", "Delisted Steam", "+ Add to Store", "Settings & Engine" };
        int qx = 16;
        foreach (string chip in quickChips)
        {
            var lbl = new Label
            {
                Text = chip,
                Location = new Point(qx, 9),
                Size = new Size(118, 22),
                ForeColor = _textMuted,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            string cText = chip;
            lbl.Click += (_, _) =>
            {
                if (cText == "+ Add to Store") AddSelectedOrNewToStore();
                else if (cText == "Settings & Engine") SwitchTab("SETTINGS");
                else
                {
                    _storeFilter = cText;
                    SwitchTab("STORE");
                }
            };
            _subNavBar.Controls.Add(lbl);
            qx += 124;
        }

        // Lower Card: Details + Add-ons & Engine Controls
        _workspaceCard = new Panel
        {
            Location = new Point(18, 338),
            Size = new Size(_mainStage.Width - 36, 255),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.FromArgb(24, 28, 36)
        };

        _lblCardTitle = new Label
        {
            Text = "SMART STORE & ENGINE OVERVIEW",
            Location = new Point(16, 12),
            Size = new Size(_workspaceCard.Width - 32, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = _steamCyan,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };

        _lblCardBody = new Label
        {
            Text = "",
            Location = new Point(16, 38),
            Size = new Size(_workspaceCard.Width - 32, 110),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = Color.FromArgb(210, 219, 229),
            Font = new Font("Segoe UI", 9.5f)
        };

        _addonsPanel = new FlowLayoutPanel
        {
            Location = new Point(16, 156),
            Size = new Size(_workspaceCard.Width - 32, 85),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.FromArgb(20, 24, 31),
            Padding = new Padding(8)
        };

        AddAddonButton("FPS Boost Add-on", () => ToggleAddon("FPS Boost Add-on"));
        AddAddonButton("Mod & Save Guard", () => ToggleAddon("Mod & Save Guard"));
        AddAddonButton("Steam Launch Link", () => ToggleSteamProtocol());
        AddAddonButton("Clean Temp Build", () => CleanTempFilesNow());
        AddAddonButton("Import Game ZIP/EXE", () => AddGameFromDisk());

        _workspaceCard.Controls.AddRange(new Control[] { _lblCardTitle, _lblCardBody, _addonsPanel });

        _mainStage.Controls.AddRange(new Control[] { _heroBanner, _actionBar, _subNavBar, _workspaceCard });

        Controls.Add(_mainStage);
        Controls.Add(_sidebar);
        Controls.Add(bottomBar);
        Controls.Add(_topNav);

        // Smooth animation timer (~40fps) for hero waves, tab underline & slide transitions
        _animTimer = new Timer { Interval = 25 };
        _animTimer.Tick += (_, _) => OnAnimationTick();

        Load += (_, _) =>
        {
            ReloadAll();
            _animTimer.Start();
        };
    }

    private Label MakeTopTab(string text, int x, int width, Action onClick)
    {
        var lbl = new Label
        {
            Text = text,
            Location = new Point(x, 20),
            Size = new Size(width, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = _textBright,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        lbl.Click += (_, _) => onClick();
        return lbl;
    }

    private (Label Title, Label Val) MakeStatPair(Panel parent, int x, string title, string val)
    {
        var t = new Label
        {
            Text = title,
            Location = new Point(x, 10),
            Size = new Size(125, 16),
            ForeColor = _textMuted,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
        };
        var v = new Label
        {
            Text = val,
            Location = new Point(x, 26),
            Size = new Size(135, 22),
            ForeColor = _textBright,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        parent.Controls.AddRange(new Control[] { t, v });
        return (t, v);
    }

    private void AddAddonButton(string label, Action onClick)
    {
        var b = new Button
        {
            Text = label,
            Size = new Size(146, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(35, 43, 55),
            ForeColor = _steamCyan,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 6),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(58, 72, 92);
        b.FlatAppearance.BorderSize = 1;
        b.Click += (_, _) => onClick();
        _addonsPanel.Controls.Add(b);
    }

    private void OnAnimationTick()
    {
        _animPhase += 0.055;
        if (_animPhase > Math.PI * 200.0) _animPhase = 0.0;

        // Smoothly ease tab underline toward active tab
        int targetX = _activeTab == "STORE" ? _lblTabStore.Left
            : (_activeTab == "SETTINGS" ? _lblTabSettings.Left : _lblTabLibrary.Left);
        int targetW = _activeTab == "STORE" ? _lblTabStore.Width
            : (_activeTab == "SETTINGS" ? _lblTabSettings.Width : _lblTabLibrary.Width);

        int newX = _tabUnderline.Left + (int)Math.Round((targetX - _tabUnderline.Left) * 0.28);
        int newW = _tabUnderline.Width + (int)Math.Round((targetW - _tabUnderline.Width) * 0.28);
        _tabUnderline.SetBounds(newX, _tabUnderline.Top, Math.Max(40, newW), _tabUnderline.Height);

        // Ease slide transition when switching items/tabs
        if (Math.Abs(_slideOffset) > 0.2f)
            _slideOffset *= 0.76f;
        else
            _slideOffset = 0.0f;

        RenderHeroBannerFrame();
    }

    private void RenderHeroBannerFrame()
    {
        if (!_heroBanner.IsHandleCreated || _heroBanner.Width < 100 || _heroBanner.Height < 80)
            return;

        string badge;
        string title;
        string subtitle;
        Image iconImg = _appIconImage;

        if (_activeTab == "SETTINGS")
        {
            badge = "SETTINGS & ENGINE CONTROL";
            title = "Launcher Settings & Engine";
            subtitle = $"{_save.Settings.EngineMode}  •  Add-ons: {_save.Settings.ActiveAddonProfile}";
        }
        else if (_activeTab == "STORE")
        {
            var g = _selectedGame ?? _storeCatalog.FirstOrDefault();
            badge = g?.IsDelistedFromSteam == true
                ? "DELISTED FROM STEAM  •  BILHUB STORE"
                : $"BILHUB STORE  •  {(g?.Source ?? "CATALOG").ToUpperInvariant()}";
            title = g?.Name ?? "Bilhub Smart Store";
            subtitle = g != null
                ? $"{g.Tagline}  [{g.Platform}]"
                : "Steam, Rockstar & Delisted Steam games in one smart store";
            if (g != null && File.Exists(g.ExePath))
            {
                using var ic = VisualEngine.ExtractIconForFileOrDefault(g.ExePath);
                iconImg = ic.ToBitmap();
            }
        }
        else
        {
            var g = _selectedGame;
            badge = g != null ? $"LIBRARY  •  {g.Source.ToUpperInvariant()}" : "LIBRARY  •  EXE BACKDROP";
            title = g?.Name ?? "BILHUB LIBRARY";
            subtitle = g != null
                ? $"{g.Tagline}  •  {g.SmartNote}"
                : "Steam-style library with EXE icon backdrop & smart engine";
            if (g != null && File.Exists(g.ExePath))
            {
                using var ic = VisualEngine.ExtractIconForFileOrDefault(g.ExePath);
                iconImg = ic.ToBitmap();
            }
        }

        string key = $"{badge}|{title}|{subtitle}|{_heroBanner.Width}|{_heroBanner.Height}|{(int)(_animPhase * 12)}|{(int)_slideOffset}";
        if (key == _lastBannerKey && _currentBannerBmp != null) return;
        _lastBannerKey = key;

        var nextBmp = VisualEngine.BuildAnimatedHeroBanner(
            _heroBanner.Width,
            _heroBanner.Height,
            badge,
            title,
            subtitle,
            iconImg,
            _animPhase,
            _slideOffset
        );

        var old = _currentBannerBmp;
        _currentBannerBmp = nextBmp;
        _heroBanner.Image = _currentBannerBmp;
        old?.Dispose();
    }

    private void SwitchTab(string tab)
    {
        _activeTab = tab;
        _slideOffset = 34f;

        _lblTabStore.ForeColor = tab == "STORE" ? _steamCyan : _textBright;
        _lblTabLibrary.ForeColor = tab == "LIBRARY" ? _steamCyan : _textBright;
        _lblTabSettings.ForeColor = tab == "SETTINGS" ? _steamCyan : _textBright;

        if (tab == "STORE")
        {
            _lblCategoryHeader.Text = $"▾  STORE ({_storeFilter.ToUpperInvariant()})";
            _selectedGame = _storeCatalog.FirstOrDefault(g => MatchesStoreFilter(g)) ?? _storeCatalog.FirstOrDefault();
        }
        else if (tab == "SETTINGS")
        {
            _lblCategoryHeader.Text = "▾  SETTINGS & ENGINE MODULES";
        }
        else
        {
            _lblCategoryHeader.Text = "▾  UNCATEGORIZED";
            if (_selectedGame == null || _selectedGame.InStore && string.IsNullOrWhiteSpace(_selectedGame.ExePath))
                _selectedGame = _libraryGames.FirstOrDefault();
        }

        RefreshList();
        SyncActionBarAndCard();
    }

    private bool MatchesStoreFilter(GameItem g)
    {
        return _storeFilter switch
        {
            "Steam" => string.Equals(g.Source, "Steam", StringComparison.OrdinalIgnoreCase),
            "Rockstar" => string.Equals(g.Source, "Rockstar", StringComparison.OrdinalIgnoreCase),
            "Delisted Steam" => g.IsDelistedFromSteam || g.Source.Contains("Delisted", StringComparison.OrdinalIgnoreCase),
            _ => true
        };
    }

    private void ReloadAll()
    {
        _libraryGames.Clear();
        _storeCatalog.Clear();

        var libMap = new Dictionary<string, GameItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _save.Library)
        {
            if (!string.IsNullOrWhiteSpace(item.Name))
                libMap[item.Name] = item;
        }

        foreach (var detected in DataAndCatalogService.ScanLocalGames())
        {
            if (!libMap.TryGetValue(detected.Name, out var existing))
            {
                libMap[detected.Name] = detected;
            }
            else
            {
                existing.FolderPath = string.IsNullOrWhiteSpace(existing.FolderPath) ? detected.FolderPath : existing.FolderPath;
                existing.ExePath = string.IsNullOrWhiteSpace(existing.ExePath) ? detected.ExePath : existing.ExePath;
                existing.SizeLabel = detected.SizeLabel;
                existing.IsInstalled = true;
            }
        }

        _libraryGames.AddRange(libMap.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase));

        foreach (var builtIn in DataAndCatalogService.GetBuiltInStoreCatalog())
            _storeCatalog.Add(builtIn);

        foreach (var custom in _save.CustomStoreItems)
        {
            if (!_storeCatalog.Any(x => string.Equals(x.Name, custom.Name, StringComparison.OrdinalIgnoreCase)))
                _storeCatalog.Add(custom);
        }

        _save.Library = _libraryGames.ToList();
        DataAndCatalogService.Save(_save);

        if (_selectedGame == null)
            _selectedGame = _libraryGames.FirstOrDefault() ?? _storeCatalog.FirstOrDefault();

        RefreshList();
        SyncActionBarAndCard();
    }

    private void RefreshList()
    {
        _lstGames.Items.Clear();

        IEnumerable<GameItem> list;
        if (_activeTab == "STORE")
        {
            list = _storeCatalog.Where(MatchesStoreFilter);
        }
        else if (_activeTab == "SETTINGS")
        {
            list = new List<GameItem>
            {
                new() { Name = "Engine & Sync Settings", Source = "Engine", Tagline = _save.Settings.EngineMode },
                new() { Name = "Low-Spec / FPS Add-on", Source = "Add-on", Tagline = _save.Settings.LowSpecMode ? "Enabled" : "Disabled" },
                new() { Name = "Steam Launch Protocol", Source = "Steam Link", Tagline = _save.Settings.UseSteamProtocolWhenAvailable ? "Enabled" : "Direct EXE" },
                new() { Name = "Temp Build Auto-Cleaner", Source = "Cleaner", Tagline = _save.Settings.AutoCleanTemp ? "Enabled" : "Manual" }
            };
        }
        else
        {
            list = _libraryGames;
        }

        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            list = list.Where(g =>
                g.Name.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                g.Source.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                g.Category.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase));
        }

        var items = list.ToList();
        foreach (var g in items)
            _lstGames.Items.Add(g);

        if (_selectedGame != null)
        {
            int idx = items.FindIndex(x => string.Equals(x.Name, _selectedGame.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _lstGames.SelectedIndex = idx;
        }
        else if (_lstGames.Items.Count > 0)
        {
            _lstGames.SelectedIndex = 0;
        }
    }

    private void OnDrawGameItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _lstGames.Items.Count) return;
        var item = (_lstGames.Items[e.Index] as GameItem)!;
        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

        using var bg = new SolidBrush(selected ? _bgRowSelected : _bgSidebar);
        e.Graphics.FillRectangle(bg, e.Bounds);

        using var ic = VisualEngine.ExtractIconForFileOrDefault(item.ExePath);
        using var bmp = ic.ToBitmap();
        e.Graphics.DrawImage(bmp, new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 6, 18, 18));

        using var fg = new SolidBrush(selected ? Color.White : Color.FromArgb(206, 215, 224));
        using var fnt = new Font("Segoe UI", 9.5f, selected ? FontStyle.Bold : FontStyle.Regular);
        e.Graphics.DrawString(item.Name, fnt, fg, new RectangleF(e.Bounds.X + 32, e.Bounds.Y + 5, e.Bounds.Width - 38, 20));
    }

    private void OnItemSelected()
    {
        if (_lstGames.SelectedItem is GameItem g)
        {
            _selectedGame = g;
            _slideOffset = 22f;
            SyncActionBarAndCard();
        }
    }

    private void SyncActionBarAndCard()
    {
        if (_activeTab == "SETTINGS")
        {
            _btnPrimary.Text = "⚙  TOGGLE FPS ADD-ON";
            _btnPrimary.BackColor = _steamBlue;
            _btnStoreOrSteam.Text = "Clean Temp Files";

            _lblStat1Title.Text = "ENGINE";
            _lblStat1Val.Text = "Smart v2.4";
            _lblStat2Title.Text = "FPS ADD-ON";
            _lblStat2Val.Text = _save.Settings.LowSpecMode ? "ON" : "OFF";
            _lblStat3Title.Text = "STEAM LINK";
            _lblStat3Val.Text = _save.Settings.UseSteamProtocolWhenAvailable ? "ON" : "OFF";
            _lblStat4Title.Text = "AUTO CLEAN";
            _lblStat4Val.Text = _save.Settings.AutoCleanTemp ? "ON" : "OFF";

            _lblCardTitle.Text = "SETTINGS, ENGINE & ADD-ONS CONTROL";
            _lblCardBody.Text =
                $"• Engine: {_save.Settings.EngineMode}\n" +
                $"• Active Add-ons: {_save.Settings.ActiveAddonProfile}\n" +
                $"• Use the buttons below or in SETTINGS to toggle FPS/Mod add-ons, Steam launch link, or clean temporary build folders.";
            RenderHeroBannerFrame();
            return;
        }

        if (_activeTab == "STORE" && _selectedGame != null)
        {
            _btnPrimary.Text = "+  ADD TO LIBRARY";
            _btnPrimary.BackColor = Color.FromArgb(76, 145, 34);
            _btnStoreOrSteam.Text = _selectedGame.KeepInSteam ? "Keep in Steam" : "Move to Library";

            _lblStat1Title.Text = "SOURCE";
            _lblStat1Val.Text = _selectedGame.Source;
            _lblStat2Title.Text = "SIZE / PRICE";
            _lblStat2Val.Text = $"{_selectedGame.SizeLabel} ({_selectedGame.PriceLabel})";
            _lblStat3Title.Text = "STEAM STATUS";
            _lblStat3Val.Text = _selectedGame.IsDelistedFromSteam ? "Removed / Store" : (_selectedGame.KeepInSteam ? "Keep in Steam" : "Store Ready");
            _lblStat4Title.Text = "RATING";
            _lblStat4Val.Text = _selectedGame.RatingLabel;

            _lblCardTitle.Text = "BILHUB STORE — STEAM, ROCKSTAR & DELISTED STEAM TITLES";
            _lblCardBody.Text =
                $"• Title: {_selectedGame.Name}  |  Platform: {_selectedGame.Platform}\n" +
                $"• Note: {_selectedGame.SmartNote}\n" +
                $"• Choose '+ ADD TO LIBRARY' to pin it in your library, or 'Keep in Steam' to preserve Steam launch behavior.";
            RenderHeroBannerFrame();
            return;
        }

        var gItem = _selectedGame;
        bool hasExe = gItem != null && !string.IsNullOrWhiteSpace(gItem.ExePath) && File.Exists(gItem.ExePath);

        _btnPrimary.Text = hasExe ? "▶  PLAY" : "+  ADD EXE/ZIP";
        _btnPrimary.BackColor = hasExe ? Color.FromArgb(92, 166, 28) : _steamBlue;
        _btnStoreOrSteam.Text = gItem?.KeepInSteam == true ? "Keep in Steam" : "Add to Store";

        _lblStat1Title.Text = "SOURCE";
        _lblStat1Val.Text = gItem?.Source ?? "Local";
        _lblStat2Title.Text = "SIZE";
        _lblStat2Val.Text = gItem?.SizeLabel ?? "—";
        _lblStat3Title.Text = "PLAY TIME";
        _lblStat3Val.Text = $"{gItem?.PlayMinutes ?? 0} mins";
        _lblStat4Title.Text = "ENGINE";
        _lblStat4Val.Text = _save.Settings.LowSpecMode ? "FPS Boost ON" : "Standard";

        _lblCardTitle.Text = "LIBRARY & SMART ADD-ONS";
        _lblCardBody.Text = gItem != null
            ? $"• Executable: {(hasExe ? gItem.ExePath : "Not linked yet — click + ADD EXE/ZIP to attach")}\n" +
              $"• Smart Note: {gItem.SmartNote}\n" +
              $"• Recent: {(_save.RecentLog.LastOrDefault() ?? "Ready")}"
            : "• No games in library yet. Click '+ Add a Game' or open STORE.";

        RenderHeroBannerFrame();
    }

    private void OnPrimaryClicked()
    {
        if (_activeTab == "SETTINGS")
        {
            ToggleAddon("FPS Boost Add-on");
            return;
        }

        if (_activeTab == "STORE" && _selectedGame != null)
        {
            var copy = new GameItem
            {
                Name = _selectedGame.Name,
                Source = _selectedGame.Source,
                Platform = _selectedGame.Platform,
                SteamAppId = _selectedGame.SteamAppId,
                Category = _selectedGame.Category,
                SizeLabel = _selectedGame.SizeLabel,
                PriceLabel = _selectedGame.PriceLabel,
                RatingLabel = _selectedGame.RatingLabel,
                Tagline = _selectedGame.Tagline,
                SmartNote = _selectedGame.SmartNote,
                KeepInSteam = _selectedGame.KeepInSteam,
                IsDelistedFromSteam = _selectedGame.IsDelistedFromSteam,
                InStore = true,
                LastPlayed = "Added from Store"
            };

            if (!_libraryGames.Any(x => string.Equals(x.Name, copy.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _libraryGames.Add(copy);
                _save.Library = _libraryGames.ToList();
                _save.RecentLog.Add($"Added '{copy.Name}' from Store to Library");
                DataAndCatalogService.Save(_save);
            }

            SwitchTab("LIBRARY");
            _selectedGame = _libraryGames.FirstOrDefault(x => x.Name == copy.Name);
            RefreshList();
            SyncActionBarAndCard();
            return;
        }

        if (_selectedGame != null && !string.IsNullOrWhiteSpace(_selectedGame.ExePath) && File.Exists(_selectedGame.ExePath))
        {
            try
            {
                if (_save.Settings.UseSteamProtocolWhenAvailable &&
                    _selectedGame.KeepInSteam &&
                    !string.IsNullOrWhiteSpace(_selectedGame.SteamAppId))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = $"steam://rungameid/{_selectedGame.SteamAppId}",
                        UseShellExecute = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _selectedGame.ExePath,
                        WorkingDirectory = Path.GetDirectoryName(_selectedGame.ExePath) ?? Environment.CurrentDirectory,
                        UseShellExecute = true
                    });
                }

                _selectedGame.LastPlayed = DateTime.Now.ToString("MMM dd, HH:mm");
                _selectedGame.PlayMinutes += 5;
                _save.RecentLog.Add($"Launched {_selectedGame.Name}");
                DataAndCatalogService.Save(_save);
                SyncActionBarAndCard();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        else
        {
            AddGameFromDisk();
        }
    }

    private void OnStoreOrSteamActionClicked()
    {
        if (_activeTab == "SETTINGS")
        {
            CleanTempFilesNow();
            return;
        }

        if (_selectedGame == null) return;

        if (_activeTab == "STORE")
        {
            _selectedGame.KeepInSteam = !_selectedGame.KeepInSteam;
            _save.RecentLog.Add($"{(_selectedGame.KeepInSteam ? "Kept in Steam" : "Moved to Store/Library")}: {_selectedGame.Name}");
            DataAndCatalogService.Save(_save);
            SyncActionBarAndCard();
            MessageBox.Show(
                this,
                _selectedGame.KeepInSteam
                    ? $"'{_selectedGame.Name}' is set to Keep in Steam."
                    : $"'{_selectedGame.Name}' is set for Bilhub Store / Library.",
                "Steam / Store Choice",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        // In Library: add/push selected game into Store catalog
        AddSelectedOrNewToStore();
    }

    private void AddSelectedOrNewToStore()
    {
        if (_selectedGame == null) return;

        var storeEntry = new GameItem
        {
            Name = _selectedGame.Name,
            Source = string.IsNullOrWhiteSpace(_selectedGame.Source) ? "Custom Store" : _selectedGame.Source,
            Platform = _selectedGame.Platform,
            ExePath = _selectedGame.ExePath,
            FolderPath = _selectedGame.FolderPath,
            SizeLabel = _selectedGame.SizeLabel,
            PriceLabel = "STORE",
            RatingLabel = "Added by User",
            Tagline = _selectedGame.Tagline,
            SmartNote = "Added to Bilhub Store catalog",
            InStore = true,
            KeepInSteam = _selectedGame.KeepInSteam
        };

        if (!_storeCatalog.Any(x => string.Equals(x.Name, storeEntry.Name, StringComparison.OrdinalIgnoreCase)))
        {
            _storeCatalog.Add(storeEntry);
            _save.CustomStoreItems = _storeCatalog
                .Where(x => !DataAndCatalogService.GetBuiltInStoreCatalog().Any(b => b.Name == x.Name))
                .ToList();
            _save.RecentLog.Add($"Added '{storeEntry.Name}' to Store");
            DataAndCatalogService.Save(_save);
        }

        _storeFilter = "All Store";
        SwitchTab("STORE");
        _selectedGame = _storeCatalog.FirstOrDefault(x => x.Name == storeEntry.Name);
        RefreshList();
        SyncActionBarAndCard();
    }

    private void ToggleAddon(string addonName)
    {
        if (addonName.Contains("FPS"))
            _save.Settings.LowSpecMode = !_save.Settings.LowSpecMode;
        else
            _save.Settings.AutoCleanTemp = !_save.Settings.AutoCleanTemp;

        _save.Settings.ActiveAddonProfile =
            $"{(_save.Settings.LowSpecMode ? "FPS Boost ON" : "FPS Boost OFF")} + {(_save.Settings.AutoCleanTemp ? "Auto Clean ON" : "Auto Clean OFF")}";

        _save.RecentLog.Add($"Updated add-on: {addonName}");
        DataAndCatalogService.Save(_save);
        SyncActionBarAndCard();
    }

    private void ToggleSteamProtocol()
    {
        _save.Settings.UseSteamProtocolWhenAvailable = !_save.Settings.UseSteamProtocolWhenAvailable;
        _save.RecentLog.Add($"Steam launch link: {(_save.Settings.UseSteamProtocolWhenAvailable ? "Enabled" : "Disabled")}");
        DataAndCatalogService.Save(_save);
        SyncActionBarAndCard();
    }

    private void CleanTempFilesNow()
    {
        int cleaned = 0;
        string appDir = DataAndCatalogService.GetDataDir();
        foreach (string sub in new[] { "_temp_build", "_temp_out" })
        {
            string full = Path.Combine(appDir, sub);
            if (Directory.Exists(full))
            {
                try
                {
                    Directory.Delete(full, true);
                    cleaned++;
                }
                catch { }
            }
        }
        _save.RecentLog.Add($"Cleaned {cleaned} temporary folder(s)");
        DataAndCatalogService.Save(_save);
        SyncActionBarAndCard();
        MessageBox.Show(this, $"Temporary cleanup finished ({cleaned} folder(s) removed).", "Engine Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void AddGameFromDisk()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Select Game Executable (.exe) or Archive (.zip)",
            Filter = "EXE or ZIP (*.exe;*.zip)|*.exe;*.zip|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        string path = ofd.FileName;
        string name = Path.GetFileNameWithoutExtension(path);

        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = Path.Combine(DataAndCatalogService.GetDataDir(), "InstalledGames", name);
            Directory.CreateDirectory(outDir);
            ZipFile.ExtractToDirectory(path, outDir, overwriteFiles: true);
            string exe = Directory.EnumerateFiles(outDir, "*.exe", SearchOption.AllDirectories)
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault() ?? "";

            var item = new GameItem
            {
                Name = name,
                Source = "ZIP Import",
                Platform = "PC",
                FolderPath = outDir,
                ExePath = exe,
                IsInstalled = !string.IsNullOrWhiteSpace(exe),
                SizeLabel = "ZIP Ready",
                LastPlayed = "Just Added",
                Tagline = "Imported from ZIP archive"
            };
            UpsertLibraryGame(item);
        }
        else
        {
            var item = new GameItem
            {
                Name = name,
                Source = "EXE Import",
                Platform = "PC",
                FolderPath = Path.GetDirectoryName(path) ?? "",
                ExePath = path,
                IsInstalled = true,
                SizeLabel = $"{new FileInfo(path).Length / (1024.0 * 1024.0):0.0} MB",
                LastPlayed = "Just Added",
                Tagline = "Added via EXE"
            };
            UpsertLibraryGame(item);
        }
    }

    private void UpsertLibraryGame(GameItem item)
    {
        _libraryGames.RemoveAll(g => string.Equals(g.Name, item.Name, StringComparison.OrdinalIgnoreCase));
        _libraryGames.Add(item);
        _libraryGames.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _save.Library = _libraryGames.ToList();
        _save.RecentLog.Add($"Added {item.Name}");
        DataAndCatalogService.Save(_save);

        SwitchTab("LIBRARY");
        _selectedGame = item;
        RefreshList();
        SyncActionBarAndCard();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            _currentBannerBmp?.Dispose();
            _appIconImage.Dispose();
            _appIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.Run(new SteamMainFormV2());
    }
}
