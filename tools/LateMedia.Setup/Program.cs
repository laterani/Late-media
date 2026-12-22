using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LateMedia.Setup
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.Run(new SetupForm());
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Button _browseBtn;
        private readonly CheckBox _shortcutCheck;
        private readonly CheckBox _launchCheck;
        private readonly ProgressBar _progressBar;
        private readonly Label _statusLabel;
        private readonly Button _installBtn;
        private bool _installing;

        public SetupForm()
        {
            Text = "Cài đặt Late Media v1.0.0 (Windows x64)";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 290);
            Font = new Font("Segoe UI", 9.5F);

            var title = new Label
            {
                Text = "Late Media (VietDub Player) — Phiên bản 1.0.0",
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                AutoSize = false,
                Location = new Point(20, 16),
                Size = new Size(480, 28)
            };

            var subtitle = new Label
            {
                Text = "Trình phát video dịch phụ đề AI & thuyết minh tiếng Việt offline (bao gồm LibVLC + Piper TTS).",
                ForeColor = Color.DimGray,
                AutoSize = false,
                Location = new Point(20, 46),
                Size = new Size(480, 36)
            };

            var dirLabel = new Label
            {
                Text = "Thư mục cài đặt:",
                Location = new Point(20, 90),
                AutoSize = true
            };

            string defaultDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "LateMedia");

            _pathBox = new TextBox
            {
                Text = defaultDir,
                Location = new Point(20, 114),
                Size = new Size(375, 26)
            };

            _browseBtn = new Button
            {
                Text = "Chọn...",
                Location = new Point(405, 113),
                Size = new Size(95, 28)
            };
            _browseBtn.Click += (_, _) =>
            {
                using var dlg = new FolderBrowserDialog
                {
                    SelectedPath = _pathBox.Text,
                    Description = "Chọn thư mục để giải nén và cài đặt Late Media"
                };
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _pathBox.Text = dlg.SelectedPath;
                }
            };

            _shortcutCheck = new CheckBox
            {
                Text = "Tạo lối tắt trên Màn hình chính (Desktop) & Start Menu",
                Checked = true,
                AutoSize = true,
                Location = new Point(20, 150)
            };

            _launchCheck = new CheckBox
            {
                Text = "Mở Late Media ngay sau khi cài đặt xong",
                Checked = true,
                AutoSize = true,
                Location = new Point(20, 176)
            };

            _progressBar = new ProgressBar
            {
                Location = new Point(20, 210),
                Size = new Size(480, 18),
                Minimum = 0,
                Maximum = 100
            };

            _statusLabel = new Label
            {
                Text = "Sẵn sàng cài đặt (không cần cài sẵn .NET Runtime).",
                ForeColor = Color.DimGray,
                AutoSize = false,
                Location = new Point(20, 234),
                Size = new Size(340, 22)
            };

            _installBtn = new Button
            {
                Text = "Cài đặt ngay",
                Location = new Point(375, 240),
                Size = new Size(125, 34),
                BackColor = Color.FromArgb(14, 165, 233),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _installBtn.Click += async (_, _) => await StartInstallAsync();

            Controls.AddRange(new Control[]
            {
                title, subtitle, dirLabel, _pathBox, _browseBtn,
                _shortcutCheck, _launchCheck, _progressBar, _statusLabel, _installBtn
            });
        }

        private async Task StartInstallAsync()
        {
            if (_installing) return;
            string installDir = (_pathBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(installDir))
            {
                MessageBox.Show(this, "Vui lòng chọn thư mục cài đặt hợp lệ.", "Thiếu thư mục", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _installing = true;
            _installBtn.Enabled = false;
            _browseBtn.Enabled = false;
            _pathBox.ReadOnly = true;

            try
            {
                await Task.Run(() => ExtractPayload(installDir));

                if (_shortcutCheck.Checked)
                {
                    string exePath = Path.Combine(installDir, "VietDub.WPF.exe");
                    TryCreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Late Media.lnk"), exePath, installDir);
                    string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
                    TryCreateShortcut(Path.Combine(startMenuDir, "Late Media.lnk"), exePath, installDir);
                }

                _statusLabel.Text = "Cài đặt hoàn tất!";
                _progressBar.Value = 100;

                string targetExe = Path.Combine(installDir, "VietDub.WPF.exe");
                if (_launchCheck.Checked && File.Exists(targetExe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        WorkingDirectory = installDir,
                        UseShellExecute = true
                    });
                    Close();
                }
                else
                {
                    MessageBox.Show(this, $"Đã cài đặt Late Media thành công tại:\n{installDir}", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Cài đặt thất bại:\n{ex.Message}", "Lỗi cài đặt", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _statusLabel.Text = "Cài đặt gặp lỗi.";
                _installBtn.Enabled = true;
                _browseBtn.Enabled = true;
                _pathBox.ReadOnly = false;
                _installing = false;
            }
        }

        private void ExtractPayload(string installDir)
        {
            using Stream? resourceStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LateMediaPayload.zip");
            if (resourceStream == null)
            {
                throw new InvalidOperationException("Không tìm thấy dữ liệu gói cài đặt nhúng bên trong tệp EXE.");
            }

            Directory.CreateDirectory(installDir);
            string canonicalRoot = Path.GetFullPath(installDir);
            if (!canonicalRoot.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                canonicalRoot += Path.DirectorySeparatorChar;
            }

            using var archive = new ZipArchive(resourceStream, ZipArchiveMode.Read);
            int total = Math.Max(1, archive.Entries.Count);
            int current = 0;

            foreach (var entry in archive.Entries)
            {
                string destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                if (!destPath.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Đường dẫn giải nén không an toàn: {entry.FullName}");
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destPath);
                }
                else
                {
                    string? parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    entry.ExtractToFile(destPath, overwrite: true);
                }

                current++;
                if (current % 10 == 0 || current == total)
                {
                    int pct = Math.Min(99, (int)Math.Round(current * 100.0 / total));
                    BeginInvoke(new Action(() =>
                    {
                        _progressBar.Value = pct;
                        _statusLabel.Text = $"Đang giải nén ({current}/{total} tệp)...";
                    }));
                }
            }
        }

        private static void TryCreateShortcut(string lnkPath, string targetExe, string workDir)
        {
            try
            {
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic? shell = Activator.CreateInstance(shellType);
                if (shell == null) return;
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = targetExe;
                shortcut.WorkingDirectory = workDir;
                shortcut.Description = "Late Media - Trình phát video dịch phụ đề & thuyết minh AI";
                shortcut.Save();
            }
            catch
            {
                // Shortcut là tùy chọn bổ sung; không làm gián đoạn quá trình cài đặt
            }
        }
    }
}
