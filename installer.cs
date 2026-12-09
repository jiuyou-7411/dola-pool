using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DolaSetup
{
    public interface IProgressSink
    {
        void SetTotal(long total);
        void SetProgress(long done, long total);
        void SetStatus(string text);
    }

    static class Program
    {
        const string Magic = "DOLAPAY1";
        const int FooterSize = 48;
        const string Version = "2.9.1";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\dola-pool";
        const string ZipRoot = "dola-pool-portable/";

        static readonly string[] KeepNames = { "data", "accounts", "logs", "dola.env", "cred.key", "creds.json", "runtime.json" };

        static string _exePath;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _exePath = Application.ExecutablePath;

            Options options = Options.Parse(args);
            try
            {
                if (options.Silent)
                {
                    string dir = string.IsNullOrEmpty(options.Dir) ? DefaultDir : options.Dir;
                    ValidateDir(dir);
                    KillApp(dir);
                    Install(dir, options.Desktop, null);
                    Environment.ExitCode = 0;
                    return;
                }
                Application.Run(new SetupForm(options));
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "安装失败：\n" + ex.Message,
                    "dola-pool 安装程序",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Environment.ExitCode = 1;
            }
        }

        public static string DefaultDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\dola-pool");
            }
        }

        public static string InstalledDir()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    if (k == null) return null;
                    string v = k.GetValue("InstallLocation") as string;
                    return string.IsNullOrEmpty(v) ? null : v;
                }
            }
            catch { return null; }
        }

        public static void ValidateDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || dir.Trim().Length == 0) throw new Exception("请填写安装位置。");
            string full;
            try { full = Path.GetFullPath(dir.Trim()); }
            catch { throw new Exception("安装路径格式不正确。"); }

            if (!Path.IsPathRooted(full)) throw new Exception("请填写完整的安装路径。");
            if (string.Equals(full.TrimEnd('\\'), Path.GetPathRoot(full).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new Exception("不能直接安装到磁盘根目录，请选择一个文件夹。");

            string[] blocked = {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)
            };
            foreach (string b in blocked)
            {
                if (string.IsNullOrEmpty(b)) continue;
                string prefix = b.TrimEnd('\\') + "\\";
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new Exception(
                        "这个位置需要管理员权限，装好后程序无法保存账号和视频。\n请换一个当前用户可写的目录，例如默认目录。");
            }

            try
            {
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, ".dola-write-test");
                File.WriteAllText(probe, "ok", Encoding.ASCII);
                File.Delete(probe);
            }
            catch
            {
                throw new Exception("无法写入这个目录。请换一个位置，或选择默认目录。");
            }
        }

        public static bool AppRunning(string dir)
        {
            string root;
            try { root = Path.GetFullPath(dir).TrimEnd('\\') + "\\"; }
            catch { return false; }
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName("dola-pool"))
            {
                try
                {
                    if (p.Id == self) continue;
                    string path = p.MainModule.FileName;
                    if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        public static void KillApp(string dir)
        {
            string root;
            try { root = Path.GetFullPath(dir).TrimEnd('\\') + "\\"; }
            catch { return; }
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self) continue;
                    string path = p.MainModule.FileName;
                    if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    try { p.CloseMainWindow(); } catch { }
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(1200);
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self) continue;
                    string path = p.MainModule.FileName;
                    if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill();
                    p.WaitForExit(4000);
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(400);
        }

        public static long Install(string dir, bool desktop, IProgressSink ui)
        {
            Footer footer = ReadFooter();
            Directory.CreateDirectory(dir);

            long total;
            using (FileStream fs = File.OpenRead(_exePath))
            using (BoundedStream bounded = new BoundedStream(fs, footer.Offset, footer.Length))
            using (ZipArchive zip = new ZipArchive(bounded, ZipArchiveMode.Read))
            {
                total = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string rel = StripRoot(entry.FullName);
                    if (rel.Length == 0) continue;
                    if (IsPreserved(dir, rel)) continue;
                    total += entry.Length;
                }

                if (ui != null) ui.SetTotal(total);

                string root = Path.GetFullPath(dir).TrimEnd('\\');
                long done = 0;
                byte[] buffer = new byte[1024 * 1024];

                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string rel = StripRoot(entry.FullName);
                    if (rel.Length == 0) continue;

                    string dest = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (dest != root &&
                        !dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException("安装包内存在非法路径：" + entry.FullName);
                    }

                    if (entry.FullName.EndsWith("/"))
                    {
                        if (!IsPreserved(dir, rel)) Directory.CreateDirectory(dest);
                        continue;
                    }

                    if (IsPreserved(dir, rel)) continue;

                    string parent = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    using (Stream input = entry.Open())
                    using (FileStream output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            output.Write(buffer, 0, n);
                            done += n;
                            if (ui != null) ui.SetProgress(done, total);
                        }
                    }
                }
            }

            if (ui != null) ui.SetStatus("正在写入卸载程序…");
            WriteUninstaller(dir);

            if (ui != null) ui.SetStatus("正在创建快捷方式…");
            CreateShortcuts(dir, desktop);

            if (ui != null) ui.SetStatus("正在登记安装信息…");
            WriteRegistry(dir, total);

            if (ui != null) ui.SetStatus("安装完成");
            return total;
        }

        static string StripRoot(string name)
        {
            string n = (name ?? "").Replace('\\', '/');
            if (n.StartsWith(ZipRoot, StringComparison.OrdinalIgnoreCase)) n = n.Substring(ZipRoot.Length);
            return n.TrimStart('/');
        }

        static bool IsPreserved(string dir, string rel)
        {
            string top = rel.Replace('\\', '/').Split('/')[0];
            bool listed = false;
            foreach (string k in KeepNames)
            {
                if (string.Equals(k, top, StringComparison.OrdinalIgnoreCase)) { listed = true; break; }
            }
            if (!listed) return false;
            string path = Path.Combine(dir, top);
            return File.Exists(path) || Directory.Exists(path);
        }

        static void WriteUninstaller(string dir)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DolaUninstaller.exe"))
            {
                if (s == null) throw new Exception("安装包缺少卸载程序。");
                string path = Path.Combine(dir, "uninstall.exe");
                using (FileStream o = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    s.CopyTo(o);
                }
            }
        }

        static void CreateShortcuts(string dir, bool desktop)
        {
            string exe = Path.Combine(dir, "dola-pool.exe");
            string uninstall = Path.Combine(dir, "uninstall.exe");
            string icon = exe + ",0";

            string menu = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs), "dola-pool");
            Directory.CreateDirectory(menu);
            CreateShortcut(Path.Combine(menu, "dola-pool.lnk"), exe, dir, "dola-pool 桌面客户端", icon);
            CreateShortcut(Path.Combine(menu, "卸载 dola-pool.lnk"), uninstall, dir, "卸载 dola-pool", icon);

            if (desktop)
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desk, "dola-pool.lnk"), exe, dir, "dola-pool 桌面客户端", icon);
            }
        }

        static void CreateShortcut(string lnk, string target, string workDir, string desc, string icon)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new Exception("系统缺少创建快捷方式所需的组件。");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember(
                "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            Type t = sc.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
            t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icon });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        static void WriteRegistry(string dir, long total)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                if (k == null) throw new Exception("无法写入卸载登记信息。");
                string exe = Path.Combine(dir, "dola-pool.exe");
                string uninstall = Path.Combine(dir, "uninstall.exe");
                k.SetValue("DisplayName", "dola-pool");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "dola-pool");
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + uninstall + "\"");
                k.SetValue("QuietUninstallString", "\"" + uninstall + "\" /S");
                k.SetValue("EstimatedSize", (int)Math.Max(1, total / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        static Footer ReadFooter()
        {
            using (FileStream fs = File.OpenRead(_exePath))
            {
                long len = fs.Length;
                if (len < FooterSize) throw new Exception("安装包不完整。");
                byte[] tail = new byte[FooterSize];
                fs.Seek(-FooterSize, SeekOrigin.End);
                ReadExact(fs, tail, 0, FooterSize);
                for (int i = 0; i < 8; i++)
                {
                    if (tail[40 + i] != (byte)Magic[i]) throw new Exception("这不是有效的 dola-pool 安装包。");
                }
                long payload = BitConverter.ToInt64(tail, 0);
                if (payload <= 0 || payload > len - FooterSize) throw new Exception("安装数据长度无效。");
                Footer f = new Footer();
                f.Length = payload;
                f.Offset = len - FooterSize - payload;
                return f;
            }
        }

        static void ReadExact(Stream s, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buffer, offset + read, count - read);
                if (n <= 0) throw new EndOfStreamException();
                read += n;
            }
        }
    }

    class Footer
    {
        public long Length;
        public long Offset;
    }

    class Options
    {
        public bool Silent;
        public bool Desktop;
        public string Dir;

        public static Options Parse(string[] args)
        {
            Options o = new Options();
            if (args == null) return o;
            foreach (string raw in args)
            {
                string a = (raw ?? "").Trim();
                if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase)) o.Silent = true;
                else if (string.Equals(a, "/DESKTOP", StringComparison.OrdinalIgnoreCase)) o.Desktop = true;
                else if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase)) o.Dir = a.Substring(5).Trim('"');
            }
            return o;
        }
    }

    class BoundedStream : Stream
    {
        readonly Stream _inner;
        readonly long _start;
        readonly long _length;
        long _position;

        public BoundedStream(Stream inner, long start, long length)
        {
            _inner = inner;
            _start = start;
            _length = length;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remain = _length - _position;
            if (remain <= 0) return 0;
            int toRead = (int)Math.Min((long)count, remain);
            _inner.Position = _start + _position;
            int n = _inner.Read(buffer, offset, toRead);
            if (n > 0) _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long next;
            if (origin == SeekOrigin.Begin) next = offset;
            else if (origin == SeekOrigin.Current) next = _position + offset;
            else next = _length + offset;
            if (next < 0) next = 0;
            if (next > _length) next = _length;
            _position = next;
            return _position;
        }

        public override long Position
        {
            get { return _position; }
            set { _position = value < 0 ? 0 : (value > _length ? _length : value); }
        }

        public override long Length { get { return _length; } }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    class SetupForm : Form
    {
        readonly Options _options;
        readonly Panel _pageSetup;
        readonly Panel _pageProgress;
        readonly Panel _pageDone;
        readonly TextBox _path;
        readonly CheckBox _desktop;
        readonly CheckBox _run;
        readonly Label _status;
        readonly Label _existing;
        readonly ProgressBar _bar;
        readonly Button _install;
        readonly Button _cancel;
        readonly Label _progressText;
        readonly Label _donePath;
        bool _installing;
        string _installedDir;

        public SetupForm(Options options)
        {
            _options = options;
            Text = "dola-pool 安装程序";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 430);
            BackColor = Color.FromArgb(12, 15, 14);
            ForeColor = Color.FromArgb(232, 234, 233);
            Font = new Font("Microsoft YaHei UI", 9f);

            _pageSetup = new Panel();
            _pageSetup.Dock = DockStyle.Fill;
            _pageSetup.BackColor = BackColor;
            Controls.Add(_pageSetup);

            Label title = new Label();
            title.Text = "dola-pool 安装程序";
            title.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(95, 214, 166);
            title.AutoSize = true;
            title.Location = new Point(28, 24);
            _pageSetup.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "选择安装位置，然后点击“开始安装”。";
            sub.ForeColor = Color.FromArgb(160, 168, 164);
            sub.AutoSize = true;
            sub.Location = new Point(30, 66);
            _pageSetup.Controls.Add(sub);

            Label lblPath = new Label();
            lblPath.Text = "安装位置";
            lblPath.AutoSize = true;
            lblPath.Location = new Point(30, 112);
            _pageSetup.Controls.Add(lblPath);

            _path = new TextBox();
            _path.Location = new Point(30, 136);
            _path.Size = new Size(462, 26);
            _path.BackColor = Color.FromArgb(26, 31, 29);
            _path.ForeColor = Color.FromArgb(232, 234, 233);
            _path.BorderStyle = BorderStyle.FixedSingle;
            _pageSetup.Controls.Add(_path);

            Button browse = new Button();
            browse.Text = "浏览…";
            browse.Location = new Point(502, 134);
            browse.Size = new Size(88, 28);
            browse.BackColor = Color.FromArgb(38, 44, 42);
            browse.ForeColor = Color.FromArgb(232, 234, 233);
            browse.FlatStyle = FlatStyle.Flat;
            browse.FlatAppearance.BorderSize = 0;
            browse.Click += OnBrowse;
            _pageSetup.Controls.Add(browse);

            _desktop = new CheckBox();
            _desktop.Text = "创建桌面快捷方式";
            _desktop.AutoSize = true;
            _desktop.Location = new Point(30, 182);
            _pageSetup.Controls.Add(_desktop);

            Label info = new Label();
            info.Text = "安装到当前用户目录，无需管理员权限；占用约 2.2 GB 磁盘空间。";
            info.ForeColor = Color.FromArgb(140, 148, 144);
            info.AutoSize = true;
            info.Location = new Point(30, 214);
            _pageSetup.Controls.Add(info);

            _existing = new Label();
            _existing.ForeColor = Color.FromArgb(230, 190, 110);
            _existing.AutoSize = false;
            _existing.Size = new Size(560, 44);
            _existing.Location = new Point(30, 242);
            _existing.Text = "";
            _pageSetup.Controls.Add(_existing);

            _install = new Button();
            _install.Text = "开始安装";
            _install.Location = new Point(360, 366);
            _install.Size = new Size(120, 36);
            _install.BackColor = Color.FromArgb(95, 214, 166);
            _install.ForeColor = Color.FromArgb(10, 14, 12);
            _install.FlatStyle = FlatStyle.Flat;
            _install.FlatAppearance.BorderSize = 0;
            _install.Click += OnInstall;
            _pageSetup.Controls.Add(_install);

            _cancel = new Button();
            _cancel.Text = "取消";
            _cancel.Location = new Point(492, 366);
            _cancel.Size = new Size(98, 36);
            _cancel.BackColor = Color.FromArgb(38, 44, 42);
            _cancel.ForeColor = Color.FromArgb(232, 234, 233);
            _cancel.FlatStyle = FlatStyle.Flat;
            _cancel.FlatAppearance.BorderSize = 0;
            _cancel.Click += delegate { Close(); };
            _pageSetup.Controls.Add(_cancel);

            _pageProgress = new Panel();
            _pageProgress.Dock = DockStyle.Fill;
            _pageProgress.BackColor = BackColor;
            _pageProgress.Visible = false;
            Controls.Add(_pageProgress);

            Label ptitle = new Label();
            ptitle.Text = "正在安装";
            ptitle.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
            ptitle.ForeColor = Color.FromArgb(95, 214, 166);
            ptitle.AutoSize = true;
            ptitle.Location = new Point(28, 24);
            _pageProgress.Controls.Add(ptitle);

            _progressText = new Label();
            _progressText.Text = "正在准备…";
            _progressText.ForeColor = Color.FromArgb(200, 205, 202);
            _progressText.AutoSize = false;
            _progressText.Size = new Size(560, 26);
            _progressText.Location = new Point(30, 96);
            _pageProgress.Controls.Add(_progressText);

            _bar = new ProgressBar();
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            _bar.Location = new Point(30, 132);
            _bar.Size = new Size(560, 20);
            _bar.Style = ProgressBarStyle.Continuous;
            _pageProgress.Controls.Add(_bar);

            Label phint = new Label();
            phint.Text = "安装过程中请不要关闭窗口。";
            phint.ForeColor = Color.FromArgb(140, 148, 144);
            phint.AutoSize = true;
            phint.Location = new Point(30, 170);
            _pageProgress.Controls.Add(phint);

            _pageDone = new Panel();
            _pageDone.Dock = DockStyle.Fill;
            _pageDone.BackColor = BackColor;
            _pageDone.Visible = false;
            Controls.Add(_pageDone);

            Label dtitle = new Label();
            dtitle.Text = "安装完成";
            dtitle.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
            dtitle.ForeColor = Color.FromArgb(95, 214, 166);
            dtitle.AutoSize = true;
            dtitle.Location = new Point(28, 24);
            _pageDone.Controls.Add(dtitle);

            Label dsub = new Label();
            dsub.Text = "dola-pool 已安装到：";
            dsub.ForeColor = Color.FromArgb(200, 205, 202);
            dsub.AutoSize = true;
            dsub.Location = new Point(30, 78);
            _pageDone.Controls.Add(dsub);

            _donePath = new Label();
            _donePath.ForeColor = Color.FromArgb(95, 214, 166);
            _donePath.AutoSize = false;
            _donePath.Size = new Size(560, 44);
            _donePath.Location = new Point(30, 102);
            _pageDone.Controls.Add(_donePath);

            Label dhint = new Label();
            dhint.Text = "开始菜单里可以找到 dola-pool；卸载请用开始菜单里的“卸载 dola-pool”，\n或在 Windows 设置 → 应用 里卸载。首次启动需要解压 1–2 分钟。";
            dhint.ForeColor = Color.FromArgb(140, 148, 144);
            dhint.AutoSize = false;
            dhint.Size = new Size(560, 56);
            dhint.Location = new Point(30, 158);
            _pageDone.Controls.Add(dhint);

            _run = new CheckBox();
            _run.Text = "立即运行 dola-pool";
            _run.Checked = true;
            _run.AutoSize = true;
            _run.Location = new Point(30, 232);
            _pageDone.Controls.Add(_run);

            Button finish = new Button();
            finish.Text = "完成";
            finish.Location = new Point(492, 366);
            finish.Size = new Size(98, 36);
            finish.BackColor = Color.FromArgb(95, 214, 166);
            finish.ForeColor = Color.FromArgb(10, 14, 12);
            finish.FlatStyle = FlatStyle.Flat;
            finish.FlatAppearance.BorderSize = 0;
            finish.Click += OnFinish;
            _pageDone.Controls.Add(finish);

            string installed = Program.InstalledDir();
            if (!string.IsNullOrEmpty(installed))
            {
                _path.Text = installed;
                _existing.Text = "检测到已安装的 dola-pool。重新安装会更新程序文件，并保留账号、视频和配置。";
            }
            else
            {
                _path.Text = Program.DefaultDir;
            }

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            FormClosing += OnClosing;
        }

        void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 dola-pool 的安装位置";
                dlg.ShowNewFolderButton = true;
                try
                {
                    if (Directory.Exists(_path.Text)) dlg.SelectedPath = _path.Text;
                }
                catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _path.Text = Path.Combine(dlg.SelectedPath, "dola-pool");
                }
            }
        }

        void OnInstall(object sender, EventArgs e)
        {
            string dir = _path.Text.Trim();
            try
            {
                Program.ValidateDir(dir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "dola-pool 安装程序", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (Program.AppRunning(dir))
            {
                DialogResult r = MessageBox.Show(
                    "dola-pool 正在运行。\n是否关闭它并继续安装？",
                    "dola-pool 安装程序",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                Program.KillApp(dir);
            }

            _installing = true;
            _installedDir = dir;
            _pageSetup.Visible = false;
            _pageProgress.Visible = true;
            _pageDone.Visible = false;

            FormSink sink = new FormSink(this);
            Thread t = new Thread(delegate()
            {
                try
                {
                    Program.Install(dir, _desktop.Checked, sink);
                    sink.Done(dir);
                }
                catch (Exception ex)
                {
                    sink.Fail(ex);
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public void Post(Action action)
        {
            try
            {
                if (IsHandleCreated && InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }

        public void ApplyTotal(long total)
        {
            _progressText.Text = string.Format(
                "正在解压 0%    0 / {0} MB", total / 1048576);
        }

        public void ApplyProgress(long done, long total)
        {
            int pct = total > 0 ? (int)(done * 100 / total) : 0;
            if (pct > 100) pct = 100;
            _bar.Value = pct;
            _progressText.Text = string.Format(
                "正在解压 {0}%    {1} / {2} MB",
                pct, done / 1048576, total / 1048576);
        }

        public void ApplyStatus(string text)
        {
            _progressText.Text = text;
        }

        public void ShowDone(string dir)
        {
            _installing = false;
            _pageProgress.Visible = false;
            _pageDone.Visible = true;
            _donePath.Text = dir;
        }

        public void ShowFail(Exception ex)
        {
            _installing = false;
            _pageProgress.Visible = false;
            _pageSetup.Visible = true;
            MessageBox.Show(
                "安装失败：\n" + ex.Message,
                "dola-pool 安装程序",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        void OnFinish(object sender, EventArgs e)
        {
            if (_run.Checked && !string.IsNullOrEmpty(_installedDir))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(_installedDir, "dola-pool.exe"));
                    psi.WorkingDirectory = _installedDir;
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动失败：" + ex.Message, "dola-pool");
                }
            }
            Close();
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (_installing)
            {
                e.Cancel = true;
                MessageBox.Show("正在安装，请等待完成。", "dola-pool 安装程序");
            }
        }
    }

    class FormSink : IProgressSink
    {
        readonly SetupForm _form;

        public FormSink(SetupForm form) { _form = form; }

        public void SetTotal(long total)
        {
            _form.Post(delegate { _form.ApplyTotal(total); });
        }

        public void SetProgress(long done, long total)
        {
            _form.Post(delegate { _form.ApplyProgress(done, total); });
        }

        public void SetStatus(string text)
        {
            _form.Post(delegate { _form.ApplyStatus(text); });
        }

        public void Done(string dir)
        {
            _form.Post(delegate { _form.ShowDone(dir); });
        }

        public void Fail(Exception ex)
        {
            _form.Post(delegate { _form.ShowFail(ex); });
        }
    }
}
