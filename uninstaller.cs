using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DolaUninstall
{
    static class Program
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\dola-pool";
        static readonly string[] KeepNames = { "data", "accounts", "logs", "dola.env", "cred.key", "creds.json", "runtime.json" };

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool silent = false;
            bool run = false;
            bool keep = false;
            string target = null;
            foreach (string raw in args)
            {
                string a = (raw ?? "").Trim();
                if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase)) silent = true;
                else if (string.Equals(a, "--run", StringComparison.OrdinalIgnoreCase)) run = true;
                else if (string.Equals(a, "keep", StringComparison.OrdinalIgnoreCase)) keep = true;
                else if (a.Length > 0 && a[0] != '/') target = a.Trim('"');
            }

            string selfDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');

            if (run)
            {
                Cleanup(string.IsNullOrEmpty(target) ? selfDir : target, keep);
                return;
            }

            if (silent)
            {
                Relaunch(selfDir, false);
                return;
            }

            using (var form = new UninstallForm(selfDir))
            {
                Application.Run(form);
            }
        }

        public static void Relaunch(string dir, bool keep)
        {
            string temp = Path.Combine(
                Path.GetTempPath(),
                "dola-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
            File.Copy(Application.ExecutablePath, temp, true);
            var psi = new ProcessStartInfo(temp, "--run \"" + dir + "\"" + (keep ? " keep" : ""));
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetTempPath();
            Process.Start(psi);
            Application.Exit();
        }

        static void Cleanup(string dir, bool keep)
        {
            Thread.Sleep(700);
            KillProcesses(dir);

            string startMenu = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs), "dola-pool");
            try { if (Directory.Exists(startMenu)) Directory.Delete(startMenu, true); }
            catch { }

            try
            {
                string lnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "dola-pool.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch { }

            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); }
            catch { }

            if (keep) DeleteExcept(dir); else ForceDelete(dir);

            SelfDelete();
        }

        static void KillProcesses(string dir)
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
                    if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(4000);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(500);
        }

        static void DeleteExcept(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string entry in Directory.GetFileSystemEntries(dir))
            {
                string name = Path.GetFileName(entry);
                bool keep = false;
                foreach (string k in KeepNames)
                {
                    if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) { keep = true; break; }
                }
                if (keep) continue;
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, true);
                    else File.Delete(entry);
                }
                catch { }
            }
        }

        static void ForceDelete(string dir)
        {
            if (!Directory.Exists(dir)) return;
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    RunCmd("rd /s /q \"" + dir + "\"");
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch { Thread.Sleep(1200); }
            }
        }

        static void RunCmd(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c " + args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(60000);
                }
            }
            catch { }
        }

        static void SelfDelete()
        {
            try
            {
                string self = Application.ExecutablePath;
                var psi = new ProcessStartInfo(
                    "cmd.exe",
                    "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + self + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }
        }
    }

    class UninstallForm : Form
    {
        readonly string _dir;
        readonly CheckBox _keep;
        readonly Button _ok;
        readonly Button _cancel;

        public UninstallForm(string dir)
        {
            _dir = dir;
            Text = "卸载 dola-pool";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(470, 250);
            BackColor = Color.FromArgb(12, 15, 14);
            ForeColor = Color.FromArgb(232, 234, 233);
            Font = new Font("Microsoft YaHei UI", 9f);

            var title = new Label();
            title.Text = "卸载 dola-pool";
            title.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(95, 214, 166);
            title.AutoSize = true;
            title.Location = new Point(24, 22);
            Controls.Add(title);

            var body = new Label();
            body.Text = "将删除程序文件和快捷方式。\n\n安装位置：" + dir;
            body.ForeColor = Color.FromArgb(200, 205, 202);
            body.AutoSize = false;
            body.Size = new Size(420, 70);
            body.Location = new Point(24, 66);
            Controls.Add(body);

            _keep = new CheckBox();
            _keep.Text = "保留我的数据（账号、视频、配置）";
            _keep.ForeColor = Color.FromArgb(200, 205, 202);
            _keep.AutoSize = true;
            _keep.Location = new Point(24, 146);
            Controls.Add(_keep);

            _ok = new Button();
            _ok.Text = "卸载";
            _ok.Size = new Size(110, 34);
            _ok.Location = new Point(224, 190);
            _ok.BackColor = Color.FromArgb(95, 214, 166);
            _ok.ForeColor = Color.FromArgb(10, 14, 12);
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.FlatAppearance.BorderSize = 0;
            _ok.Click += OnOk;
            Controls.Add(_ok);

            _cancel = new Button();
            _cancel.Text = "取消";
            _cancel.Size = new Size(100, 34);
            _cancel.Location = new Point(344, 190);
            _cancel.BackColor = Color.FromArgb(38, 44, 42);
            _cancel.ForeColor = Color.FromArgb(232, 234, 233);
            _cancel.FlatStyle = FlatStyle.Flat;
            _cancel.FlatAppearance.BorderSize = 0;
            _cancel.Click += delegate { Close(); };
            Controls.Add(_cancel);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
        }

        void OnOk(object sender, EventArgs e)
        {
            string extra = _keep.Checked ? "\n\n你的账号、视频和配置会保留在安装目录中。" : "\n\n所有本地数据（账号、视频、配置）都会删除。";
            DialogResult r = MessageBox.Show(
                "确定要卸载 dola-pool 吗？" + extra,
                "卸载 dola-pool",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return;

            _ok.Enabled = false;
            _cancel.Enabled = false;
            try
            {
                Program.Relaunch(_dir, _keep.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show("卸载失败：" + ex.Message, "dola-pool");
                _ok.Enabled = true;
                _cancel.Enabled = true;
            }
        }
    }
}
