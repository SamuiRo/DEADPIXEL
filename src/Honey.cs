using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DeadPixel
{
    // Файли-пастки (рецепт Setup «honeyfiles»). Windows пише в журнал безпеки, хто відкрив пастку (подія 4663),
    // а завдання Планувальника від імені користувача запускає «DeadPixel.exe --honey <пастка> <процес> <PID>».
    // Тут вирішуємо, що це: свій сканер (тиша), корисна програма (попередження) чи підозріла (заморозити).
    static class Honey
    {
        public static string Dir { get { return Path.Combine(Program.DataDir, "honey"); } }
        public static string LogFile { get { return Path.Combine(Dir, "alerts.log"); } }
        public static string AllowFile { get { return Path.Combine(Dir, "allow.txt"); } }
        public static string ManifestFile { get { return Path.Combine(Dir, "baits.json"); } }

        public const int Ignore = 0, Warn = 1, Freeze = 2;

        // Системні сканери: читають усе підряд, але лише з захищених системних папок
        static readonly string[] Scanners = { "msmpeng.exe", "mpdefendercoreservice.exe", "nissrv.exe", "mpcopyaccelerator.exe", "mssense.exe",
                                              "searchindexer.exe", "searchprotocolhost.exe", "searchfilterhost.exe" };
        // OneDrive живе в AppData, тож довіряємо йому лише з дійсним підписом Microsoft
        static readonly string[] SyncClients = { "onedrive.exe", "filecoauth.exe", "onedrivestandaloneupdater.exe", "filesynchelper.exe" };
        // Агенти й редактори: якщо пастку відкрили вони або їхні дочірні процеси (ripgrep, git, shell) - попереджаємо, не заморожуємо
        static readonly string[] AgentHosts = { "code.exe", "code - insiders.exe", "cursor.exe", "windsurf.exe", "antigravity.exe", "claude.exe", "codex.exe",
                                                "devenv.exe", "idea64.exe", "pycharm64.exe", "webstorm64.exe", "rider64.exe", "zed.exe", "sublime_text.exe" };
        // Утиліти Windows, якими шкідливі програми запускають свій код: у пастці їм робити нічого
        static readonly string[] LolBins = { "mshta.exe", "wscript.exe", "cscript.exe", "rundll32.exe", "regsvr32.exe", "msbuild.exe", "installutil.exe",
                                             "regasm.exe", "regsvcs.exe", "certutil.exe", "bitsadmin.exe", "hh.exe" };
        // Інструменти, якими агенти шукають і читають файли; часто непідписані й лежать у папці користувача (rg з Claude Code)
        static readonly string[] DevTools = { "rg.exe", "fd.exe", "git.exe", "grep.exe", "cat.exe", "bash.exe", "sh.exe", "node.exe", "bun.exe", "deno.exe",
                                              "python.exe", "pythonw.exe", "py.exe", "uv.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe" };
        static readonly string[] Interpreters = { "node.exe", "bun.exe", "deno.exe", "python.exe", "pythonw.exe", "py.exe", "uv.exe", "pip.exe", "npm.exe", "npx.exe",
                                                  "pnpm.exe", "yarn.exe", "cmd.exe", "powershell.exe", "pwsh.exe" };
        // Скрипт встановлення пакета ніколи не має причин читати чужі паролі: заморожуємо навіть під агентом
        static readonly Regex PackageInstall = new Regex(@"(?i)(npm-cli\.js|npm(\.cmd)?\s|pnpm|yarn|\bbun\b|\bpip\d*(\.exe)?\s|\buv\s).*\b(install|i|add|ci|update|up|exec|dlx|x|rebuild)\b|npx|npm-prefix|lifecycle|(pre|post)install|node-gyp");

        public class Proc { public uint Pid, Parent; public string Name = "", Path = ""; }

        public class Verdict
        {
            public int Level;
            public string Reason = "";
            public bool Frozen;
            public string Signer = "";
            public List<Proc> Chain = new List<Proc>();
        }

        // ------------------------------------------------------------------ точка входу
        public static void Run(string bait, string procPath, string pidText)
        {
            uint pid = ParsePid(pidText);
            var v = Decide(bait, procPath, pid);
            var self = v.Chain.Count > 0 ? v.Chain[0] : new Proc { Pid = pid, Path = procPath, Name = SafeName(procPath) };

            // Один процес часто відкриває кілька пасток підряд: вікно й заморожування - лише в першого обробника.
            // NtSuspendProcess рахує виклики, тож подвійне заморожування вимагало б подвійного розморожування.
            bool createdNew;
            using (var m = new Mutex(true, @"Local\DeadPixel_Honey_" + pid, out createdNew))
            {
                bool alive = pid != 0 && Alive(pid, self.Path);
                if (createdNew && v.Level == Freeze && alive && Settings.Load().HoneyFreeze) v.Frozen = Suspend(pid, true);
                Log(v, self, bait, pid);
                if (!createdNew || v.Level == Ignore) return;
                try { System.Media.SystemSounds.Hand.Play(); } catch { }
                Application.EnableVisualStyles();
                Application.Run(new HoneyAlertForm(v, self, bait, pid, alive));
                GC.KeepAlive(m);
            }
        }

        static uint ParsePid(string s)
        {
            s = (s ?? "").Trim();
            uint v;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { try { return Convert.ToUInt32(s.Substring(2), 16); } catch { return 0; } }
            return uint.TryParse(s, out v) ? v : 0;
        }

        static string SafeName(string path) { try { return System.IO.Path.GetFileName(path ?? ""); } catch { return path ?? ""; } }

        // ------------------------------------------------------------------ рішення
        public static Verdict Decide(string bait, string procPath, uint pid)
        {
            var v = new Verdict();
            var snap = Snapshot();
            // Ланцюжок предків: процес, його батько, дід…; зупиняємось на циклі (PID перевикористовуються) або глибині 12
            uint cur = pid;
            var seen = new HashSet<uint>();
            while (cur != 0 && seen.Add(cur) && v.Chain.Count < 12)
            {
                Proc p;
                if (!snap.TryGetValue(cur, out p)) break;
                p.Path = ImagePath(cur) ?? p.Name;
                v.Chain.Add(p);
                cur = p.Parent;
            }
            // Процес уже завершився: знаємо лише шлях із події
            if (v.Chain.Count == 0 || !SamePath(v.Chain[0].Path, procPath))
            {
                v.Chain.Clear();
                v.Chain.Add(new Proc { Pid = pid, Path = procPath ?? "", Name = SafeName(procPath) });
            }
            var self = v.Chain[0];
            string path = self.Path, name = SafeName(path).ToLowerInvariant();
            v.Signer = Signer(path);

            if (pid == 4 || string.IsNullOrEmpty(path) || name == "system")
                return Set(v, Ignore, L.T("ядро Windows (кеш файлової системи)", "the Windows kernel (file system cache)"));
            if (Scanners.Contains(name) && InSystemDir(path))
                return Set(v, Ignore, L.T("антивірус або пошук Windows перевіряє файл", "the antivirus or Windows Search is checking the file"));
            if (SyncClients.Contains(name) && v.Signer.StartsWith("Microsoft"))
                return Set(v, Ignore, L.T("OneDrive синхронізує файл", "OneDrive is syncing the file"));
            if (Allowed(path))
                return Set(v, Ignore, L.T("програма у ваших винятках", "the program is in your exceptions"));

            // Скрипт встановлення пакета (npm, pnpm, yarn, bun, pip) - типовий шлях атак на ланцюг постачання
            foreach (var p in v.Chain.Take(6))
                if (Interpreters.Contains(SafeName(p.Path).ToLowerInvariant()))
                {
                    var cmd = CommandLine(p.Pid);
                    if (cmd != null && PackageInstall.IsMatch(cmd))
                        return Set(v, Freeze, L.T("скрипт встановлення пакета (", "a package install script (") + SafeName(p.Path) + L.T(") шукає паролі - так працюють заражені пакети npm і PyPI", ") is looking for passwords - this is how infected npm and PyPI packages work"));
                }
            if (LolBins.Contains(name))
                return Set(v, Freeze, L.T("системна утиліта, якою шкідливі програми запускають свій код, читає пастку", "a system utility that malware uses to run its code is reading the bait"));

            var host = v.Chain.FirstOrDefault(p => AgentHosts.Contains(SafeName(p.Path).ToLowerInvariant()));
            // Під агентом поблажка лише для самого агента і звичних інструментів (пошук, git, інтерпретатори з системних
            // чи відомих місць). Невідомий непідписаний exe з папки користувача, який агент запустив, - як і без агента
            bool knownTool = host == self || DevTools.Contains(name) || InSystemDir(path) || v.Signer.Length > 0;
            if (host != null && knownTool)
                return Set(v, Warn, L.T("ШІ-агент або редактор (", "an AI agent or editor (") + SafeName(host.Path) + L.T("). Якщо ви не просили його відкрити цей файл - це може бути prompt injection: перевірте, що агент читав перед цим.", "). If you did not ask it to open this file, it may be a prompt injection: check what the agent read before this."));
            if (name == "explorer.exe")
                return Set(v, Warn, L.T("Провідник (попередній перегляд файлу або його відкрили ви)", "Explorer (file preview, or you opened it)"));
            if (v.Chain.Count > 1 && SafeName(v.Chain[1].Path).ToLowerInvariant() == "explorer.exe" && InSystemDir(path))
                return Set(v, Warn, L.T("схоже, файл відкрили ви самі (подвійним клацанням)", "looks like you opened the file yourself (double-click)"));
            if (InSystemDir(path))
                return Set(v, Warn, L.T("програма із системної папки - зазвичай не шкідлива, але робити їй тут нічого", "a program from a system folder - usually not malicious, but it has no business here"));
            if (v.Signer.Length == 0)
                return Set(v, Freeze, L.T("програма без цифрового підпису з папки, куди може писати будь-яка програма", "an unsigned program from a folder any program can write to"));
            return Set(v, Freeze, L.T("програма з папки користувача (підпис: ", "a program from a user folder (signed by: ") + v.Signer + L.T("), якій нема чого робити з паролями", ") that has no business with passwords"));
        }

        static Verdict Set(Verdict v, int level, string reason) { v.Level = level; v.Reason = reason; return v; }

        static bool SamePath(string a, string b) { return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }

        static bool Under(string path, string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            root = root.TrimEnd('\\') + "\\";
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        // Папки, куди звичайна програма писати не може: підмінити там exe без прав адміністратора не вийде
        public static bool InSystemDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (Under(path, win)) return !Under(path, System.IO.Path.Combine(win, "Temp")) && !Under(path, System.IO.Path.Combine(win, "Tasks"));
            return Under(path, Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                || Under(path, Environment.GetEnvironmentVariable("ProgramFiles(x86)"))
                || Under(path, System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform"));
        }

        static bool Allowed(string path)
        {
            try
            {
                if (!File.Exists(AllowFile)) return false;
                return File.ReadAllLines(AllowFile).Select(l => l.Trim()).Any(l => l.Length > 0 && !l.StartsWith("#") && SamePath(l, path));
            }
            catch { return false; }
        }

        public static void AddException(string path)
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(AllowFile))
                File.WriteAllText(AllowFile, L.T("# Програми, яким дозволено відкривати файли-пастки (повний шлях до exe, по одному в рядку)\r\n",
                                                 "# Programs allowed to open bait files (full path to the exe, one per line)\r\n"));
            File.AppendAllText(AllowFile, path + "\r\n");
        }

        static void Log(Verdict v, Proc self, string bait, uint pid)
        {
            var level = v.Level == Freeze ? "freeze" : v.Level == Warn ? "warn" : "ignore";
            var line = string.Join("\t", new[] { DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), level, v.Frozen ? "1" : "0", pid.ToString(),
                                                 self.Path, bait ?? "", v.Reason.Replace('\t', ' ').Replace('\n', ' ') }) + "\r\n";
            for (int i = 0; i < 10; i++)
            {
                try { Directory.CreateDirectory(Dir); File.AppendAllText(LogFile, line, Encoding.UTF8); return; }
                catch (IOException) { Thread.Sleep(50); } // інший обробник саме пише
                catch { return; }
            }
        }

        // ------------------------------------------------------------------ процеси
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);

        static Dictionary<uint, Proc> Snapshot()
        {
            var map = new Dictionary<uint, Proc>();
            var snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    map[e.th32ProcessID] = new Proc { Pid = e.th32ProcessID, Parent = e.th32ParentProcessID, Name = e.szExeFile };
            }
            finally { CloseHandle(snap); }
            return map;
        }

        public static string ImagePath(uint pid)
        {
            var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024); uint n = 1024;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        // PID міг дістатися іншому процесу: живим вважаємо лише той, що має той самий exe
        public static bool Alive(uint pid, string path) { var p = ImagePath(pid); return p != null && SamePath(p, path); }

        public static bool Suspend(uint pid, bool suspend)
        {
            var h = OpenProcess(0x0800, false, pid); // PROCESS_SUSPEND_RESUME
            if (h == IntPtr.Zero) return false;
            try { return (suspend ? NtSuspendProcess(h) : NtResumeProcess(h)) == 0; }
            finally { CloseHandle(h); }
        }

        static string CommandLine(uint pid)
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
                    foreach (System.Management.ManagementObject o in s.Get()) return o["CommandLine"] as string;
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------ цифровий підпис
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO { public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference; public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        // Ім'я підписанта, лише якщо підпис дійсний (вбудований у файл). Каталожні підписи Windows тут не видно - для системних
        // папок це й не потрібно: їх і так не можна змінити без прав адміністратора
        public static string Signer(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            var info = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = path };
            var pInfo = Marshal.AllocHGlobal(Marshal.SizeOf(info));
            try
            {
                Marshal.StructureToPtr(info, pInfo, false);
                var data = new WINTRUST_DATA { cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)), dwUIChoice = 2, dwUnionChoice = 1, pFile = pInfo, dwProvFlags = 0x1000 };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return "";
                var subject = X509Certificate.CreateFromSignedFile(path).Subject;
                var m = Regex.Match(subject, @"(?:^|,\s*)O=(""[^""]+""|[^,]+)");
                if (!m.Success) m = Regex.Match(subject, @"CN=(""[^""]+""|[^,]+)");
                return m.Success ? m.Groups[1].Value.Trim('"') : subject;
            }
            catch { return ""; }
            finally { Marshal.DestroyStructure(pInfo, typeof(WINTRUST_FILE_INFO)); Marshal.FreeHGlobal(pInfo); }
        }

        // ------------------------------------------------------------------ для налаштувань і перевірки
        // Пастки з маніфесту рецепта: шлях і розмір (за розміром відрізняємо свій файл від файлу користувача з тією ж назвою)
        static List<KeyValuePair<string, long>> Baits()
        {
            var res = new List<KeyValuePair<string, long>>();
            try
            {
                if (!File.Exists(ManifestFile)) return res;
                var json = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(ManifestFile)) as Dictionary<string, object>;
                object baits;
                if (json == null || !json.TryGetValue("Baits", out baits)) return res;
                var list = baits as object[] ?? new[] { baits };
                foreach (var b in list.OfType<Dictionary<string, object>>())
                {
                    object p, s;
                    if (!b.TryGetValue("Path", out p) || !(p is string)) continue;
                    long size = -1;
                    if (b.TryGetValue("Size", out s) && s != null) try { size = Convert.ToInt64(s); } catch { }
                    res.Add(new KeyValuePair<string, long>((string)p, size));
                }
            }
            catch { }
            return res;
        }

        public static List<string> BaitPaths() { return Baits().Select(b => b.Key).ToList(); }
        public static bool TaskInstalled()
        {
            try
            {
                var svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                try
                {
                    svc.GetType().InvokeMember("Connect", System.Reflection.BindingFlags.InvokeMethod, null, svc, null);
                    var folder = svc.GetType().InvokeMember("GetFolder", System.Reflection.BindingFlags.InvokeMethod, null, svc, new object[] { @"\DEADPIXEL" });
                    folder.GetType().InvokeMember("GetTask", System.Reflection.BindingFlags.InvokeMethod, null, folder, new object[] { "DEADPIXEL Honeyfiles" });
                    return true;
                }
                finally { Marshal.FinalReleaseComObject(svc); }
            }
            catch { return false; }
        }

        // Видалення DEADPIXEL: самі пастки без нагляду не потрібні. Вміст не читаємо - це викликало б тривогу
        public static List<string> RemoveBaits()
        {
            var failed = new List<string>();
            foreach (var b in Baits())
                try
                {
                    var fi = new FileInfo(b.Key);
                    if (fi.Exists && (b.Value < 0 || fi.Length == b.Value)) { fi.Attributes = FileAttributes.Normal; fi.Delete(); }
                }
                catch (Exception ex) { failed.Add(b.Key + ": " + ex.Message); }
            try { if (File.Exists(ManifestFile)) File.Delete(ManifestFile); } catch { }
            return failed;
        }
    }

    // Вікно тривоги: що сталося, чому так вирішено, і що можна зробити одним кліком
    class HoneyAlertForm : Form
    {
        readonly Honey.Verdict v;
        readonly Honey.Proc self;
        readonly uint pid;
        readonly Label status;
        readonly Button freezeBtn;
        readonly Theme theme;
        bool frozen;

        public HoneyAlertForm(Honey.Verdict verdict, Honey.Proc proc, string bait, uint pid, bool alive)
        {
            v = verdict; self = proc; this.pid = pid; frozen = verdict.Frozen;
            theme = Settings.Load().IsDark ? Theme.DarkTheme : Theme.Light;
            Text = L.T("DEADPIXEL — файл-пастка", "DEADPIXEL — bait file");
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            TopMost = true; StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = true;
            ClientSize = new Size(700, 470);

            bool suspicious = v.Level == Honey.Freeze;
            var head = new Label
            {
                AutoSize = false, Location = new Point(16, 14), Size = new Size(668, 56), Font = new Font("Segoe UI Semibold", 13f),
                Text = suspicious
                    ? (frozen ? L.T("Підозріла програма відкрила файл-пастку — її заморожено", "A suspicious program opened a bait file — it has been frozen")
                              : L.T("Підозріла програма відкрила файл-пастку", "A suspicious program opened a bait file"))
                    : L.T("Програма відкрила файл-пастку", "A program opened a bait file")
            };
            var chain = string.Join(" → ", v.Chain.AsEnumerable().Reverse().Select(p => Path.GetFileName(p.Path)).Where(n => n.Length > 0));
            string state = !alive ? L.T("уже завершилася", "already exited")
                         : frozen ? L.T("заморожена (не працює й не передає дані, доки ви не вирішите)", "frozen (not running or sending data until you decide)")
                         : suspicious && !Settings.Load().HoneyFreeze ? L.T("працює (заморожування вимкнено в налаштуваннях)", "running (freezing is turned off in Settings)")
                         : L.T("працює", "running");
            var details = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(16, 76), Size = new Size(668, 230), BorderStyle = BorderStyle.FixedSingle,
                Text = string.Join("\r\n", new[] {
                    L.T("Програма:  ", "Program:   ") + Path.GetFileName(self.Path),
                    L.T("Шлях:      ", "Path:      ") + self.Path,
                    "PID:       " + pid,
                    L.T("Підпис:    ", "Signed by: ") + (v.Signer.Length > 0 ? v.Signer : L.T("немає дійсного вбудованого підпису", "no valid embedded signature")),
                    L.T("Запущена:  ", "Started:   ") + chain,
                    L.T("Пастка:    ", "Bait:      ") + bait,
                    L.T("Час:       ", "Time:      ") + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"),
                    L.T("Стан:      ", "State:     ") + state,
                    "",
                    L.T("Чому так: ", "Why: ") + v.Reason,
                    "",
                    suspicious
                        ? L.T("Якщо ви не запускали цю програму свідомо: завершіть її, перевірте Defender'ом і повним скануванням, а потім змініть паролі - спершу пошту, банки й гаманці. Дані в пастці фальшиві, але справжні паролі з браузера програма могла взяти раніше.",
                              "If you did not start this program on purpose: end it, scan it with Defender and run a full scan, then change your passwords - email, banks and wallets first. The bait data is fake, but the program may have taken real browser passwords before this.")
                        : L.T("Якщо це ви або ваш агент за вашим проханням - усе гаразд, можна додати програму у винятки. Якщо ні - завершіть її і перевірте ПК.",
                              "If this was you, or your agent at your request, all is well and you can add the program to exceptions. If not, end it and check the PC.")
                })
            };
            status = new Label { AutoSize = false, Location = new Point(16, 312), Size = new Size(668, 40), Tag = "muted" };

            var buttons = new FlowLayoutPanel { Location = new Point(10, 360), Size = new Size(684, 100), FlowDirection = FlowDirection.LeftToRight, WrapContents = true };
            var kill = Btn(L.T("Завершити процес", "End process"), (s, e) => Kill());
            freezeBtn = Btn(frozen ? L.T("Розморозити", "Unfreeze") : L.T("Заморозити", "Freeze"), (s, e) => ToggleFreeze());
            var scan = Btn(L.T("Перевірити Defender'ом", "Scan with Defender"), (s, e) => Scan());
            var block = Btn(L.T("Заборонити мережу…", "Block network…"), (s, e) => BlockNetwork());
            var allow = Btn(L.T("Це нормально — у винятки", "This is fine — add exception"), (s, e) => AllowIt());
            var close = Btn(L.T("Закрити", "Close"), (s, e) => Close());
            kill.Enabled = freezeBtn.Enabled = alive;
            buttons.Controls.AddRange(new Control[] { kill, freezeBtn, scan, block, allow, close });

            Controls.AddRange(new Control[] { head, details, status, buttons });
            theme.Apply(this);
            head.ForeColor = suspicious ? theme.Danger : theme.Warn;
            HandleCreated += (s, e) => theme.ApplyTitleBar(this);
            FormClosing += (s, e) =>
            {
                if (frozen && Honey.Alive(pid, self.Path) &&
                    MessageBox.Show(this, L.T("Програма лишається замороженою. Закрити вікно?\n\nРозморозити її потім можна, лише завершивши процес або перезавантаживши ПК.",
                                              "The program stays frozen. Close the window?\n\nAfterwards it can only be released by ending the process or restarting the PC."),
                                    "DEADPIXEL", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) e.Cancel = true;
            };
        }

        static Button Btn(string text, EventHandler click)
        {
            var b = new Button { Text = text, AutoSize = true, Height = 32, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(6) };
            b.Click += click;
            return b;
        }

        void Say(string text) { status.Text = text; }

        void Kill()
        {
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                    if (Honey.Alive(pid, self.Path)) { p.Kill(); p.WaitForExit(3000); }
                frozen = false;
                Say(L.T("Процес завершено. Перевірте файл Defender'ом і змініть паролі, якщо програма вам незнайома.", "The process has ended. Scan the file with Defender and change passwords if the program is unfamiliar."));
                freezeBtn.Enabled = false;
            }
            catch (Exception ex) { Say(L.T("Не вдалося завершити: ", "Could not end it: ") + ex.Message); }
        }

        void ToggleFreeze()
        {
            if (!Honey.Alive(pid, self.Path)) { Say(L.T("Процес уже завершився.", "The process has already exited.")); freezeBtn.Enabled = false; return; }
            if (Honey.Suspend(pid, !frozen))
            {
                frozen = !frozen;
                freezeBtn.Text = frozen ? L.T("Розморозити", "Unfreeze") : L.T("Заморозити", "Freeze");
                Say(frozen ? L.T("Заморожено.", "Frozen.") : L.T("Розморожено: програма знову працює.", "Unfrozen: the program runs again."));
            }
            else Say(L.T("Windows не дозволила: процес, мабуть, запущено з правами адміністратора.", "Windows refused: the process is probably running as administrator."));
        }

        void Scan()
        {
            var mp = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
            if (!File.Exists(mp) || !File.Exists(self.Path)) { Say(L.T("Немає Defender або файлу програми.", "Defender or the program file is missing.")); return; }
            Say(L.T("Defender перевіряє файл…", "Defender is scanning the file…"));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                try
                {
                    using (var p = Process.Start(new ProcessStartInfo(mp, "-Scan -ScanType 3 -File \"" + self.Path + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        p.WaitForExit(300000);
                        msg = p.ExitCode == 2 ? L.T("Defender знайшов загрозу і знешкодить її. Змініть паролі.", "Defender found a threat and will neutralize it. Change your passwords.")
                            : p.ExitCode == 0 ? L.T("Defender нічого не знайшов. Це не гарантія: новий викрадач паролів антивірус може ще не знати.", "Defender found nothing. That is no guarantee: the antivirus may not know a new stealer yet.")
                            : L.T("Defender завершився з кодом ", "Defender exited with code ") + p.ExitCode;
                    }
                }
                catch (Exception ex) { msg = ex.Message; }
                try { BeginInvoke((Action)(() => Say(msg))); } catch { }
            });
        }

        // Правило брандмауера на вихідні з'єднання саме цього exe; потрібен UAC
        void BlockNetwork()
        {
            var name = "DEADPIXEL honeypot: " + Path.GetFileName(self.Path);
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"),
                    "advfirewall firewall add rule name=\"" + name + "\" dir=out action=block enable=yes program=\"" + self.Path + "\"")
                    { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }))
                {
                    p.WaitForExit(30000);
                    Say(p.ExitCode == 0 ? L.T("Вихідні з'єднання цієї програми заборонено. Правило «", "Outgoing connections of this program are blocked. The rule \"") + name + L.T("» - у брандмауері Windows.", "\" is in Windows Firewall.")
                                        : L.T("netsh завершився з кодом ", "netsh exited with code ") + p.ExitCode);
                }
            }
            catch (Exception ex) { Say(L.T("Не вдалося: ", "Failed: ") + ex.Message); }
        }

        void AllowIt()
        {
            if (string.IsNullOrEmpty(self.Path)) return;
            if (MessageBox.Show(this, L.T("Більше не тривожити, коли ця програма відкриває пастки?\n\n", "Stop alerting when this program opens the baits?\n\n") + self.Path,
                                "DEADPIXEL", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                Honey.AddException(self.Path);
                if (frozen && Honey.Alive(pid, self.Path)) Honey.Suspend(pid, false);
                frozen = false;
                Close();
            }
            catch (Exception ex) { Say(ex.Message); }
        }
    }
}
