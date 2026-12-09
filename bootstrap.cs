using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DolaBootstrap
{
    static class Program
    {
        const string Magic = "DOLAPAY1";
        const int FooterSize = 48;

        static string _exePath;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _exePath = Application.ExecutablePath;
            Log("启动 pid=" + Process.GetCurrentProcess().Id + " exe=" + _exePath);
            try
            {
                Run(args);
            }
            catch (Exception ex)
            {
                Log("失败 " + ex);
                MessageBox.Show(
                    "启动失败：\n" + ex.Message + "\n\n详细日志已写入：\n" + LogPath,
                    "dola-pool",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        static string LogPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "dola-pool");
                try { Directory.CreateDirectory(dir); }
                catch { }
                return Path.Combine(dir, "bootstrap.log");
            }
        }

        static void Log(string message)
        {
            try
            {
                File.AppendAllText(
                    LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch
            {
            }
        }

        static void Run(string[] args)
        {
            Footer footer = ReadFooter();
            Log("载荷长度=" + footer.Length + " 偏移=" + footer.Offset + " hash=" + footer.Hash);

            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "dola-pool");
            string appDir = Path.Combine(baseDir, "app");
            string marker = Path.Combine(appDir, ".dola-payload");
            string targetExe = Path.Combine(appDir, "dola-pool-portable", "dola-pool.exe");

            if (IsReady(marker, footer.Hash, targetExe))
            {
                Log("缓存已就绪，直接启动");
                Launch(targetExe, appDir, args);
                return;
            }

            using (var mutex = new Mutex(false, "dola-pool-boot-" + footer.Hash.Substring(0, 12)))
            {
                bool acquired;
                try
                {
                    acquired = mutex.WaitOne(TimeSpan.FromMinutes(15));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
                if (!acquired)
                {
                    MessageBox.Show("另一个 dola-pool 正在准备运行文件，请稍后再试。", "dola-pool");
                    return;
                }
                try
                {
                    if (IsReady(marker, footer.Hash, targetExe))
                    {
                        Log("另一个实例已准备完成，直接启动");
                        Launch(targetExe, appDir, args);
                        return;
                    }

                    if (AppRunning(targetExe))
                    {
                        Log("检测到便携版正在运行，拒绝覆盖");
                        MessageBox.Show(
                            "检测到 dola-pool 正在运行。\n请先关闭它，再启动本程序完成更新。",
                            "dola-pool");
                        return;
                    }

                    Directory.CreateDirectory(baseDir);
                    SafeDelete(Path.Combine(baseDir, "app-new"));
                    SafeDelete(appDir);
                    Directory.CreateDirectory(appDir);
                    Log("开始解压到 " + appDir);
                    using (var form = new PrepForm())
                    {
                        form.Show();
                        Application.DoEvents();
                        Extract(footer, appDir, form);
                        File.WriteAllText(marker, footer.Hash, Encoding.ASCII);
                        Log("解压完成");
                        form.Close();
                    }

                    Log("启动");
                    Launch(targetExe, appDir, args);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        static bool AppRunning(string targetExe)
        {
            try
            {
                string want;
                try { want = Path.GetFullPath(targetExe); }
                catch { want = targetExe; }
                int self = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("dola-pool"))
                {
                    try
                    {
                        if (p.Id == self) continue;
                        string path = Path.GetFullPath(p.MainModule.FileName);
                        if (string.Equals(path, want, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        static void SafeDelete(string dir)
        {
            if (!Directory.Exists(dir)) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.Delete(dir, true);
                    return;
                }
                catch (Exception ex)
                {
                    Log("删除目录失败 " + dir + " : " + ex.Message);
                    System.Threading.Thread.Sleep(700);
                }
            }
            throw new IOException("无法清理旧目录：" + dir);
        }

        static bool IsReady(string marker, string hash, string targetExe)
        {
            try
            {
                return File.Exists(targetExe)
                    && File.Exists(marker)
                    && File.ReadAllText(marker).Trim() == hash;
            }
            catch
            {
                return false;
            }
        }

        static void Launch(string exe, string workDir, string[] args)
        {
            var psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            psi.UseShellExecute = true;
            if (args != null && args.Length > 0)
            {
                psi.Arguments = JoinArgs(args);
            }
            Process.Start(psi);
        }

        static string JoinArgs(string[] args)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string a = args[i] ?? "";
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                {
                    sb.Append(a);
                }
                else
                {
                    sb.Append('"');
                    sb.Append(a.Replace("\"", "\\\""));
                    sb.Append('"');
                }
            }
            return sb.ToString();
        }

        static void Extract(Footer footer, string appDir, PrepForm form)
        {
            string root = Path.GetFullPath(appDir);
            using (var fs = File.OpenRead(_exePath))
            using (var bounded = new BoundedStream(fs, footer.Offset, footer.Length))
            using (var zip = new ZipArchive(bounded, ZipArchiveMode.Read))
            {
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    total += entry.Length;
                }
                form.SetTotal(total);
                Application.DoEvents();

                long done = 0;
                byte[] buffer = new byte[1024 * 1024];
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string dest = Path.GetFullPath(Path.Combine(root, name));
                    if (dest != root &&
                        !dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException("压缩包内存在非法路径: " + entry.FullName);
                    }

                    if (entry.FullName.EndsWith("/"))
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }

                    string dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    using (var input = entry.Open())
                    using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            output.Write(buffer, 0, n);
                            done += n;
                            form.SetProgress(done, total);
                            Application.DoEvents();
                        }
                    }
                }
            }
        }

        static Footer ReadFooter()
        {
            using (var fs = File.OpenRead(_exePath))
            {
                long fileLen = fs.Length;
                if (fileLen < FooterSize)
                {
                    throw new Exception("文件不完整。");
                }
                byte[] tail = new byte[FooterSize];
                fs.Seek(-FooterSize, SeekOrigin.End);
                ReadExact(fs, tail, 0, FooterSize);

                for (int i = 0; i < 8; i++)
                {
                    if (tail[40 + i] != (byte)Magic[i])
                    {
                        throw new Exception("这不是 dola-pool 单文件版。");
                    }
                }

                long payload = BitConverter.ToInt64(tail, 0);
                if (payload <= 0 || payload > fileLen - FooterSize)
                {
                    throw new Exception("运行数据长度无效。");
                }

                var footer = new Footer();
                footer.Length = payload;
                footer.Offset = fileLen - FooterSize - payload;
                footer.Hash = ToHex(tail, 8, 32);
                return footer;
            }
        }

        static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0) throw new EndOfStreamException();
                read += n;
            }
        }

        static string ToHex(byte[] data, int offset, int count)
        {
            var sb = new StringBuilder(count * 2);
            for (int i = 0; i < count; i++)
            {
                sb.Append(data[offset + i].ToString("x2"));
            }
            return sb.ToString();
        }
    }

    class Footer
    {
        public long Length;
        public long Offset;
        public string Hash;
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

        public override long Length
        {
            get { return _length; }
        }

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

    class PrepForm : Form
    {
        readonly Label _title;
        readonly Label _status;
        readonly ProgressBar _bar;

        public PrepForm()
        {
            Text = "dola-pool 首次启动";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(470, 158);
            BackColor = Color.FromArgb(12, 15, 14);
            ForeColor = Color.FromArgb(232, 234, 233);
            Font = new Font("Microsoft YaHei UI", 9f);

            _title = new Label();
            _title.Text = "dola-pool 首次启动";
            _title.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _title.ForeColor = Color.FromArgb(95, 214, 166);
            _title.AutoSize = true;
            _title.Location = new Point(20, 18);

            _status = new Label();
            _status.Text = "正在准备运行文件（约 1–2 分钟）…";
            _status.AutoSize = true;
            _status.ForeColor = Color.FromArgb(200, 205, 202);
            _status.Location = new Point(20, 55);

            _bar = new ProgressBar();
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            _bar.Location = new Point(20, 90);
            _bar.Size = new Size(430, 18);
            _bar.Style = ProgressBarStyle.Continuous;

            Controls.Add(_title);
            Controls.Add(_status);
            Controls.Add(_bar);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }
        }

        public void SetTotal(long total)
        {
            _status.Text = string.Format(
                "正在准备运行文件 0%    0 / {0} MB",
                total / 1048576);
        }

        public void SetProgress(long done, long total)
        {
            int pct = total > 0 ? (int)(done * 100 / total) : 0;
            if (pct > 100) pct = 100;
            _bar.Value = pct;
            _status.Text = string.Format(
                "正在准备运行文件 {0}%    {1} / {2} MB",
                pct,
                done / 1048576,
                total / 1048576);
        }
    }
}
