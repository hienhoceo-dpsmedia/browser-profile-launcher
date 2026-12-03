using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Browser Profile Launcher")]
[assembly: AssemblyDescription("Fast search & launch tool for Chrome, Edge, Brave, Vivaldi, Arc, and Firefox profiles")]
[assembly: AssemblyProduct("Browser Profile Launcher")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace OpenProfileLauncher
{
    internal sealed class AppSettings
    {
        public static readonly string[] QuickCreateBrowsers = new[] { "chrome", "edge", "brave", "vivaldi" };

        public string Language = "vi";
        public string QuickCreateBrowser = "chrome";
        public bool CloseAfterOpen = true;
        public int WindowWidth = 1080;
        public int WindowHeight = 650;
        public HashSet<string> Pinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string GetSettingsPath()
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDir, "BrowserProfileLauncher", "settings.json");
        }

        public static AppSettings Load()
        {
            var settings = new AppSettings();
            string path = GetSettingsPath();
            if (!File.Exists(path)) return settings;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var dict = ser.DeserializeObject(raw) as Dictionary<string, object>;
                if (dict == null) return settings;

                object val;
                if (dict.TryGetValue("language", out val) && val != null)
                {
                    string lang = val.ToString().Trim().ToLowerInvariant();
                    if (lang == "vi" || lang == "en") settings.Language = lang;
                }
                if (dict.TryGetValue("quick_create_browser", out val) && val != null)
                {
                    string qb = val.ToString().Trim().ToLowerInvariant();
                    if (Array.IndexOf(QuickCreateBrowsers, qb) >= 0) settings.QuickCreateBrowser = qb;
                }
                if (dict.TryGetValue("close_after_open", out val) && val is bool)
                {
                    settings.CloseAfterOpen = (bool)val;
                }
                if (dict.TryGetValue("window_width", out val) && val != null)
                {
                    int w = Convert.ToInt32(val);
                    if (w >= 860 && w <= 3840) settings.WindowWidth = w;
                }
                if (dict.TryGetValue("window_height", out val) && val != null)
                {
                    int h = Convert.ToInt32(val);
                    if (h >= 500 && h <= 2160) settings.WindowHeight = h;
                }
                if (dict.TryGetValue("pinned", out val) && val is IEnumerable)
                {
                    foreach (object item in (IEnumerable)val)
                    {
                        string k = item == null ? "" : item.ToString().Trim();
                        if (!string.IsNullOrEmpty(k)) settings.Pinned.Add(k);
                    }
                }
            }
            catch
            {
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                string path = GetSettingsPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var payload = new Dictionary<string, object>();
                payload["language"] = Language;
                payload["quick_create_browser"] = QuickCreateBrowser;
                payload["close_after_open"] = CloseAfterOpen;
                payload["window_width"] = WindowWidth;
                payload["window_height"] = WindowHeight;
                payload["pinned"] = Pinned.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                File.WriteAllText(path, ser.Serialize(payload), new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }

    internal static class UiText
    {
        public static bool IsEn(string lang)
        {
            return string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
        }

        public static string T(string lang, string vi, string en)
        {
            return IsEn(lang) ? en : vi;
        }
    }

    internal sealed class BrowserSpec
    {
        public string Key;
        public string Label;
        public string ShortLabel;
        public string UserDataDir;
        public bool DeepEmailScan;
        public string AppFamily;
        public string[] ExeCandidates;
    }

    internal sealed class ProfileRecord
    {
        public string Browser;
        public string BrowserLabel;
        public string BrowserShort;
        public string Folder;
        public string Name;
        public string GaiaName;
        public List<string> Emails = new List<string>();
        public string EmailsDisplay;
        public string PrimaryEmail;
        public string ProfileDir;
        public string FirefoxIniName;
        public string FirefoxPath;
        public bool Protected;
        public string ProtectedReason;
        public string SearchBlob;
        public List<string> EmailsNorm = new List<string>();
        public string NameNorm;
        public string FolderNorm;

        public string UniqueKey
        {
            get { return Browser + ":" + Folder; }
        }
    }

    internal sealed class ProtectedRules
    {
        public List<string> EmailPrefixes = new List<string>();
        public List<string> Keywords = new List<string>();
        public Dictionary<string, HashSet<string>> Folders = new Dictionary<string, HashSet<string>>();
    }

    internal sealed class LaunchSpec
    {
        public string FileName;
        public string Arguments;
        public string BrowserLabel;
        public string Preview;
    }

    internal sealed class SmoothListView : ListView
    {
        public SmoothListView()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
    }

    internal static class WinSqlite3
    {
        private const int SQLITE_OPEN_READONLY = 1;
        private const int SQLITE_ROW = 100;

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_open_v2")]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr ppDb, int flags, IntPtr zVfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_close")]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_prepare_v2")]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] zSql, int nByte, out IntPtr ppStmt, IntPtr pzTail);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_step")]
        private static extern int sqlite3_step(IntPtr pStmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_text")]
        private static extern IntPtr sqlite3_column_text(IntPtr pStmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_finalize")]
        private static extern int sqlite3_finalize(IntPtr pStmt);

        private static string PtrToUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(ptr, len) != 0) len++;
            if (len == 0) return "";
            byte[] buf = new byte[len];
            Marshal.Copy(ptr, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        private static bool HasWinSqlite()
        {
            string sysSqlite = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "winsqlite3.dll");
            return File.Exists(sysSqlite);
        }

        private static bool CopyFileShared(string src, string dst)
        {
            if (!File.Exists(src)) return false;
            try
            {
                using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static List<string> ReadFirstColumnValues(string dbPath, string sqlQuery)
        {
            var values = new List<string>();
            if (!File.Exists(dbPath) || !HasWinSqlite()) return values;

            string tmpDir = Path.Combine(Path.GetTempPath(), "bpsq_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmpDir);
                string tmpDb = Path.Combine(tmpDir, "db.sqlite");
                if (!CopyFileShared(dbPath, tmpDb)) return values;
                CopyFileShared(dbPath + "-wal", tmpDb + "-wal");
                CopyFileShared(dbPath + "-shm", tmpDb + "-shm");

                IntPtr db;
                byte[] dbBytes = Encoding.UTF8.GetBytes(tmpDb + "\0");
                if (sqlite3_open_v2(dbBytes, out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != 0 || db == IntPtr.Zero)
                {
                    if (db != IntPtr.Zero) sqlite3_close(db);
                    return values;
                }

                try
                {
                    IntPtr stmt;
                    byte[] sql = Encoding.UTF8.GetBytes(sqlQuery + "\0");
                    if (sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero) == 0 && stmt != IntPtr.Zero)
                    {
                        try
                        {
                            while (sqlite3_step(stmt) == SQLITE_ROW)
                            {
                                string text = PtrToUtf8(sqlite3_column_text(stmt, 0));
                                if (!string.IsNullOrEmpty(text)) values.Add(text);
                            }
                        }
                        finally
                        {
                            sqlite3_finalize(stmt);
                        }
                    }
                }
                finally
                {
                    sqlite3_close(db);
                }
            }
            catch
            {
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }

            return values;
        }

        public static Dictionary<string, string> ReadProfileGroupNames(string roamingRoot)
        {
            var mapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string pgDir = Path.Combine(roamingRoot, "Profile Groups");
            if (!Directory.Exists(pgDir)) return mapping;
            string sysSqlite = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "winsqlite3.dll");
            if (!File.Exists(sysSqlite)) return mapping;

            foreach (string dbPath in Directory.GetFiles(pgDir, "*.sqlite"))
            {
                string tmpDir = Path.Combine(Path.GetTempPath(), "fxpg_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmpDir);
                    string tmpDb = Path.Combine(tmpDir, "pg.sqlite");
                    string[] exts = new[] { "", "-wal", "-shm" };
                    foreach (string ext in exts)
                    {
                        string src = dbPath + ext;
                        if (File.Exists(src)) File.Copy(src, tmpDb + ext, true);
                    }

                    IntPtr db;
                    byte[] dbBytes = Encoding.UTF8.GetBytes(tmpDb + "\0");
                    if (sqlite3_open_v2(dbBytes, out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != 0 || db == IntPtr.Zero)
                    {
                        if (db != IntPtr.Zero) sqlite3_close(db);
                        continue;
                    }

                    try
                    {
                        IntPtr stmt;
                        byte[] sql = Encoding.UTF8.GetBytes("SELECT path, name FROM Profiles\0");
                        if (sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero) == 0 && stmt != IntPtr.Zero)
                        {
                            try
                            {
                                while (sqlite3_step(stmt) == SQLITE_ROW)
                                {
                                    string relPath = PtrToUtf8(sqlite3_column_text(stmt, 0)).Replace('\\', '/');
                                    string displayName = PtrToUtf8(sqlite3_column_text(stmt, 1));
                                    string folder = Path.GetFileName(relPath.TrimEnd('/'));
                                    if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(displayName))
                                    {
                                        mapping[folder] = displayName;
                                    }
                                }
                            }
                            finally
                            {
                                sqlite3_finalize(stmt);
                            }
                        }
                    }
                    finally
                    {
                        sqlite3_close(db);
                    }
                }
                catch
                {
                }
                finally
                {
                    try { Directory.Delete(tmpDir, true); } catch { }
                }
            }

            return mapping;
        }
    }

    internal static class ProfileRepository
    {
        public static readonly string[] AllBrowserKeys = new[] { "chrome", "edge", "brave", "vivaldi", "arc", "firefox" };
        public static readonly string[] ChromiumKeys = new[] { "chrome", "edge", "brave", "vivaldi", "arc" };

        private static readonly Regex EmailRegex = new Regex(@"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", RegexOptions.Compiled);
        private static readonly Regex ProfileNumberRegex = new Regex(@"^Profile (\d+)$", RegexOptions.Compiled);
        private static readonly string[] IgnoredEmailSuffixes = new[] { ".png", ".jpg", ".jpeg", ".webp", ".svg", ".gif", ".css", ".js", ".woff2" };

        public static string ResolveRepoRoot()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? Environment.CurrentDirectory;
            if (File.Exists(Path.Combine(exeDir, "protected-profiles.json"))) return exeDir;
            DirectoryInfo parent = Directory.GetParent(exeDir);
            if (parent != null && File.Exists(Path.Combine(parent.FullName, "protected-profiles.json"))) return parent.FullName;
            return exeDir;
        }

        public static string Expand(string path)
        {
            return Environment.ExpandEnvironmentVariables(path);
        }

        public static string ResolveArcPackageFamily()
        {
            string pkgsDir = Expand(@"%LOCALAPPDATA%\Packages");
            if (!Directory.Exists(pkgsDir)) return null;
            string[] matches = Directory.GetDirectories(pkgsDir, "TheBrowserCompany.Arc_*");
            Array.Sort(matches, StringComparer.OrdinalIgnoreCase);
            return matches.Length > 0 ? Path.GetFileName(matches[0]) : null;
        }

        public static string ResolveArcUserData()
        {
            string pkgsDir = Expand(@"%LOCALAPPDATA%\Packages");
            if (Directory.Exists(pkgsDir))
            {
                string[] matches = Directory.GetDirectories(pkgsDir, "TheBrowserCompany.Arc_*");
                Array.Sort(matches, StringComparer.OrdinalIgnoreCase);
                foreach (string pkg in matches)
                {
                    string candidate = Path.Combine(pkg, @"LocalCache\Local\Arc\User Data");
                    if (Directory.Exists(candidate)) return candidate;
                }
            }
            string win32 = Expand(@"%LOCALAPPDATA%\Arc\User Data");
            if (Directory.Exists(win32)) return win32;
            return Expand(@"%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_ttt1ap7aakyb4\LocalCache\Local\Arc\User Data");
        }

        public static Dictionary<string, BrowserSpec> GetChromiumConfigs()
        {
            var dict = new Dictionary<string, BrowserSpec>(StringComparer.OrdinalIgnoreCase);
            dict["chrome"] = new BrowserSpec
            {
                Key = "chrome",
                Label = "Google Chrome",
                ShortLabel = "Chrome",
                UserDataDir = Expand(@"%LOCALAPPDATA%\Google\Chrome\User Data"),
                DeepEmailScan = false,
                ExeCandidates = new[]
                {
                    Expand(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"),
                    Expand(@"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"),
                    Expand(@"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe"),
                },
            };
            dict["edge"] = new BrowserSpec
            {
                Key = "edge",
                Label = "Microsoft Edge",
                ShortLabel = "Edge",
                UserDataDir = Expand(@"%LOCALAPPDATA%\Microsoft\Edge\User Data"),
                DeepEmailScan = true,
                ExeCandidates = new[]
                {
                    Expand(@"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
                    Expand(@"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"),
                },
            };
            dict["brave"] = new BrowserSpec
            {
                Key = "brave",
                Label = "Brave Browser",
                ShortLabel = "Brave",
                UserDataDir = Expand(@"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data"),
                DeepEmailScan = true,
                ExeCandidates = new[]
                {
                    Expand(@"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                    Expand(@"%ProgramFiles(x86)%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                    Expand(@"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                },
            };
            dict["vivaldi"] = new BrowserSpec
            {
                Key = "vivaldi",
                Label = "Vivaldi",
                ShortLabel = "Vivaldi",
                UserDataDir = Expand(@"%LOCALAPPDATA%\Vivaldi\User Data"),
                DeepEmailScan = true,
                ExeCandidates = new[]
                {
                    Expand(@"%LOCALAPPDATA%\Vivaldi\Application\vivaldi.exe"),
                    Expand(@"%ProgramFiles%\Vivaldi\Application\vivaldi.exe"),
                    Expand(@"%ProgramFiles(x86)%\Vivaldi\Application\vivaldi.exe"),
                },
            };
            dict["arc"] = new BrowserSpec
            {
                Key = "arc",
                Label = "Arc Browser",
                ShortLabel = "Arc",
                UserDataDir = ResolveArcUserData(),
                DeepEmailScan = true,
                AppFamily = ResolveArcPackageFamily(),
                ExeCandidates = new[]
                {
                    Expand(@"%LOCALAPPDATA%\Programs\Arc\Arc.exe"),
                },
            };
            return dict;
        }

        public static string NormalizeText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string replaced = value.Replace('đ', 'd').Replace('Đ', 'D');
            string decomposed = replaced.Normalize(NormalizationForm.FormKD);
            var sb = new StringBuilder(decomposed.Length);
            for (int i = 0; i < decomposed.Length; i++)
            {
                char c = decomposed[i];
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString().Trim();
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue,
                RecursionLimit = 256,
            };
        }

        private static Dictionary<string, object> ReadJsonDict(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                return CreateSerializer().DeserializeObject(raw) as Dictionary<string, object>;
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            object val;
            if (parent != null && parent.TryGetValue(key, out val))
            {
                return val as Dictionary<string, object>;
            }
            return null;
        }

        private static string GetStr(Dictionary<string, object> parent, string key)
        {
            object val;
            if (parent != null && parent.TryGetValue(key, out val) && val != null)
            {
                return val.ToString().Trim();
            }
            return "";
        }

        private static void AddUniqueEmail(List<string> target, HashSet<string> seen, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string candidate = raw.Trim();
            if (candidate.IndexOf('@') < 0) return;
            string lower = candidate.ToLowerInvariant();
            for (int i = 0; i < IgnoredEmailSuffixes.Length; i++)
            {
                if (lower.EndsWith(IgnoredEmailSuffixes[i], StringComparison.Ordinal)) return;
            }
            Match m = EmailRegex.Match(candidate);
            if (!m.Success || m.Length != candidate.Length) return;
            if (seen.Add(lower)) target.Add(candidate);
        }

        public static ProtectedRules LoadProtectedRules(string protectedFilePath)
        {
            var rules = new ProtectedRules();
            foreach (string key in AllBrowserKeys)
            {
                rules.Folders[key] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            string target = protectedFilePath ?? Path.Combine(ResolveRepoRoot(), "protected-profiles.json");
            Dictionary<string, object> data = ReadJsonDict(target);
            if (data == null) return rules;

            object prefixesObj;
            if (data.TryGetValue("email_prefixes", out prefixesObj) && prefixesObj is IEnumerable)
            {
                foreach (object item in (IEnumerable)prefixesObj)
                {
                    string s = item == null ? "" : item.ToString().Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(s)) rules.EmailPrefixes.Add(s);
                }
            }

            object kwObj;
            if (data.TryGetValue("keywords", out kwObj) && kwObj is IEnumerable)
            {
                foreach (object item in (IEnumerable)kwObj)
                {
                    string s = item == null ? "" : item.ToString().Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(s)) rules.Keywords.Add(s);
                }
            }

            Dictionary<string, object> foldersObj = GetDict(data, "folders");
            if (foldersObj != null)
            {
                foreach (string key in AllBrowserKeys)
                {
                    object arrObj;
                    if (foldersObj.TryGetValue(key, out arrObj) && arrObj is IEnumerable)
                    {
                        foreach (object item in (IEnumerable)arrObj)
                        {
                            string s = item == null ? "" : item.ToString().Trim().ToLowerInvariant();
                            if (!string.IsNullOrEmpty(s)) rules.Folders[key].Add(s);
                        }
                    }
                }
            }

            return rules;
        }

        private static string MatchProtectedReason(
            string browserKey,
            string folder,
            string displayName,
            string gaiaName,
            string emailsStr,
            ProtectedRules rules)
        {
            HashSet<string> protectedFolders;
            if (!string.IsNullOrEmpty(folder) && rules.Folders.TryGetValue(browserKey, out protectedFolders) && protectedFolders.Contains(folder))
            {
                return string.Format("protected folder '{0}'", folder);
            }

            string haystack = (folder + " " + displayName + " " + gaiaName + " " + emailsStr).ToLowerInvariant();
            for (int i = 0; i < rules.EmailPrefixes.Count; i++)
            {
                string prefix = rules.EmailPrefixes[i];
                if (Regex.IsMatch(haystack, @"(?<![a-z0-9._+-])" + Regex.Escape(prefix)))
                {
                    return string.Format("protected email prefix '{0}'", prefix);
                }
            }

            for (int i = 0; i < rules.Keywords.Count; i++)
            {
                string kw = rules.Keywords[i];
                if (kw.EndsWith("@", StringComparison.Ordinal))
                {
                    if (Regex.IsMatch(haystack, @"(?<![a-z0-9._+-])" + Regex.Escape(kw)))
                    {
                        return string.Format("protected keyword '{0}'", kw);
                    }
                }
                else if (haystack.IndexOf(kw, StringComparison.Ordinal) >= 0)
                {
                    return string.Format("protected keyword '{0}'", kw);
                }
            }

            return null;
        }

        private static int CompareFolders(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return 0;
            if (string.Equals(a, "Default", StringComparison.Ordinal)) return -1;
            if (string.Equals(b, "Default", StringComparison.Ordinal)) return 1;

            Match ma = ProfileNumberRegex.Match(a);
            Match mb = ProfileNumberRegex.Match(b);
            if (ma.Success && mb.Success)
            {
                return int.Parse(ma.Groups[1].Value).CompareTo(int.Parse(mb.Groups[1].Value));
            }
            if (ma.Success) return -1;
            if (mb.Success) return 1;
            return StringComparer.OrdinalIgnoreCase.Compare(a, b);
        }

        private static ProfileRecord BuildRecord(
            string browser,
            string browserLabel,
            string browserShort,
            string folder,
            string profileDir,
            string name,
            string gaiaName,
            List<string> emails,
            string protectedReason,
            string firefoxIniName,
            string firefoxPath)
        {
            string emailsDisplay = emails.Count > 0 ? string.Join("  |  ", emails) : "-";
            string blob = string.Join(" ", new[]
            {
                browser,
                browserShort,
                browserLabel,
                folder,
                name,
                gaiaName,
                string.Join(" ", emails),
                firefoxIniName ?? "",
            });

            var emailsNorm = new List<string>(emails.Count);
            for (int i = 0; i < emails.Count; i++)
            {
                emailsNorm.Add(NormalizeText(emails[i]));
            }

            return new ProfileRecord
            {
                Browser = browser,
                BrowserLabel = browserLabel,
                BrowserShort = browserShort,
                Folder = folder,
                ProfileDir = profileDir,
                Name = name,
                GaiaName = gaiaName,
                Emails = emails,
                EmailsDisplay = emailsDisplay,
                PrimaryEmail = emails.Count > 0 ? emails[0] : "",
                FirefoxIniName = firefoxIniName,
                FirefoxPath = firefoxPath,
                Protected = !string.IsNullOrEmpty(protectedReason),
                ProtectedReason = protectedReason ?? "",
                SearchBlob = NormalizeText(blob),
                EmailsNorm = emailsNorm,
                NameNorm = NormalizeText(name),
                FolderNorm = NormalizeText(folder),
            };
        }

        private static List<ProfileRecord> CollectChromiumProfiles(BrowserSpec cfg, ProtectedRules rules)
        {
            var results = new List<ProfileRecord>();
            if (!Directory.Exists(cfg.UserDataDir)) return results;

            string lsPath = Path.Combine(cfg.UserDataDir, "Local State");
            Dictionary<string, object> lsDict = ReadJsonDict(lsPath);
            Dictionary<string, object> profileSection = GetDict(lsDict, "profile");
            Dictionary<string, object> infoCache = GetDict(profileSection, "info_cache") ?? new Dictionary<string, object>();

            var folderSet = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (string subDir in Directory.GetDirectories(cfg.UserDataDir))
                {
                    string name = Path.GetFileName(subDir);
                    if (name == "Default" || ProfileNumberRegex.IsMatch(name) || infoCache.ContainsKey(name))
                    {
                        folderSet.Add(name);
                    }
                }
            }
            catch
            {
                return results;
            }

            foreach (string cachedKey in infoCache.Keys)
            {
                if (Directory.Exists(Path.Combine(cfg.UserDataDir, cachedKey)))
                {
                    folderSet.Add(cachedKey);
                }
            }

            var orderedFolders = folderSet.ToList();
            orderedFolders.Sort(CompareFolders);
            var indexed = new ConcurrentDictionary<int, ProfileRecord>();

            Parallel.For(0, orderedFolders.Count, idx =>
            {
                string folder = orderedFolders[idx];
                string profDir = Path.Combine(cfg.UserDataDir, folder);
                Dictionary<string, object> cacheEntry = GetDict(infoCache, folder);

                string displayName = GetStr(cacheEntry, "name");
                string gaiaName = GetStr(cacheEntry, "gaia_name");
                var emails = new List<string>();
                var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AddUniqueEmail(emails, seenEmails, GetStr(cacheEntry, "user_name"));

                string prefsPath = Path.Combine(profDir, "Preferences");
                string rawPrefs = "";
                if (File.Exists(prefsPath))
                {
                    Dictionary<string, object> prefs = null;
                    try
                    {
                        rawPrefs = File.ReadAllText(prefsPath, Encoding.UTF8);
                        prefs = CreateSerializer().DeserializeObject(rawPrefs) as Dictionary<string, object>;
                    }
                    catch
                    {
                        prefs = null;
                    }

                    if (prefs != null)
                    {
                        if (string.IsNullOrEmpty(displayName))
                        {
                            Dictionary<string, object> profObj = GetDict(prefs, "profile");
                            displayName = GetStr(profObj, "name");
                        }

                        object accObj;
                        if (prefs.TryGetValue("account_info", out accObj) && accObj is IEnumerable)
                        {
                            foreach (object item in (IEnumerable)accObj)
                            {
                                Dictionary<string, object> acc = item as Dictionary<string, object>;
                                if (acc == null) continue;
                                AddUniqueEmail(emails, seenEmails, GetStr(acc, "email"));
                                if (string.IsNullOrEmpty(gaiaName))
                                {
                                    gaiaName = GetStr(acc, "full_name");
                                }
                            }
                        }

                        Dictionary<string, object> googleObj = GetDict(prefs, "google");
                        Dictionary<string, object> servicesObj = GetDict(googleObj, "services");
                        if (servicesObj != null)
                        {
                            AddUniqueEmail(emails, seenEmails, GetStr(servicesObj, "username"));
                            AddUniqueEmail(emails, seenEmails, GetStr(servicesObj, "last_username"));
                        }
                    }

                    if (cfg.DeepEmailScan && emails.Count == 0 && !string.IsNullOrEmpty(rawPrefs))
                    {
                        foreach (Match m in EmailRegex.Matches(rawPrefs))
                        {
                            AddUniqueEmail(emails, seenEmails, m.Value);
                        }
                    }
                }

                if (cfg.DeepEmailScan && emails.Count == 0)
                {
                    List<string> loginEmails = WinSqlite3.ReadFirstColumnValues(
                        Path.Combine(profDir, "Login Data"),
                        "SELECT DISTINCT username_value FROM logins WHERE username_value LIKE '%@%' LIMIT 20"
                    );
                    for (int i = 0; i < loginEmails.Count; i++) AddUniqueEmail(emails, seenEmails, loginEmails[i]);

                    List<string> autofillEmails = WinSqlite3.ReadFirstColumnValues(
                        Path.Combine(profDir, "Web Data"),
                        "SELECT DISTINCT value FROM autofill WHERE value LIKE '%@%' ORDER BY count DESC LIMIT 20"
                    );
                    for (int i = 0; i < autofillEmails.Count; i++) AddUniqueEmail(emails, seenEmails, autofillEmails[i]);

                    if (emails.Count == 0)
                    {
                        List<string> mailTitles = WinSqlite3.ReadFirstColumnValues(
                            Path.Combine(profDir, "History"),
                            "SELECT title FROM urls WHERE title LIKE '%@% - %Mail%' OR title LIKE '%@% - Gmail%' ORDER BY last_visit_time DESC LIMIT 10"
                        );
                        for (int i = 0; i < mailTitles.Count; i++)
                        {
                            foreach (Match m in EmailRegex.Matches(mailTitles[i]))
                            {
                                AddUniqueEmail(emails, seenEmails, m.Value);
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(displayName))
                {
                    displayName = !string.IsNullOrEmpty(gaiaName) ? gaiaName : folder;
                }

                string emailsStr = string.Join(", ", emails);
                string protectedReason = MatchProtectedReason(cfg.Key, folder, displayName, gaiaName, emailsStr, rules);
                indexed[idx] = BuildRecord(
                    cfg.Key,
                    cfg.Label,
                    cfg.ShortLabel,
                    folder,
                    profDir,
                    displayName,
                    gaiaName,
                    emails,
                    protectedReason,
                    null,
                    null
                );
            });

            for (int i = 0; i < orderedFolders.Count; i++)
            {
                ProfileRecord rec;
                if (indexed.TryGetValue(i, out rec)) results.Add(rec);
            }
            return results;
        }

        private static List<ProfileRecord> CollectFirefoxProfiles(ProtectedRules rules)
        {
            var results = new List<ProfileRecord>();
            string roaming = Expand(@"%APPDATA%\Mozilla\Firefox");
            string iniPath = Path.Combine(roaming, "profiles.ini");
            Dictionary<string, string> groupNames = WinSqlite3.ReadProfileGroupNames(roaming);
            var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string, string, string> addRecord = (folder, profPath, iniName) =>
            {
                if (!Directory.Exists(profPath) || !seenFolders.Add(folder)) return;
                string groupName;
                string displayName = groupNames.TryGetValue(folder, out groupName) && !string.IsNullOrEmpty(groupName)
                    ? groupName
                    : (!string.IsNullOrEmpty(iniName) ? iniName : folder);

                var emails = new List<string>();
                var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string signedInPath = Path.Combine(profPath, "signedInUser.json");
                Dictionary<string, object> signedData = ReadJsonDict(signedInPath);
                Dictionary<string, object> accountData = GetDict(signedData, "accountData");
                AddUniqueEmail(emails, seenEmails, GetStr(accountData, "email"));

                string emailsStr = string.Join(", ", emails);
                string protectedReason = MatchProtectedReason("firefox", folder, displayName, "", emailsStr, rules);
                results.Add(BuildRecord(
                    "firefox",
                    "Mozilla Firefox",
                    "Firefox",
                    folder,
                    profPath,
                    displayName,
                    "",
                    emails,
                    protectedReason,
                    iniName,
                    profPath
                ));
            };

            if (File.Exists(iniPath))
            {
                try
                {
                    string[] lines = File.ReadAllLines(iniPath, Encoding.UTF8);
                    string curSection = "";
                    string curPath = "";
                    string curName = "";
                    bool curRel = true;

                    Action flush = () =>
                    {
                        if (curSection.StartsWith("Profile", StringComparison.Ordinal) && !string.IsNullOrEmpty(curPath))
                        {
                            string absPath = curRel
                                ? Path.GetFullPath(Path.Combine(roaming, curPath.Replace('/', '\\')))
                                : Path.GetFullPath(curPath.Replace('/', '\\'));
                            string folder = Path.GetFileName(absPath.TrimEnd('\\'));
                            string finalName = !string.IsNullOrEmpty(curName) ? curName : folder;
                            addRecord(folder, absPath, finalName);
                        }
                    };

                    foreach (string rawLine in lines)
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                        if (line[0] == '[' && line[line.Length - 1] == ']')
                        {
                            flush();
                            curSection = line.Substring(1, line.Length - 2).Trim();
                            curPath = "";
                            curName = "";
                            curRel = true;
                            continue;
                        }
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        if (string.Equals(k, "Path", StringComparison.OrdinalIgnoreCase)) curPath = v;
                        else if (string.Equals(k, "Name", StringComparison.OrdinalIgnoreCase)) curName = v;
                        else if (string.Equals(k, "IsRelative", StringComparison.OrdinalIgnoreCase)) curRel = (v == "1");
                    }
                    flush();
                }
                catch
                {
                }
            }

            string profilesDir = Path.Combine(roaming, "Profiles");
            if (Directory.Exists(profilesDir))
            {
                try
                {
                    string[] dirs = Directory.GetDirectories(profilesDir);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    foreach (string dir in dirs)
                    {
                        addRecord(Path.GetFileName(dir), dir, null);
                    }
                }
                catch
                {
                }
            }

            return results;
        }

        public static List<ProfileRecord> CollectAllProfiles(string[] selectedBrowsers, string protectedFilePath)
        {
            string[] browsers = selectedBrowsers ?? AllBrowserKeys;
            ProtectedRules rules = LoadProtectedRules(protectedFilePath);
            Dictionary<string, BrowserSpec> chromiumCfg = GetChromiumConfigs();

            var perBrowser = new ConcurrentDictionary<string, List<ProfileRecord>>();
            Parallel.ForEach(browsers, key =>
            {
                BrowserSpec spec;
                if (chromiumCfg.TryGetValue(key, out spec))
                {
                    perBrowser[key] = CollectChromiumProfiles(spec, rules);
                }
                else if (string.Equals(key, "firefox", StringComparison.OrdinalIgnoreCase))
                {
                    perBrowser[key] = CollectFirefoxProfiles(rules);
                }
            });

            var combined = new List<ProfileRecord>();
            foreach (string key in browsers)
            {
                List<ProfileRecord> chunk;
                if (perBrowser.TryGetValue(key, out chunk)) combined.AddRange(chunk);
            }
            return combined;
        }

        private static int ScoreRecord(ProfileRecord rec, string[] tokens, string joined)
        {
            int tier = 4;
            string first = tokens[0];
            if (rec.FolderNorm == joined || rec.FolderNorm == first)
            {
                tier = 0;
            }
            else if (rec.EmailsNorm.Any(e => e == joined || e.StartsWith(first, StringComparison.Ordinal)))
            {
                tier = 1;
            }
            else if (rec.EmailsNorm.Any(e => tokens.All(tok => e.Contains(tok))))
            {
                tier = 2;
            }
            else if (rec.NameNorm.StartsWith(first, StringComparison.Ordinal) || tokens.All(tok => rec.NameNorm.Contains(tok)))
            {
                tier = 3;
            }
            int browserOrder = Array.IndexOf(AllBrowserKeys, rec.Browser);
            if (browserOrder < 0) browserOrder = 99;
            int protectedRank = rec.Protected ? 0 : 1;
            return (tier * 1000) + (browserOrder * 10) + protectedRank;
        }

        public static List<ProfileRecord> FilterProfiles(List<ProfileRecord> allProfiles, string query, string browserFilter)
        {
            IEnumerable<ProfileRecord> pool = string.Equals(browserFilter, "all", StringComparison.OrdinalIgnoreCase)
                ? allProfiles
                : allProfiles.Where(p => string.Equals(p.Browser, browserFilter, StringComparison.OrdinalIgnoreCase));

            string[] tokens = NormalizeText(query)
                .Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            if (tokens.Length == 0) return pool.ToList();

            string joined = string.Join(" ", tokens);
            var matched = new List<ProfileRecord>();
            foreach (ProfileRecord p in pool)
            {
                bool allMatch = true;
                for (int i = 0; i < tokens.Length; i++)
                {
                    if (p.SearchBlob.IndexOf(tokens[i], StringComparison.Ordinal) < 0)
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch) matched.Add(p);
            }

            matched.Sort((a, b) =>
            {
                int cmp = ScoreRecord(a, tokens, joined).CompareTo(ScoreRecord(b, tokens, joined));
                if (cmp != 0) return cmp;
                return CompareFolders(a.Folder, b.Folder);
            });
            return matched;
        }

        private static string FindExecutable(string[] candidates)
        {
            if (candidates == null) return null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private static string QuoteArg(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        public static LaunchSpec BuildLaunchSpec(ProfileRecord rec)
        {
            if (string.Equals(rec.Browser, "firefox", StringComparison.OrdinalIgnoreCase))
            {
                string fxExe = FindExecutable(new[]
                {
                    Expand(@"%ProgramFiles%\Mozilla Firefox\firefox.exe"),
                    Expand(@"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe"),
                    Expand(@"%LOCALAPPDATA%\Mozilla Firefox\firefox.exe"),
                });
                if (string.IsNullOrEmpty(fxExe))
                {
                    throw new FileNotFoundException("Không tìm thấy file chạy Mozilla Firefox.");
                }
                string args;
                if (!string.IsNullOrEmpty(rec.FirefoxIniName))
                {
                    args = "-P " + QuoteArg(rec.FirefoxIniName);
                }
                else
                {
                    string targetPath = !string.IsNullOrEmpty(rec.FirefoxPath)
                        ? rec.FirefoxPath
                        : Expand(@"%APPDATA%\Mozilla\Firefox\Profiles\" + rec.Folder);
                    args = "-profile " + QuoteArg(targetPath);
                }
                return new LaunchSpec
                {
                    FileName = fxExe,
                    Arguments = args,
                    BrowserLabel = "Mozilla Firefox",
                    Preview = QuoteArg(fxExe) + " " + args,
                };
            }

            Dictionary<string, BrowserSpec> cfgs = GetChromiumConfigs();
            BrowserSpec cfg;
            if (!cfgs.TryGetValue(rec.Browser, out cfg))
            {
                throw new InvalidOperationException("Trình duyệt không được hỗ trợ: " + rec.Browser);
            }

            string exe = FindExecutable(cfg.ExeCandidates);
            if (!string.IsNullOrEmpty(exe))
            {
                string args = !string.IsNullOrEmpty(rec.Folder)
                    ? QuoteArg("--profile-directory=" + rec.Folder)
                    : "";
                return new LaunchSpec
                {
                    FileName = exe,
                    Arguments = args,
                    BrowserLabel = cfg.Label,
                    Preview = string.IsNullOrEmpty(args) ? QuoteArg(exe) : QuoteArg(exe) + " " + args,
                };
            }

            if (!string.IsNullOrEmpty(cfg.AppFamily))
            {
                if (!string.IsNullOrEmpty(rec.Folder) && rec.Folder != "Default")
                {
                    throw new InvalidOperationException(
                        string.Format("{0} bản Store (MSIX) không hỗ trợ mở thẳng profile '{1}' qua dòng lệnh.", cfg.Label, rec.Folder)
                    );
                }
                string target = string.Format(@"shell:AppsFolder\{0}!Arc", cfg.AppFamily);
                return new LaunchSpec
                {
                    FileName = "explorer.exe",
                    Arguments = target,
                    BrowserLabel = cfg.Label,
                    Preview = "explorer.exe " + target,
                };
            }

            throw new FileNotFoundException("Không tìm thấy file chạy " + cfg.Label + ".");
        }

        public static LaunchSpec LaunchProfile(ProfileRecord rec, bool dryRun)
        {
            LaunchSpec spec = BuildLaunchSpec(rec);
            if (!dryRun)
            {
                var psi = new ProcessStartInfo
                {
                    FileName = spec.FileName,
                    Arguments = spec.Arguments,
                    UseShellExecute = false,
                };
                Process.Start(psi);
            }
            return spec;
        }

        public static string GetNextChromiumProfileFolder(string browserKey, int minReserved)
        {
            Dictionary<string, BrowserSpec> cfgs = GetChromiumConfigs();
            BrowserSpec spec;
            if (!cfgs.TryGetValue(browserKey, out spec))
            {
                throw new InvalidOperationException("Trình duyệt không hỗ trợ tạo profile nhanh: " + browserKey);
            }

            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int maxNum = 0;

            if (Directory.Exists(spec.UserDataDir))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(spec.UserDataDir))
                    {
                        string name = Path.GetFileName(dir);
                        existing.Add(name);
                        Match m = ProfileNumberRegex.Match(name);
                        if (m.Success)
                        {
                            int n;
                            if (int.TryParse(m.Groups[1].Value, out n) && n > maxNum) maxNum = n;
                        }
                    }
                }
                catch
                {
                }
            }

            Dictionary<string, object> lsDict = ReadJsonDict(Path.Combine(spec.UserDataDir, "Local State"));
            Dictionary<string, object> profSection = GetDict(lsDict, "profile");
            Dictionary<string, object> infoCache = GetDict(profSection, "info_cache") ?? new Dictionary<string, object>();

            int profilesCreated = 0;
            object rawCreated;
            if (profSection != null && profSection.TryGetValue("profiles_created", out rawCreated) && rawCreated != null)
            {
                try { profilesCreated = Convert.ToInt32(rawCreated); } catch { profilesCreated = 0; }
            }

            foreach (string key in infoCache.Keys)
            {
                Match m = ProfileNumberRegex.Match(key);
                if (m.Success)
                {
                    int n;
                    if (int.TryParse(m.Groups[1].Value, out n) && n > maxNum) maxNum = n;
                }
            }

            int nextNum = Math.Max(1, Math.Max(maxNum + 1, Math.Max(profilesCreated, minReserved)));
            while (existing.Contains("Profile " + nextNum) || infoCache.ContainsKey("Profile " + nextNum))
            {
                nextNum++;
            }
            return "Profile " + nextNum;
        }

        public static LaunchSpec CreateNewChromiumProfile(string browserKey, bool dryRun, int minReserved, out string newFolder)
        {
            newFolder = GetNextChromiumProfileFolder(browserKey, minReserved);
            var rec = new ProfileRecord
            {
                Browser = browserKey,
                Folder = newFolder,
            };
            return LaunchProfile(rec, dryRun);
        }
    }

    internal static class Program
    {
        private const string AppUserModelId = "BrowserProfileLauncher.App.1";
        private const int VK_CONTROL = 0x11;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private static bool IsControlKeyDown()
        {
            try
            {
                return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            }
            catch
            {
                return false;
            }
        }

        private static void ConfigureDpiAndAppId()
        {
            try { SetCurrentProcessExplicitAppUserModelID(AppUserModelId); } catch { }
            try
            {
                SetProcessDpiAwareness(2);
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        private static void AttachUtf8Console()
        {
            if (Console.IsOutputRedirected)
            {
                try
                {
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
                }
                catch
                {
                }
                return;
            }
            try
            {
                AttachConsole(-1);
            }
            catch
            {
            }
            try
            {
                Console.OutputEncoding = Encoding.UTF8;
            }
            catch
            {
            }
        }

        private static int RunCli(string searchQuery, string openQuery, string newProfileBrowser, string[] browsers, string protectedFile, bool dryRun)
        {
            AttachUtf8Console();

            if (!string.IsNullOrEmpty(newProfileBrowser))
            {
                string folder;
                LaunchSpec spec = ProfileRepository.CreateNewChromiumProfile(newProfileBrowser, dryRun, 0, out folder);
                Console.WriteLine("{0}Tạo & mở {1} mới | {2}", dryRun ? "[DRY-RUN] " : "", spec.BrowserLabel, folder);
                Console.WriteLine("Lệnh: {0}", spec.Preview);
                return 0;
            }

            List<ProfileRecord> all = ProfileRepository.CollectAllProfiles(browsers, protectedFile);
            if (openQuery != null)
            {
                string q = openQuery.Trim();
                List<ProfileRecord> matches = ProfileRepository.FilterProfiles(all, q, "all");
                if (matches.Count == 0)
                {
                    Console.WriteLine("[ERR] Không tìm thấy profile nào khớp với '{0}'.", q);
                    return 1;
                }

                ProfileRecord chosen = null;
                if (matches.Count == 1)
                {
                    chosen = matches[0];
                }
                else
                {
                    string qNorm = ProfileRepository.NormalizeText(q);
                    var exactFolder = matches.Where(m => m.FolderNorm == qNorm).ToList();
                    var exactEmail = matches.Where(m => m.EmailsNorm.Contains(qNorm)).ToList();
                    if (exactFolder.Count == 1) chosen = exactFolder[0];
                    else if (exactEmail.Count == 1) chosen = exactEmail[0];
                }

                if (chosen == null)
                {
                    PrintTable(matches);
                    Console.WriteLine("Có nhiều profile khớp. Hãy nhập từ khóa cụ thể hơn.");
                    return 2;
                }

                LaunchSpec spec = ProfileRepository.LaunchProfile(chosen, dryRun);
                Console.WriteLine("{0}Mở {1} | {2} | {3}", dryRun ? "[DRY-RUN] " : "", spec.BrowserLabel, chosen.Folder, chosen.Name);
                Console.WriteLine("Lệnh: {0}", spec.Preview);
                return 0;
            }

            List<ProfileRecord> found = ProfileRepository.FilterProfiles(all, searchQuery ?? "", "all");
            PrintTable(found);
            return 0;
        }

        private static void PrintTable(List<ProfileRecord> matches)
        {
            if (matches.Count == 0)
            {
                Console.WriteLine("Không tìm thấy profile nào khớp.");
                return;
            }
            Console.WriteLine("Tìm thấy {0} profile:", matches.Count);
            for (int i = 0; i < matches.Count; i++)
            {
                ProfileRecord rec = matches[i];
                string badge = rec.Protected ? " [GIỮ]" : "";
                Console.WriteLine(
                    "{0,3}. {1,-8} | {2,-14} | {3}{4} | {5}",
                    i + 1,
                    rec.BrowserShort,
                    rec.Folder,
                    rec.Name,
                    badge,
                    rec.EmailsDisplay
                );
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Stopwatch appTimer = Stopwatch.StartNew();
            string searchQuery = null;
            string openQuery = null;
            var browsers = new List<string>();
            string protectedFile = null;
            bool dryRun = false;
            bool benchMode = false;
            string newProfileBrowser = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--search" && i + 1 < args.Length) searchQuery = args[++i];
                else if (a == "--open" && i + 1 < args.Length) openQuery = args[++i];
                else if (a == "--protected-file" && i + 1 < args.Length) protectedFile = args[++i];
                else if (a == "--dry-run") dryRun = true;
                else if (a == "--new-edge") newProfileBrowser = "edge";
                else if (a == "--new-chrome") newProfileBrowser = "chrome";
                else if (a == "--new-quick") newProfileBrowser = AppSettings.Load().QuickCreateBrowser;
                else if (a == "--new-profile" && i + 1 < args.Length) newProfileBrowser = args[++i].ToLowerInvariant();
                else if (a == "--bench") benchMode = true;
                else if (a == "--browsers")
                {
                    while (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    {
                        browsers.Add(args[++i].ToLowerInvariant());
                    }
                }
            }

            string[] browserArr = browsers.Count > 0 ? browsers.ToArray() : ProfileRepository.AllBrowserKeys;
            if (!string.IsNullOrEmpty(newProfileBrowser) || searchQuery != null || openQuery != null)
            {
                return RunCli(searchQuery, openQuery, newProfileBrowser, browserArr, protectedFile, dryRun);
            }

            // Ctrl + Click on Taskbar / Explorer icon -> instantly create & launch a new profile in the user's chosen browser
            if (!benchMode && args.Length == 0 && IsControlKeyDown())
            {
                string quickBrowser = AppSettings.Load().QuickCreateBrowser;
                try
                {
                    string folder;
                    ProfileRepository.CreateNewChromiumProfile(quickBrowser, false, 0, out folder);
                    return 0;
                }
                catch (Exception ex)
                {
                    ConfigureDpiAndAppId();
                    Application.EnableVisualStyles();
                    MessageBox.Show(ex.Message, "Không thể tạo profile mới (" + quickBrowser + ")", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

            if (benchMode) AttachUtf8Console();
            ConfigureDpiAndAppId();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(browserArr, protectedFile, "", benchMode, appTimer));
            return 0;
        }
    }
}
