// AI Gateway 1.1.0 installer / uninstaller (compiled with .NET Framework 4.8 csc.exe, C# 5).
//
// Setup exe     : csc /target:winexe /resource:payload.zip,payload.zip Setup.cs Version.cs
// Uninstall exe : csc /target:winexe Setup.cs Version.cs        (no payload; runs uninstall directly)
//
// Silent install  : AI-Gateway-Setup-1.1.0.exe /S [/D=C:\path] [/NORUN]
// Silent uninstall: uninstall.exe /S
// Interactive     : double click
//
// Per-user install: no admin required, default %LOCALAPPDATA%\Programs\AI Gateway.
// User data (%APPDATA%\AIGateway) is never touched by install or uninstall.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AigwSetup
{
    internal static class Program
    {
        internal const string AppName = "AI Gateway";
        internal const string AppId = "AIGW-Desktop";
        internal const string Publisher = "AIGW Desktop";
        internal const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AIGW-Desktop";
        internal const string PayloadResourceName = "payload.zip";

        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool uninstall = false;
            bool noRun = false;
            string dir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase)) silent = true;
                else if (string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
                else if (string.Equals(a, "/NORUN", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--no-run", StringComparison.OrdinalIgnoreCase)) noRun = true;
                else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(3).Trim('"');
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(6).Trim('"');
            }
            try
            {
                if (uninstall) return Uninstaller.Run(dir, silent);
                if (silent) return Installer.Install(dir, true, noRun, null);

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (SetupForm form = new SetupForm(dir))
                {
                    Application.Run(form);
                }
                return 0;
            }
            catch (Exception ex)
            {
                string hint = DescribeError(ex, dir);
                LogError(ex, hint);
                if (!silent) MessageBox.Show("操作失败：\r\n" + hint, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static bool IsAccessDenied(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is UnauthorizedAccessException) return true;
            }
            return false;
        }

        /** 把异常翻译成能照着做的说明：尤其是「访问被拒绝」——它几乎都是目录选错或安装包放错了位置。 */
        internal static string DescribeError(Exception ex, string dir)
        {
            if (IsAccessDenied(ex))
            {
                string target = string.IsNullOrEmpty(dir) ? Paths.DefaultFull() : dir;
                return "无法写入安装目录：\r\n" + target + "\r\n\r\n"
                    + "原因：访问被拒绝（没有写入权限，或安装包所在的目录被运行环境限制写入）。\r\n\r\n"
                    + "解决办法（任选其一）：\r\n"
                    + "1) 直接使用默认目录（D 盘可用时为 D:\\AI Gateway；没有 D 盘时退回按用户目录，都不需要管理员权限）：\r\n   " + Paths.DefaultFull() + "\r\n"
                    + "2) 如果安装包放在 IDE / 工作区等受限目录里，请先把安装包复制到桌面或 D:\\ 根目录，再双击运行；\r\n"
                    + "3) 换一个你有写入权限的目录，或右键安装包选择「以管理员身份运行」。";
            }
            return ex.Message;
        }

        internal static void LogError(Exception ex, string hint)
        {
            // 静默安装出错时没有弹窗可看：把异常写到安装包旁边或 %TEMP%，便于排查。
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n"
                + (string.IsNullOrEmpty(hint) ? "" : hint + "\r\n\r\n") + ex.ToString();
            string[] dirs = new string[]
            {
                Path.GetDirectoryName(Application.ExecutablePath),
                Path.GetTempPath(),
            };
            foreach (string d in dirs)
            {
                try
                {
                    if (!string.IsNullOrEmpty(d) && Directory.Exists(d))
                    {
                        File.WriteAllText(Path.Combine(d, "aigw-setup-error.log"), text);
                        return;
                    }
                }
                catch
                {
                }
            }
        }
    }

    internal static class Paths
    {
        /** 默认安装目录：D 盘可用时装到 D:\AI Gateway（应用同名文件夹）；没有 D 盘再退回按用户目录。 */
        internal static string DefaultInstallDir()
        {
            try
            {
                if (Directory.Exists(@"D:\"))
                {
                    foreach (DriveInfo di in DriveInfo.GetDrives())
                    {
                        if (di.Name.StartsWith("D:", StringComparison.OrdinalIgnoreCase) && di.IsReady)
                        {
                            return Path.Combine(@"D:\", "AI Gateway");
                        }
                    }
                }
            }
            catch
            {
            }
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\AI Gateway");
        }

        /** 默认目录的完整路径（用于错误提示与「改用默认目录重试」）。 */
        internal static string DefaultFull()
        {
            return Path.GetFullPath(DefaultInstallDir());
        }

        /**
         * 建议安装目录（默认值）：
         * 本机已装过且目录还在（注册表 AIGW-Desktop 的 InstallLocation 有效）→ 沿用它覆盖升级；
         * 否则用 DefaultInstallDir()（D:\AI Gateway）。迭代更新因此总是覆盖到同一个文件夹。
         */
        internal static string RecommendedDir()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.UninstallRegistryKey))
                {
                    if (k != null)
                    {
                        string loc = k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(loc))
                        {
                            string full = Normalize(loc);
                            if (File.Exists(Path.Combine(full, "AI Gateway.exe"))) return full;
                        }
                    }
                }
            }
            catch
            {
            }
            return DefaultFull();
        }

        internal static string Normalize(string dir)
        {
            if (string.IsNullOrEmpty(dir)) dir = RecommendedDir();
            dir = dir.Trim().Trim('"');
            if (dir.Length == 0) dir = RecommendedDir();
            return Path.GetFullPath(dir);
        }

        internal static string InstalledDir()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.UninstallRegistryKey))
                {
                    if (k != null)
                    {
                        string loc = k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(loc)) return Normalize(loc);
                    }
                }
            }
            catch
            {
            }
            return DefaultInstallDir();
        }
    }

    internal static class Installer
    {
        internal static int Install(string dir, bool desktopShortcut, bool noRun, Action<string, int> progress)
        {
            string target = Paths.Normalize(dir);
            Report(progress, "正在准备安装目录…", 2);
            StopRunning(target);
            Directory.CreateDirectory(target);
            // 覆盖升级：先把旧版本的应用文件清掉（数据在 %APPDATA%\AIGateway，不在这里），
            // 免得旧版本的 jar / 前端资源混在新版本里；不是本应用目录时什么都不动。
            CleanPreviousInstall(target);

            ExtractPayload(target, progress);

            Report(progress, "正在创建快捷方式与卸载项…", 94);
            CreateShortcuts(target, desktopShortcut);
            RegisterUninstall(target);

            Report(progress, "安装完成", 100);
            if (!noRun)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(target, "AI Gateway.exe"))
                    {
                        WorkingDirectory = target,
                    });
                }
                catch
                {
                }
            }
            return 0;
        }

        /** 覆盖升级前清理旧版本已知子目录与文件；失败不致命（后续解压会覆盖同名文件）。 */
        private static void CleanPreviousInstall(string target)
        {
            try
            {
                bool own = File.Exists(Path.Combine(target, "AI Gateway.exe"))
                    && File.Exists(Path.Combine(target, "app", "aigw-server.jar"));
                if (!own) return;
                string[] dirs = new string[] { "app", "web", "runtime", "shell" };
                foreach (string d in dirs)
                {
                    string p = Path.Combine(target, d);
                    if (Directory.Exists(p)) Directory.Delete(p, true);
                }
                string[] files = new string[]
                {
                    "AI Gateway.exe", "uninstall.exe", "THIRD_PARTY_NOTICES.txt",
                    "WebView2Loader.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
                };
                foreach (string f in files)
                {
                    string p = Path.Combine(target, f);
                    if (File.Exists(p)) File.Delete(p);
                }
            }
            catch
            {
            }
        }

        private static void ExtractPayload(string target, Action<string, int> progress)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream res = asm.GetManifestResourceStream(Program.PayloadResourceName))
            {
                if (res == null) throw new InvalidOperationException("安装包损坏：缺少内嵌负载 payload.zip");
                using (ZipArchive zip = new ZipArchive(res, ZipArchiveMode.Read))
                {
                    string root = target.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    int total = zip.Entries.Count;
                    int index = 0;
                    byte[] buf = new byte[81920];
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        index++;
                        string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        if (name.Length == 0) continue;
                        string dest = Path.GetFullPath(Path.Combine(target, name));
                        bool inside = dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(dest, target, StringComparison.OrdinalIgnoreCase);
                        if (!inside) throw new InvalidOperationException("安装包包含非法路径：" + entry.FullName);
                        if (name.EndsWith(Path.DirectorySeparatorChar.ToString()))
                        {
                            Directory.CreateDirectory(dest);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using (Stream src = entry.Open())
                        using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                        }
                        if (progress != null && (index % 10) == 0)
                        {
                            int pct = 5 + (index * 86) / Math.Max(1, total);
                            Report(progress, "正在释放文件 " + index + " / " + total + " …", pct);
                        }
                    }
                }
            }
        }

        internal static void StopRunning(string target)
        {
            string prefix = target.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] names = new string[] { "AI Gateway", "javaw", "java" };
            foreach (string name in names)
            {
                Process[] procs;
                try
                {
                    procs = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }
                foreach (Process p in procs)
                {
                    try
                    {
                        string path = p.MainModule.FileName;
                        if (!string.IsNullOrEmpty(path) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            p.Kill();
                            p.WaitForExit(5000);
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
        }

        private static void CreateShortcuts(string target, bool desktopShortcut)
        {
            string exe = Path.Combine(target, "AI Gateway.exe");
            string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AI Gateway.lnk");
            CreateShortcutFile(startMenu, exe, target);
            if (desktopShortcut)
            {
                string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AI Gateway.lnk");
                CreateShortcutFile(desktop, exe, target);
            }
        }

        private static void CreateShortcutFile(string linkPath, string targetExe, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { targetExe });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workDir });
            linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { targetExe + ",0" });
            linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { Program.AppName });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        private static void RegisterUninstall(string target)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.UninstallRegistryKey))
            {
                if (k == null) return;
                string exe = Path.Combine(target, "AI Gateway.exe");
                string unins = Path.Combine(target, "uninstall.exe");
                k.SetValue("DisplayName", Program.AppName + " " + AppInfo.Version);
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("Publisher", Program.Publisher);
                k.SetValue("InstallLocation", target);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("UninstallString", "\"" + unins + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + unins + "\" /uninstall /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", DirectorySizeKb(target), RegistryValueKind.DWord);
            }
        }

        internal static int DirectorySizeKb(string dir)
        {
            long sum = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { sum += new FileInfo(f).Length; }
                    catch { }
                }
            }
            catch
            {
            }
            long kb = sum / 1024;
            return kb > Int32.MaxValue ? Int32.MaxValue : (int)kb;
        }

        private static void Report(Action<string, int> progress, string message, int percent)
        {
            if (progress != null) progress(message, percent);
        }
    }

    internal static class Uninstaller
    {
        internal static int Run(string dir, bool silent)
        {
            string target = Paths.Normalize(string.IsNullOrEmpty(dir) ? Paths.InstalledDir() : dir);
            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "确定要卸载 " + Program.AppName + " " + AppInfo.Version + " 吗？\r\n\r\n安装目录：" + target
                        + "\r\n用户数据（%APPDATA%\\AIGateway）会保留，不会删除。",
                    Program.AppName + " 卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return 0;
            }

            bool ownDir = IsOwnInstallDir(target);
            if (ownDir) Installer.StopRunning(target);
            DeleteShortcuts(target);
            try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstallRegistryKey, false); }
            catch { }

            if (!silent)
            {
                MessageBox.Show("已卸载 " + Program.AppName + "。\r\n用户数据保留在 %APPDATA%\\AIGateway。",
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (ownDir) ScheduleDirectoryRemoval(target);
            return 0;
        }

        private static bool IsOwnInstallDir(string target)
        {
            try
            {
                return File.Exists(Path.Combine(target, "AI Gateway.exe"))
                    && File.Exists(Path.Combine(target, "app", "aigw-server.jar"))
                    && Directory.Exists(Path.Combine(target, "runtime"));
            }
            catch
            {
                return false;
            }
        }

        private static void DeleteShortcuts(string target)
        {
            // 只删“指向本项目安装目录”的快捷方式：不碰旧版 AI Gateway（Inno 安装）或其它副本的快捷方式。
            string prefix = target.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] links = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AI Gateway.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AI Gateway.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "AI Gateway.lnk"),
            };
            foreach (string l in links)
            {
                try
                {
                    if (!File.Exists(l)) continue;
                    string linkTarget = ReadShortcutTarget(l);
                    if (!string.IsNullOrEmpty(linkTarget) && linkTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(l);
                    }
                }
                catch
                {
                }
            }
        }

        private static string ReadShortcutTarget(string linkPath)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                object value = link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null);
                return value as string;
            }
            catch
            {
                return null;
            }
        }

        private static void ScheduleDirectoryRemoval(string target)
        {
            try
            {
                // 卸载程序自身就在要删除的目录里：交给一个隐藏 cmd 等本进程退出后再删。
                string cmd = "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + target + "\"";
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmd);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Path.GetTempPath();
                Process.Start(psi);
            }
            catch
            {
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox pathBox;
        private readonly CheckBox desktopBox;
        private readonly CheckBox runBox;
        private readonly Button installButton;
        private readonly Button browseButton;
        private readonly Button cancelButton;
        private readonly Label statusLabel;
        private readonly ProgressBar progress;

        internal SetupForm(string initialDir)
        {
            Text = Program.AppName + " " + AppInfo.Version + " 安装";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(540, 262);
            try { Font = new Font("Microsoft YaHei UI", 9F); }
            catch { }
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "将 " + Program.AppName + " " + AppInfo.Version + " 安装到本机（按用户安装，不需要管理员权限）";
            title.AutoSize = false;
            title.Location = new Point(16, 14);
            title.Size = new Size(508, 22);
            Controls.Add(title);

            Label dirLabel = new Label();
            dirLabel.Text = "安装目录：";
            dirLabel.AutoSize = false;
            dirLabel.Location = new Point(16, 53);
            dirLabel.Size = new Size(80, 22);
            Controls.Add(dirLabel);

            pathBox = new TextBox();
            pathBox.Location = new Point(98, 50);
            pathBox.Size = new Size(334, 23);
            pathBox.Text = initialDir != null && initialDir.Length > 0 ? initialDir : Paths.RecommendedDir();
            Controls.Add(pathBox);

            browseButton = new Button();
            browseButton.Text = "浏览…";
            browseButton.Location = new Point(438, 48);
            browseButton.Size = new Size(84, 27);
            browseButton.Click += OnBrowse;
            Controls.Add(browseButton);

            desktopBox = new CheckBox();
            desktopBox.Text = "创建桌面快捷方式";
            desktopBox.Checked = true;
            desktopBox.AutoSize = true;
            desktopBox.Location = new Point(98, 86);
            Controls.Add(desktopBox);

            runBox = new CheckBox();
            runBox.Text = "安装完成后运行 " + Program.AppName;
            runBox.Checked = true;
            runBox.AutoSize = true;
            runBox.Location = new Point(98, 112);
            Controls.Add(runBox);

            progress = new ProgressBar();
            progress.Location = new Point(16, 152);
            progress.Size = new Size(506, 16);
            progress.Minimum = 0;
            progress.Maximum = 100;
            Controls.Add(progress);

            statusLabel = new Label();
            statusLabel.Text = "默认安装到 D:\\AI Gateway（已装过则沿用原目录覆盖升级）。若安装包放在 IDE/工作区等受限目录里且提示「访问被拒绝」，请先复制到桌面或 D:\\ 根目录再运行。";
            statusLabel.AutoSize = false;
            statusLabel.Location = new Point(16, 174);
            statusLabel.Size = new Size(506, 22);
            Controls.Add(statusLabel);

            installButton = new Button();
            installButton.Text = "安装";
            installButton.Location = new Point(336, 210);
            installButton.Size = new Size(92, 32);
            installButton.Click += OnInstall;
            Controls.Add(installButton);

            cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(434, 210);
            cancelButton.Size = new Size(88, 32);
            cancelButton.Click += OnCancel;
            Controls.Add(cancelButton);

            AcceptButton = installButton;
            CancelButton = cancelButton;
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择安装目录（将直接安装到这个文件夹）";
                try
                {
                    if (Directory.Exists(pathBox.Text)) dlg.SelectedPath = pathBox.Text;
                }
                catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedPath.Length > 0)
                {
                    pathBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnCancel(object sender, EventArgs e)
        {
            Close();
        }

        private void SetBusy(bool busy)
        {
            pathBox.Enabled = !busy;
            browseButton.Enabled = !busy;
            desktopBox.Enabled = !busy;
            runBox.Enabled = !busy;
            installButton.Enabled = !busy;
            cancelButton.Enabled = !busy;
        }

        private void OnInstall(object sender, EventArgs e)
        {
            string dir;
            try
            {
                dir = Paths.Normalize(pathBox.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "安装目录无效：" + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            pathBox.Text = dir;
            SetBusy(true);
            statusLabel.Text = "正在安装…";
            bool shortcut = desktopBox.Checked;
            bool run = runBox.Checked;

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                Exception error = null;
                try
                {
                    Installer.Install(dir, shortcut, true, Progress);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        SetBusy(false);
                        if (error != null)
                        {
                            statusLabel.Text = "安装失败";
                            string hint = Program.DescribeError(error, dir);
                            string defaultDir = Paths.DefaultFull();
                            if (Program.IsAccessDenied(error) && !string.Equals(dir, defaultDir, StringComparison.OrdinalIgnoreCase))
                            {
                                // 选到了没权限/受限的目录：给出说明，并允许一键改用默认目录重试
                                DialogResult retry = MessageBox.Show(this,
                                    "安装失败：\r\n" + hint + "\r\n\r\n是否改用默认目录重试？\r\n" + defaultDir,
                                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                                if (retry == DialogResult.Yes)
                                {
                                    pathBox.Text = defaultDir;
                                    OnInstall(this, EventArgs.Empty);
                                }
                                return;
                            }
                            MessageBox.Show(this, "安装失败：\r\n" + hint, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                        progress.Value = 100;
                        statusLabel.Text = "安装完成";
                        MessageBox.Show(this, Program.AppName + " " + AppInfo.Version + " 已安装到：\r\n" + dir,
                            Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        if (run)
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo(Path.Combine(dir, "AI Gateway.exe"))
                                {
                                    WorkingDirectory = dir,
                                });
                            }
                            catch
                            {
                            }
                        }
                        Close();
                    });
                }
                catch
                {
                }
            });
        }

        private void Progress(string message, int percent)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    statusLabel.Text = message;
                    int v = percent;
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    progress.Value = v;
                });
            }
            catch
            {
            }
        }
    }
}
