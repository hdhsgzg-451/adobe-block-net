using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Adobe 盗版提示解除器")]
[assembly: AssemblyProduct("Adobe 盗版提示解除器")]
[assembly: AssemblyDescription("按软件单独断开 / 恢复 Adobe 系软件联网，阻止正版（盗版）检测弹窗")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace AdobeBlockNet
{
    internal class AdobeItem
    {
        public string Path;
        public bool Shared;
        public List<string> Exes = new List<string>();
        public Bitmap Icon;

        public string Name
        {
            get
            {
                string leaf = System.IO.Path.GetFileName(Path.TrimEnd('\\'));
                return leaf;
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string[] modes = new string[] { "--scan", "--block", "--unblock", "--restore", "--status" };
            bool isCli = args.Length > 0 && Array.IndexOf(modes, args[0].ToLowerInvariant()) >= 0;
            if (isCli)
            {
                Environment.ExitCode = Cli.Run(args);
                return;
            }
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    Exception ex = e.ExceptionObject as Exception;
                    File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adbn_crash.txt"),
                        DateTime.Now.ToString("HH:mm:ss") + " " + (ex == null ? "unknown" : ex.ToString()) + Environment.NewLine);
                }
                catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                MessageBox.Show("程序出错：" + e.Exception.Message, "Adobe 盗版提示解除器");
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal static class Util
    {
        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    internal static class Scanner
    {
        private static readonly HashSet<string> Prune = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows", "$recycle.bin", "system volume information", "recovery", "perflogs", "msocache",
            "config.msi", "windows.old", "$windows.~bt", "$windows.~ws", "node_modules", ".git", ".svn",
            "appdata", "winsxs", "driverstore", "assembly", "installer", "servicing", "packages",
            "microsoft.net", "internet explorer", "windows defender", "windows nt", "boot", "efi",
            "resources", "locales", "plugins", "plug-ins", "lib", "libs", "include", "samples",
            "redist", "redistributable", "x86", "x64", "amd64", "arm64", "python", "docs", "help",
            "logs", "cache", "caches"
        };

        private static readonly string[] ExeHints = new string[]
        {
            "photoshop", "illustrator", "indesign", "incopy", "premiere", "afterfx", "after effects",
            "audition", "acrobat", "acrord32", "lightroom", "animate", "dreamweaver", "media encoder",
            "amecommand", "character animator", "bridge", "dimension", "substance", "adobe", "prelude",
            "framemaker", "captivate", "robohelp", "ccx", "coresync", "dynamiclink", "adobegc"
        };

        private static readonly Dictionary<string, bool> ExeCache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private static bool HasWord(string s, string word)
        {
            return s != null && s.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsSelfTool(string path)
        {
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                return HasWord(vi.ProductName, "盗版提示") || HasWord(vi.FileDescription, "盗版提示");
            }
            catch { return false; }
        }

        private static bool IsAdobeExe(string path)
        {
            bool cached;
            if (ExeCache.TryGetValue(path, out cached)) return cached;
            bool result = false;
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                bool self = HasWord(vi.ProductName, "盗版提示") || HasWord(vi.FileDescription, "盗版提示");
                if (!self && (HasWord(vi.CompanyName, "adobe") || HasWord(vi.ProductName, "adobe") || HasWord(vi.FileDescription, "adobe")))
                    result = true;
            }
            catch { }
            if (!result && !IsSelfTool(path))
            {
                string name = System.IO.Path.GetFileName(path).ToLowerInvariant();
                foreach (string h in ExeHints)
                {
                    if (name.StartsWith(h)) { result = true; break; }
                }
            }
            ExeCache[path] = result;
            return result;
        }

        private static bool IsProductDir(string dir)
        {
            string leaf = System.IO.Path.GetFileName(dir.TrimEnd('\\')).ToLowerInvariant();
            bool adobeName = leaf.IndexOf("adobe") >= 0;
            string[] probes = new string[] { dir, System.IO.Path.Combine(dir, "Support Files") };
            foreach (string probe in probes)
            {
                string[] files;
                try { files = Directory.GetFiles(probe, "*.exe"); }
                catch { continue; }
                if (files.Length == 0) continue;

                bool nameHit = false;
                foreach (string f in files)
                {
                    if (IsSelfTool(f)) continue;
                    string n = System.IO.Path.GetFileName(f).ToLowerInvariant();
                    foreach (string h in ExeHints)
                    {
                        if (n.StartsWith(h)) { nameHit = true; break; }
                    }
                    if (nameHit) break;
                }
                if (!nameHit && !adobeName) continue;

                int checkedCount = 0;
                foreach (string f in files)
                {
                    if (checkedCount >= 8) break;
                    checkedCount++;
                    if (IsAdobeExe(f)) return true;
                }
                if (nameHit) return true;
            }
            return false;
        }

        private static bool IsReparse(string dir)
        {
            try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        private static string[] SafeDirs(string dir)
        {
            try { return Directory.GetDirectories(dir); }
            catch { return new string[0]; }
        }

        private static void ScanTree(string baseDir, int maxDepth, List<AdobeItem> found,
                                     HashSet<string> visited, Action<string> progress, int budget)
        {
            Queue<KeyValuePair<string, int>> queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(baseDir, 0));
            while (queue.Count > 0)
            {
                KeyValuePair<string, int> cur = queue.Dequeue();
                string dir = cur.Key;
                int depth = cur.Value;
                if (!visited.Add(dir + "|" + (maxDepth - depth))) continue;
                if (visited.Count > budget) return;

                if (depth > 0 && IsProductDir(dir))
                {
                    AdobeItem it = new AdobeItem();
                    it.Path = dir;
                    found.Add(it);
                }
                if (depth >= maxDepth) continue;
                foreach (string sub in SafeDirs(dir))
                {
                    string name = System.IO.Path.GetFileName(sub).ToLowerInvariant();
                    if (Prune.Contains(name)) continue;
                    if (IsReparse(sub)) continue;
                    queue.Enqueue(new KeyValuePair<string, int>(sub, depth + 1));
                }
            }
        }

        private static List<string> WalkExes(string dir, int depth, List<string> acc)
        {
            if (depth > 8 || acc.Count > 3000) return acc;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.exe")) acc.Add(f);
                foreach (string d in Directory.GetDirectories(dir))
                {
                    if (IsReparse(d)) continue;
                    WalkExes(d, depth + 1, acc);
                }
            }
            catch { }
            return acc;
        }

        public static List<AdobeItem> FindAll(Action<string> progress)
        {
            List<string> drives = new List<string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType == DriveType.Fixed && d.IsReady) drives.Add(d.RootDirectory.FullName);
                }
                catch { }
            }
            progress("检测到固定磁盘 " + drives.Count + " 个");

            List<AdobeItem> found = new List<AdobeItem>();
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string root in drives)
            {
                progress("① 扫描盘根目录：" + root);
                ScanTree(root, 2, found, visited, progress, 60000);
            }
            foreach (string root in drives)
            {
                string pf = System.IO.Path.Combine(root, "Program Files");
                if (Directory.Exists(pf))
                {
                    progress("② 扫描：" + pf);
                    ScanTree(pf, 3, found, visited, progress, 60000);
                }
            }
            foreach (string root in drives)
            {
                string pf = System.IO.Path.Combine(root, "Program Files (x86)");
                if (Directory.Exists(pf))
                {
                    progress("③ 扫描：" + pf);
                    ScanTree(pf, 3, found, visited, progress, 60000);
                }
            }
            string[] keys = new string[] { "software", "软件", "ruanjian", "adobe" };
            foreach (string root in drives)
            {
                foreach (string sub in SafeDirs(root))
                {
                    string leaf = System.IO.Path.GetFileName(sub).Trim().ToLowerInvariant();
                    bool hit = false;
                    foreach (string k in keys) if (leaf == k) { hit = true; break; }
                    if (!hit) continue;
                    progress("④ 扫描：" + sub);
                    ScanTree(sub, 3, found, visited, progress, 60000);
                }
            }
            foreach (string root in drives)
            {
                string[] pfNames = new string[] { "Program Files", "Program Files (x86)" };
                foreach (string pf in pfNames)
                {
                    string common = System.IO.Path.Combine(root, pf, "Common Files", "Adobe");
                    if (Directory.Exists(common))
                    {
                        AdobeItem it = new AdobeItem();
                        it.Path = common;
                        it.Shared = true;
                        found.Add(it);
                        progress("共享组件：" + common);
                    }
                }
            }

            List<AdobeItem> unique = new List<AdobeItem>();
            string lastName = null;
            foreach (AdobeItem it in found)
            {
                if (lastName != null && string.Equals(lastName, it.Path, StringComparison.OrdinalIgnoreCase)) continue;
                lastName = it.Path;
                unique.Add(it);
            }
            found = unique;

            found.Sort(delegate(AdobeItem a, AdobeItem b) { return a.Path.Length.CompareTo(b.Path.Length); });
            List<AdobeItem> result = new List<AdobeItem>();
            foreach (AdobeItem it in found)
            {
                bool nested = false;
                foreach (AdobeItem kept in result)
                {
                    if (it.Path.StartsWith(kept.Path + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    { nested = true; break; }
                }
                if (!nested) result.Add(it);
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AdobeItem it in result)
            {
                List<string> exes = WalkExes(it.Path, 0, new List<string>());
                foreach (string e in exes)
                {
                    if (seen.Add(e)) it.Exes.Add(e);
                }
            }
            string selfExe = Application.ExecutablePath;
            string selfDir = System.IO.Path.GetDirectoryName(selfExe).TrimEnd('\\');
            foreach (AdobeItem it in result)
            {
                it.Exes.RemoveAll(delegate(string e) { return string.Equals(e, selfExe, StringComparison.OrdinalIgnoreCase); });
            }
            result.RemoveAll(delegate(AdobeItem it)
            {
                if (it.Exes.Count == 0) return true;
                string p = it.Path.TrimEnd('\\');
                return string.Equals(p, selfDir, StringComparison.OrdinalIgnoreCase);
            });
            result.Sort(delegate(AdobeItem a, AdobeItem b) { return string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase); });
            return result;
        }

        public static Bitmap LoadIcon(List<string> exes)
        {
            string best = PickMainExe(exes);
            if (best != null)
            {
                try
                {
                    using (Icon ico = Icon.ExtractAssociatedIcon(best))
                    {
                        if (ico != null)
                        {
                            using (Bitmap b = ico.ToBitmap())
                            {
                                Bitmap small = new Bitmap(26, 26);
                                using (Graphics g = Graphics.FromImage(small))
                                {
                                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                    g.DrawImage(b, 0, 0, 26, 26);
                                }
                                return small;
                            }
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static string PickMainExe(List<string> exes)
        {
            string[] preferred = new string[]
            {
                "photoshop.exe", "illustrator.exe", "indesign.exe", "incopy.exe", "premiere pro.exe",
                "afterfx.exe", "audition.exe", "acrobat.exe", "acrord32.exe", "lightroom.exe",
                "animate.exe", "dreamweaver.exe", "media encoder.exe", "character animator.exe",
                "bridge.exe", "dimension.exe", "xd.exe", "substance"
            };
            foreach (string p in preferred)
            {
                foreach (string e in exes)
                {
                    if (System.IO.Path.GetFileName(e).ToLowerInvariant() == p) return e;
                }
            }
            string best = null;
            long bestLen = -1;
            foreach (string e in exes)
            {
                try
                {
                    long len = new FileInfo(e).Length;
                    if (len > bestLen) { bestLen = len; best = e; }
                }
                catch { }
            }
            return best;
        }
    }

    internal static class Firewall
    {
        public const string Prefix = "AdobeBlockNet-";
        private const string Remote = "1.0.0.0-126.255.255.255,128.0.0.0-223.255.255.255";

        private static string Clean(string name)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-')
                    sb.Append(c);
                else if (c == ' ')
                    sb.Append('_');
            }
            string s = sb.ToString();
            if (s.Length > 40) s = s.Substring(0, 40);
            if (s.Length == 0) s = "app";
            return s;
        }

        public static string RuleName(string exe)
        {
            byte[] hash;
            using (SHA1 sha = SHA1.Create())
            {
                hash = sha.ComputeHash(Encoding.Unicode.GetBytes(exe.ToLowerInvariant()));
            }
            string h = BitConverter.ToString(hash, 0, 4).Replace("-", "");
            return Prefix + h + "-" + Clean(System.IO.Path.GetFileName(exe));
        }

        private static int lastExit;

        private static string RunNetsh(string arguments)
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh.exe", arguments);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.Default;
            psi.StandardErrorEncoding = Encoding.Default;
            Process p = Process.Start(psi);
            string o = p.StandardOutput.ReadToEnd();
            string e = p.StandardError.ReadToEnd();
            p.WaitForExit();
            lastExit = p.ExitCode;
            return o + e;
        }

        public static HashSet<string> ExistingNames()
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string text = RunNetsh("advfirewall firewall show rule name=all dir=out");
                Match m = Regex.Match(text, "AdobeBlockNet-[0-9A-Fa-f]{8}-[A-Za-z0-9._-]*");
                while (m.Success)
                {
                    names.Add(m.Value);
                    m = m.NextMatch();
                }
            }
            catch { }
            return names;
        }

        private static List<string> StaleRules(HashSet<string> have, IList<string> exes)
        {
            HashSet<string> hashNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string e in exes)
            {
                hashNames.Add(RuleName(e));
                suffixes.Add("-" + Clean(System.IO.Path.GetFileName(e)));
            }
            List<string> stale = new List<string>();
            foreach (string n in have)
            {
                if (hashNames.Contains(n)) continue;
                foreach (string s in suffixes)
                {
                    if (n.EndsWith(s, StringComparison.OrdinalIgnoreCase)) { stale.Add(n); break; }
                }
            }
            return stale;
        }

        public static int Block(IList<string> exes, Action<string> log)
        {
            HashSet<string> have = ExistingNames();
            int purged = 0;
            foreach (string n in StaleRules(have, exes))
            {
                RunNetsh("advfirewall firewall delete rule name=\"" + n + "\" dir=out");
                if (lastExit == 0) { purged++; have.Remove(n); }
            }
            if (purged > 0) log("  已清理旧规则 " + purged + " 条");

            int ok = 0, skip = 0, fail = 0;
            foreach (string exe in exes)
            {
                string name = RuleName(exe);
                if (have.Contains(name)) { skip++; continue; }
                string arguments = "advfirewall firewall add rule name=\"" + name + "\" dir=out action=block program=\"" +
                                   exe + "\" enable=yes profile=any remoteip=" + Remote;
                try
                {
                    string res = RunNetsh(arguments);
                    if (lastExit == 0) { ok++; have.Add(name); }
                    else
                    {
                        fail++;
                        if (fail <= 3) log("  失败 " + System.IO.Path.GetFileName(exe) + "：" + res.Trim());
                    }
                }
                catch (Exception ex) { fail++; log("  失败 " + System.IO.Path.GetFileName(exe) + "：" + ex.Message); }
            }
            if (skip > 0) log("  （" + skip + " 个程序原本就已断开）");
            return ok;
        }

        public static int Unblock(IList<string> exes, Action<string> log)
        {
            HashSet<string> have = ExistingNames();
            List<string> targets = new List<string>(StaleRules(have, exes));
            foreach (string e in exes)
            {
                string n = RuleName(e);
                if (have.Contains(n)) targets.Add(n);
            }
            int ok = 0;
            foreach (string n in targets)
            {
                RunNetsh("advfirewall firewall delete rule name=\"" + n + "\" dir=out");
                if (lastExit == 0) ok++;
            }
            return ok;
        }
        public static int RemoveAll(Action<string> log)
        {
            int removed = 0;
            try
            {
                HashSet<string> names = ExistingNames();
                foreach (string n in names)
                {
                    RunNetsh("advfirewall firewall delete rule name=\"" + n + "\" dir=out");
                    if (lastExit == 0) removed++;
                }
            }
            catch (Exception ex) { log("防火墙访问失败：" + ex.Message); }
            return removed;
        }
    }

    internal static class HostsUtil
    {
        private const string Begin = "# ==== AdobeBlockNet BEGIN ====";
        private const string End = "# ==== AdobeBlockNet END ====";

        private static string HostsPath
        {
            get { return System.IO.Path.Combine(Environment.SystemDirectory, "drivers\\etc\\hosts"); }
        }

        private static readonly string[] Domains = new string[]
        {
            "adobe.com", "www.adobe.com", "accounts.adobe.com", "genuine.adobe.com", "prod.adobegenuine.com",
            "activate.adobe.com", "practivate.adobe.com", "license.adobe.com", "lm.licenses.adobe.com",
            "cc-api-data.adobe.io", "ccmdls.adobe.com", "ims-na1.adobelogin.com", "na1r.services.adobe.com",
            "swupmf.adobe.com", "armmf.adobe.com", "ags.adobe.io", "abtest.adobe.com"
        };

        public static bool Apply(bool on, Action<string> log)
        {
            try
            {
                string hp = HostsPath;
                if (!File.Exists(hp)) { log("hosts 文件不存在，跳过"); return false; }

                string backup = hp + ".adobeblock.bak";
                if (!File.Exists(backup)) File.Copy(hp, backup, true);

                List<string> kept = new List<string>();
                bool inBlock = false;
                foreach (string line in File.ReadAllLines(hp))
                {
                    if (line.Trim() == Begin) { inBlock = true; continue; }
                    if (line.Trim() == End) { inBlock = false; continue; }
                    if (!inBlock) kept.Add(line);
                }
                if (on)
                {
                    kept.Add(Begin);
                    foreach (string d in Domains)
                    {
                        kept.Add("127.0.0.1 " + d);
                        kept.Add("::1 " + d);
                    }
                    kept.Add(End);
                }
                File.WriteAllLines(hp, kept.ToArray(), new UTF8Encoding(false));
                log(on ? ("已写入 hosts 屏蔽（" + Domains.Length + " 个域名）") : "已移除 hosts 屏蔽");
                return true;
            }
            catch (Exception ex)
            {
                log("hosts 处理失败：" + ex.Message);
                return false;
            }
        }
    }

    internal static class Cli
    {
        public static int Run(string[] args)
        {
            string mode = args[0].ToLowerInvariant();
            string logPath = args.Length > 1 ? args[1] : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adobeblocknet_cli.log");
            bool hosts = Array.IndexOf(args, "--hosts") >= 0;
            try { File.WriteAllText(logPath, "", Encoding.UTF8); }
            catch { }
            Action<string> log = delegate(string s)
            {
                try { File.AppendAllText(logPath, s + "\r\n", Encoding.UTF8); }
                catch { }
            };

            try
            {
                if (mode == "--scan")
                {
                    List<AdobeItem> items = Scanner.FindAll(log);
                    foreach (AdobeItem it in items)
                        log("ITEM\t" + (it.Shared ? "SHARED" : "APP") + "\t" + it.Exes.Count + "\t" + it.Path);
                    log("TOTAL\t" + items.Count);
                    return 0;
                }
                if (mode == "--status")
                {
                    HashSet<string> names = Firewall.ExistingNames();
                    foreach (string n in names) log("RULE\t" + n);
                    log("COUNT\t" + names.Count);
                    return 0;
                }
                if (!Util.IsAdmin())
                {
                    log("ERROR\t需要管理员权限");
                    return 2;
                }
                if (mode == "--block" || mode == "--unblock")
                {
                    string listPath = args.Length > 2 ? args[2] : null;
                    List<string> exes = new List<string>();
                    if (listPath != null && File.Exists(listPath))
                    {
                        foreach (string l in File.ReadAllLines(listPath))
                        {
                            string t = l.Trim();
                            if (t.Length > 0) exes.Add(t);
                        }
                    }
                    exes = exes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (exes.Count == 0) { log("ERROR\t没有可处理的程序"); return 4; }
                    if (mode == "--block")
                    {
                        int n = Firewall.Block(exes, log);
                        log("RESULT\tblocked=" + n + " total=" + exes.Count);
                        if (hosts) HostsUtil.Apply(true, log);
                    }
                    else
                    {
                        int n = Firewall.Unblock(exes, log);
                        log("RESULT\tunblocked=" + n + " total=" + exes.Count);
                    }
                    return 0;
                }
                if (mode == "--restore")
                {
                    int n = Firewall.RemoveAll(log);
                    HostsUtil.Apply(false, log);
                    log("RESULT\tremoved=" + n);
                    return 0;
                }
            }
            catch (Exception ex)
            {
                log("EXCEPTION\t" + ex.Message);
                return 3;
            }
            log("ERROR\t未知参数 " + mode);
            return 1;
        }
    }

    internal class MainForm : Form
    {
        private DataGridView grid;
        private Button btnScan, btnAdd, btnRemove, btnRefresh, btnBlockAll, btnRestoreAll;
        private CheckBox chkHosts;
        private TextBox txtLog;
        private Label lblStatus;
        private ProgressBar bar;
        private readonly List<AdobeItem> items = new List<AdobeItem>();
        private bool busy = false;

        private const int ColIcon = 0;
        private const int ColName = 1;
        private const int ColPath = 2;
        private const int ColCount = 3;
        private const int ColState = 4;
        private const int ColBlock = 5;
        private const int ColUnblock = 6;

        public MainForm()
        {
            BuildUi();
            AppendLog("提示：先「自动搜索」或「添加文件夹」，然后可以逐个软件单独断开 / 恢复，也可以一键全部断开。");
            AppendLog("只改 Windows 防火墙规则（+ 可选 hosts），不修改任何 Adobe 文件；随时可一键恢复。");
            if (!Util.IsAdmin())
                AppendLog("⚠ 当前不是管理员运行：断开 / 恢复会失败，请右键「以管理员身份运行」。");
        }

        private void BuildUi()
        {
            SuspendLayout();
            Text = "Adobe 盗版提示解除器 v1.1";
            ClientSize = new Size(1000, 640);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(40, 40);
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label info = new Label();
            info.SetBounds(12, 8, 976, 40);
            info.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            info.Text = "每个软件一行：点该行的「断开」只断这一个，点「恢复」只恢复这一个；也可以一键全部断开 / 全部恢复。\r\n" +
                        "断开后该软件无法联网做正版检测，就不会再弹盗版提示（本地编辑、导出不受影响）。";
            Controls.Add(info);

            btnScan = MakeButton("① 自动搜索", 12, 52, 110);
            btnScan.Click += delegate { StartScan(); };
            Controls.Add(btnScan);

            btnAdd = MakeButton("添加文件夹…", 128, 52, 118);
            btnAdd.Click += delegate { AddFolder(); };
            Controls.Add(btnAdd);

            btnRemove = MakeButton("删除选中行", 252, 52, 96);
            btnRemove.Click += delegate { RemoveSelectedRow(); };
            Controls.Add(btnRemove);

            btnRefresh = MakeButton("刷新状态", 354, 52, 92);
            btnRefresh.Click += delegate { RefreshStatus(); };
            Controls.Add(btnRefresh);

            btnBlockAll = MakeButton("全部断开", 452, 52, 100);
            btnBlockAll.Click += delegate { RunAll(true); };
            Controls.Add(btnBlockAll);

            btnRestoreAll = MakeButton("全部恢复", 558, 52, 100);
            btnRestoreAll.Click += delegate { RunAll(false); };
            Controls.Add(btnRestoreAll);

            chkHosts = new CheckBox();
            chkHosts.SetBounds(670, 56, 318, 24);
            chkHosts.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            chkHosts.Text = "全部断开时同时屏蔽 Adobe 域名";
            Controls.Add(chkHosts);

            grid = new DataGridView();
            grid.SetBounds(12, 86, 976, 424);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.RowTemplate.Height = 34;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            grid.Columns.Add(MakeImageColumn("cIcon", "图标", 40));
            grid.Columns.Add(MakeTextColumn("cName", "软件", 220));
            grid.Columns.Add(MakeTextColumn("cPath", "安装位置", 380));
            grid.Columns.Add(MakeTextColumn("cCount", "程序数", 66));
            grid.Columns.Add(MakeTextColumn("cState", "当前状态", 96));
            grid.Columns.Add(MakeButtonColumn("cBlock", "断开", 62));
            grid.Columns.Add(MakeButtonColumn("cUnblock", "恢复", 62));
            grid.Columns[ColPath].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            grid.CellContentClick += GridCellClick;
            Controls.Add(grid);

            lblStatus = new Label();
            lblStatus.SetBounds(12, 518, 700, 20);
            lblStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lblStatus.Text = "就绪";
            Controls.Add(lblStatus);

            bar = new ProgressBar();
            bar.SetBounds(720, 516, 268, 18);
            bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.Add(bar);

            txtLog = new TextBox();
            txtLog.SetBounds(12, 544, 976, 84);
            txtLog.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.White;
            Controls.Add(txtLog);

            ResumeLayout(false);
        }

        private static DataGridViewImageColumn MakeImageColumn(string name, string header, int width)
        {
            DataGridViewImageColumn c = new DataGridViewImageColumn();
            c.Name = name;
            c.HeaderText = header;
            c.Width = width;
            c.ImageLayout = DataGridViewImageCellLayout.Zoom;
            c.Resizable = DataGridViewTriState.False;
            return c;
        }

        private static DataGridViewTextBoxColumn MakeTextColumn(string name, string header, int width)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.Name = name;
            c.HeaderText = header;
            c.Width = width;
            c.ReadOnly = true;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            return c;
        }

        private static DataGridViewButtonColumn MakeButtonColumn(string name, string text, int width)
        {
            DataGridViewButtonColumn c = new DataGridViewButtonColumn();
            c.Name = name;
            c.HeaderText = "";
            c.Text = text;
            c.UseColumnTextForButtonValue = true;
            c.Width = width;
            c.FlatStyle = FlatStyle.Flat;
            c.Resizable = DataGridViewTriState.False;
            return c;
        }

        private static Button MakeButton(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 28);
            return b;
        }

        private void AppendLog(string s)
        {
            if (s == null) return;
            txtLog.AppendText(s.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        private void SafeInvoke(MethodInvoker a)
        {
            if (InvokeRequired) BeginInvoke(a);
            else a();
        }

        private void SetBusy(bool on, string status)
        {
            busy = on;
            bar.Style = on ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
            bar.MarqueeAnimationSpeed = on ? 30 : 0;
            btnScan.Enabled = !on;
            btnAdd.Enabled = !on;
            btnRemove.Enabled = !on;
            btnRefresh.Enabled = !on;
            btnBlockAll.Enabled = !on;
            btnRestoreAll.Enabled = !on;
            if (status != null) lblStatus.Text = status;
        }

        private void StartScan()
        {
            if (busy) return;
            SetBusy(true, "正在搜索…（会逐个磁盘扫描，稍等）");
            AppendLog("开始搜索 Adobe 软件：盘根目录 → Program Files → Program Files (x86) → software/软件/ruanjian/adobe");
            Thread t = new Thread(delegate()
            {
                List<AdobeItem> found = null;
                string err = null;
                try
                {
                    found = Scanner.FindAll(delegate(string m) { SafeInvoke(delegate { lblStatus.Text = m; }); });
                    foreach (AdobeItem it in found) it.Icon = Scanner.LoadIcon(it.Exes);
                }
                catch (Exception ex) { err = ex.Message; }
                SafeInvoke(delegate()
                {
                    if (err != null)
                    {
                        SetBusy(false, "搜索失败：" + err);
                        AppendLog("搜索失败：" + err);
                        return;
                    }
                    Populate(found);
                    int exeCount = 0;
                    foreach (AdobeItem it in found) exeCount += it.Exes.Count;
                    AppendLog("搜索完成：找到 " + found.Count + " 个目录，共 " + exeCount + " 个可执行程序。");
                    SetBusy(false, "搜索完成：找到 " + found.Count + " 个目录 / " + exeCount + " 个程序");
                    RefreshStatus();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void Populate(List<AdobeItem> found)
        {
            items.Clear();
            grid.Rows.Clear();
            foreach (AdobeItem it in found)
            {
                items.Add(it);
                int idx = grid.Rows.Add();
                DataGridViewRow row = grid.Rows[idx];
                row.Tag = it;
                row.Cells[ColIcon].Value = it.Icon;
                row.Cells[ColName].Value = it.Shared ? ("[共享组件] " + it.Name) : it.Name;
                row.Cells[ColPath].Value = it.Path;
                row.Cells[ColCount].Value = it.Exes.Count;
                row.Cells[ColState].Value = "未检测";
                row.Cells[ColBlock].Value = "断开";
                row.Cells[ColUnblock].Value = "恢复";
            }
        }

        private void AddFolder()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 Adobe 软件的安装目录（例如 Photoshop 所在文件夹）";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string dir = dlg.SelectedPath;
                foreach (AdobeItem it in items)
                {
                    if (string.Equals(it.Path, dir, StringComparison.OrdinalIgnoreCase)) return;
                }
                AdobeItem ni = new AdobeItem();
                ni.Path = dir;
                List<string> exes = new List<string>();
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories)) exes.Add(f);
                }
                catch { }
                ni.Exes = exes;
                ni.Icon = Scanner.LoadIcon(exes);
                items.Add(ni);
                int idx = grid.Rows.Add();
                DataGridViewRow row = grid.Rows[idx];
                row.Tag = ni;
                row.Cells[ColIcon].Value = ni.Icon;
                row.Cells[ColName].Value = ni.Name;
                row.Cells[ColPath].Value = ni.Path;
                row.Cells[ColCount].Value = ni.Exes.Count;
                row.Cells[ColState].Value = "未检测";
                row.Cells[ColBlock].Value = "断开";
                row.Cells[ColUnblock].Value = "恢复";
                AppendLog("手动添加：" + dir + "（" + exes.Count + " 个程序）");
                RefreshStatus();
            }
        }

        private void RemoveSelectedRow()
        {
            if (grid.SelectedRows.Count == 0) return;
            object tag = grid.SelectedRows[0].Tag;
            grid.Rows.Remove(grid.SelectedRows[0]);
            items.Remove((AdobeItem)tag);
        }

        private void GridCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            DataGridViewRow row = grid.Rows[e.RowIndex];
            AdobeItem it = row.Tag as AdobeItem;
            if (it == null) return;
            if (e.ColumnIndex == ColBlock) ToggleItem(it, true);
            else if (e.ColumnIndex == ColUnblock) ToggleItem(it, false);
        }

        private void AskRestart()
        {
            if (MessageBox.Show(this, "修改防火墙规则需要管理员权限。\r\n现在以管理员身份重启程序吗？（会弹一次 UAC，点「是」即可）",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "提权失败：" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ToggleItem(AdobeItem it, bool block)
        {
            if (busy) return;
            if (!Util.IsAdmin()) { AskRestart(); return; }
            SetBusy(true, (block ? "正在断开 " : "正在恢复 ") + it.Name + "…");
            Thread t = new Thread(delegate()
            {
                string msg;
                try
                {
                    using (StringWriter sw = new StringWriter())
                    {
                        Action<string> log = delegate(string s) { sw.WriteLine(s); };
                        int n = block ? Firewall.Block(it.Exes, log) : Firewall.Unblock(it.Exes, log);
                        msg = (block ? "已断开 " : "已恢复 ") + it.Name + "（" + n + " 个程序）\r\n" + sw.ToString().Trim();
                    }
                }
                catch (Exception ex) { msg = "操作失败：" + ex.Message; }
                SafeInvoke(delegate()
                {
                    AppendLog(msg.Replace("\r\n", " | "));
                    SetBusy(false, "就绪");
                    RefreshStatus(it);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RunAll(bool block)
        {
            if (busy) return;
            if (items.Count == 0)
            {
                MessageBox.Show(this, "列表是空的。\r\n请先点「① 自动搜索」或「添加文件夹…」。", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!Util.IsAdmin()) { AskRestart(); return; }
            List<string> all = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AdobeItem it in items)
                foreach (string e in it.Exes)
                    if (seen.Add(e)) all.Add(e);

            SetBusy(true, block ? "正在全部断开…" : "正在全部恢复…");
            bool useHosts = chkHosts.Checked && block;
            Thread t = new Thread(delegate()
            {
                string msg;
                try
                {
                    StringBuilder sb = new StringBuilder();
                    if (block)
                    {
                        List<string> log2 = new List<string>();
                        int n = Firewall.Block(all, delegate(string s) { log2.Add(s); });
                        sb.AppendLine("全部断开：新建 " + n + " 条规则（共 " + all.Count + " 个程序）");
                        foreach (string s in log2) sb.AppendLine(s);
                        if (useHosts) HostsUtil.Apply(true, delegate(string s) { sb.AppendLine(s); });
                    }
                    else
                    {
                        int n = Firewall.RemoveAll(delegate(string s) { sb.AppendLine(s); });
                        sb.AppendLine("全部恢复：删除 " + n + " 条规则");
                        HostsUtil.Apply(false, delegate(string s) { sb.AppendLine(s); });
                    }
                    msg = sb.ToString();
                }
                catch (Exception ex) { msg = "操作失败：" + ex.Message; }
                SafeInvoke(delegate()
                {
                    AppendLog(msg.Trim().Replace("\r\n", " | "));
                    SetBusy(false, "就绪");
                    RefreshStatus();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RefreshStatus()
        {
            RefreshStatus(null);
        }

        private void RefreshStatus(AdobeItem only)
        {
            if (busy) return;
            if (!Util.IsAdmin())
            {
                foreach (DataGridViewRow r in grid.Rows)
                {
                    r.Cells[ColState].Value = "需管理员";
                    r.Cells[ColState].Style.ForeColor = Color.Gray;
                }
                return;
            }
            SetBusy(true, "正在读取防火墙状态…");
            Thread t = new Thread(delegate()
            {
                HashSet<string> have;
                try { have = Firewall.ExistingNames(); }
                catch { have = new HashSet<string>(); }
                SafeInvoke(delegate()
                {
                    foreach (DataGridViewRow row in grid.Rows)
                    {
                        AdobeItem it = row.Tag as AdobeItem;
                        if (it == null) continue;
                        if (only != null && !ReferenceEquals(it, only)) continue;
                        int total = it.Exes.Count;
                        int blocked = 0;
                        foreach (string e in it.Exes)
                        {
                            if (have.Contains(Firewall.RuleName(e))) blocked++;
                        }
                        string state;
                        Color color;
                        if (blocked == 0) { state = "联网中"; color = Color.ForestGreen; }
                        else if (blocked >= total) { state = "已断开"; color = Color.Firebrick; }
                        else { state = "部分断开 " + blocked + "/" + total; color = Color.DarkOrange; }
                        row.Cells[ColState].Value = state;
                        row.Cells[ColState].Style.ForeColor = color;
                    }
                    SetBusy(false, "就绪");
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
