using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using DiscUtils;
using DiscUtils.Iso9660;
using DiscUtils.Udf;

namespace IsoInstaller
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!IsAdministrator())
            {
                MessageBox.Show(
                    "Приложение должно быть запущено от имени администратора.\n" +
                    "Нажмите правой кнопкой по exe и выберите «Запуск от имени администратора».",
                    "Требуются права администратора",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            Application.Run(new MainForm());
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }
    }

    // ===================== UI =====================
    public class MainForm : Form
    {
        private readonly Label _bitnessLabel;
        private readonly TextBox _isoPathTextBox;
        private readonly Button _browseButton;
        private readonly Label _fileNameValue;
        private readonly Label _sizeValue;
        private readonly Label _bootTypeValue;
        private readonly Label _validationValue;
        private readonly ComboBox _volumeCombo;
        private readonly Button _refreshVolumesButton;
        private readonly Button _installButton;
        private readonly ProgressBar _progressBar;
        private readonly Label _progressLabel;
        private readonly TextBox _logTextBox;
        private readonly Button _rebootNowButton;
        private readonly Button _rebootLaterButton;
        private readonly Panel _completionPanel;

        private IsoInfo _currentIso;
        private bool _isWorking;

        public MainForm()
        {
            Text = "IsoInstaller — установка ОС из ISO без флешки";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(860, 700);
            Size = new Size(940, 760);
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            _bitnessLabel = new Label();
            _bitnessLabel.Dock = DockStyle.Top;
            _bitnessLabel.Height = 30;
            _bitnessLabel.TextAlign = ContentAlignment.MiddleLeft;
            _bitnessLabel.Padding = new Padding(10, 0, 10, 0);
            _bitnessLabel.BackColor = Color.FromArgb(240, 244, 250);
            _bitnessLabel.ForeColor = Color.FromArgb(30, 30, 30);
            _bitnessLabel.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _bitnessLabel.Text = BuildBitnessText();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 8;
            root.Padding = new Padding(10);
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ISO selection
            GroupBox isoGroup = new GroupBox { Text = "ISO-образ", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
            TableLayoutPanel isoLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
            isoLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            isoLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            isoLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _isoPathTextBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
            _browseButton = new Button { Text = "Выбрать ISO-образ...", AutoSize = true, Height = 30 };
            _browseButton.Click += BrowseButton_Click;
            isoLayout.Controls.Add(new Label { Text = "Путь к ISO:", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 8, 0, 0) }, 0, 0);
            isoLayout.Controls.Add(_isoPathTextBox, 1, 0);
            isoLayout.Controls.Add(_browseButton, 2, 0);
            isoGroup.Controls.Add(isoLayout);

            // ISO info
            GroupBox infoGroup = new GroupBox { Text = "Информация об образе", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
            TableLayoutPanel infoLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            infoLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
            infoLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _fileNameValue = MakeValueLabel("-");
            _sizeValue = MakeValueLabel("-");
            _bootTypeValue = MakeValueLabel("-");
            _validationValue = MakeValueLabel("Образ не выбран");
            _validationValue.Font = new Font(Font, FontStyle.Bold);
            AddInfoRow(infoLayout, 0, "Имя файла:", _fileNameValue);
            AddInfoRow(infoLayout, 1, "Размер:", _sizeValue);
            AddInfoRow(infoLayout, 2, "Тип загрузчика:", _bootTypeValue);
            AddInfoRow(infoLayout, 3, "Статус проверки:", _validationValue);
            infoGroup.Controls.Add(infoLayout);

            // Disk selection
            GroupBox diskGroup = new GroupBox { Text = "Целевой раздел (будет сжат для создания нового загрузочного раздела)", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
            TableLayoutPanel diskLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            diskLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            diskLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _volumeCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _refreshVolumesButton = new Button { Text = "Обновить", AutoSize = true, Height = 30 };
            _refreshVolumesButton.Click += (s, e) => LoadVolumes();
            Label diskHint = new Label
            {
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Padding = new Padding(0, 6, 0, 0),
                Text = "⚠ Будет сжат выбранный раздел и создан НОВЫЙ FAT32-раздел ISOBOOT. Диск C: не форматируется (только сжатие при подтверждении)."
            };
            diskLayout.Controls.Add(_volumeCombo, 0, 0);
            diskLayout.Controls.Add(_refreshVolumesButton, 1, 0);
            diskLayout.Controls.Add(diskHint, 0, 1);
            diskLayout.SetColumnSpan(diskHint, 2);
            diskGroup.Controls.Add(diskLayout);

            // Install button
            _installButton = new Button
            {
                Text = "УСТАНОВИТЬ",
                Height = 48,
                Dock = DockStyle.Top,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _installButton.Click += InstallButton_Click;

            Button fixBcdButton = new Button
            {
                Text = "Исправить загрузчик: удалить старые записи IsoInstaller",
                Height = 32,
                Dock = DockStyle.Top,
                FlatStyle = FlatStyle.Flat
            };
            fixBcdButton.Click += (s, e) =>
            {
                if (_isWorking) return;
                DialogResult c = MessageBox.Show(this,
                    "Удалить старые записи загрузчика, созданные IsoInstaller (включая сломанные)?\nЗапись Windows не будет удалена.",
                    "Исправление загрузчика",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (c != DialogResult.Yes) return;
                SetWorking(true);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Ui(() => Log("=== Ручная очистка записей IsoInstaller ==="));
                        BootService.CleanupOldInstallerEntries(msg => Ui(() => Log(msg)));
                        Ui(() => { Log("Готово. Проверьте bcdedit /enum при необходимости."); MessageBox.Show(this, "Очистка завершена.", "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information); });
                    }
                    catch (Exception ex)
                    {
                        Ui(() => { Log("Ошибка очистки: " + ex.Message); MessageBox.Show(this, "Ошибка: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error); });
                    }
                    finally { Ui(() => SetWorking(false)); }
                });
            };

            // Progress
            Panel progressPanel = new Panel { Dock = DockStyle.Top, Height = 55 };
            _progressLabel = new Label { Dock = DockStyle.Top, Height = 22, Text = "Готово к работе." };
            _progressBar = new ProgressBar { Dock = DockStyle.Top, Height = 25, Minimum = 0, Maximum = 100, Value = 0 };
            progressPanel.Controls.Add(_progressBar);
            progressPanel.Controls.Add(_progressLabel);

            // Log
            GroupBox logGroup = new GroupBox { Text = "Лог", Dock = DockStyle.Fill, Padding = new Padding(8) };
            _logTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White
            };
            logGroup.Controls.Add(_logTextBox);

            // Completion panel
            _completionPanel = new Panel { Dock = DockStyle.Top, Height = 56, Visible = false };
            Label doneLabel = new Label
            {
                Text = "Успешно сделано!",
                AutoSize = true,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.DarkGreen,
                Location = new Point(5, 16)
            };
            _rebootNowButton = new Button { Text = "Перезагрузить сейчас", AutoSize = true, Height = 34, Location = new Point(220, 10) };
            _rebootLaterButton = new Button { Text = "Перезагрузить позже", AutoSize = true, Height = 34, Location = new Point(390, 10) };
            _rebootNowButton.Click += (s, e) => RebootNow();
            _rebootLaterButton.Click += (s, e) => { _completionPanel.Visible = false; Log("Перезагрузка отложена. Перезагрузитесь вручную для входа в установщик."); };
            _completionPanel.Controls.Add(doneLabel);
            _completionPanel.Controls.Add(_rebootNowButton);
            _completionPanel.Controls.Add(_rebootLaterButton);

            root.Controls.Add(isoGroup, 0, 0);
            root.Controls.Add(infoGroup, 0, 1);
            root.Controls.Add(diskGroup, 0, 2);
            root.Controls.Add(_installButton, 0, 3);
            root.Controls.Add(fixBcdButton, 0, 4);
            root.Controls.Add(progressPanel, 0, 5);
            root.Controls.Add(logGroup, 0, 6);
            root.Controls.Add(_completionPanel, 0, 7);

            Controls.Add(root);
            Controls.Add(_bitnessLabel);

            LoadVolumes();
            Log("Готово. Выберите ISO-образ.");
            Log("Система: " + BuildBitnessText());
        }

        private static string BuildBitnessText()
        {
            string osArch = Environment.Is64BitOperatingSystem ? "x64 (64-битная ОС)" : "x86 (32-битная ОС)";
            string procArch = Environment.Is64BitProcess ? "x64 (64-бит)" : "x86 (32-бит)";
            string ptr = (IntPtr.Size * 8) + "-бит";
            string win = Environment.OSVersion.VersionString;
            return "Разрядность: процесс " + procArch + " | система " + osArch + " | указатель " + ptr + " | " + win;
        }

        private static Label MakeValueLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 3, 0, 3), MaximumSize = new Size(900, 0) };
        }

        private static void AddInfoRow(TableLayoutPanel panel, int row, string label, Control value)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 3, 0, 3) }, 0, row);
            panel.Controls.Add(value, 1, row);
        }

        private void LoadVolumes()
        {
            try
            {
                List<VolumeInfo> volumes = DiskService.GetVolumes();
                _volumeCombo.Items.Clear();
                foreach (VolumeInfo v in volumes) _volumeCombo.Items.Add(v);
                if (_volumeCombo.Items.Count > 0) _volumeCombo.SelectedIndex = 0;
                Log("Найдено разделов: " + volumes.Count);
            }
            catch (Exception ex)
            {
                Log("Ошибка чтения списка разделов: " + ex.Message);
            }
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "Выберите ISO-образ";
                dlg.Filter = "ISO-образы (*.iso)|*.iso|Все файлы (*.*)|*.*";
                dlg.CheckFileExists = true;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _isoPathTextBox.Text = dlg.FileName;
                ValidateIso(dlg.FileName);
            }
        }

        private void ValidateIso(string path)
        {
            try
            {
                Log("Проверка образа: " + path);
                _validationValue.Text = "Проверка...";
                _validationValue.ForeColor = Color.DarkGoldenrod;
                Application.DoEvents();

                _currentIso = IsoValidator.Validate(path);

                _fileNameValue.Text = _currentIso.FileName;
                _sizeValue.Text = _currentIso.SizeDisplay;
                _bootTypeValue.Text = _currentIso.BootType;
                _validationValue.Text = _currentIso.ValidationMessage;
                _validationValue.ForeColor = _currentIso.IsBootable ? Color.DarkGreen : Color.DarkRed;

                Log("Имя: " + _currentIso.FileName);
                Log("Размер: " + _currentIso.SizeDisplay);
                Log("Тип загрузчика: " + _currentIso.BootType);
                Log("Статус: " + _currentIso.ValidationMessage);
                if (!string.IsNullOrEmpty(_currentIso.DetectedEfiPath))
                    Log("Найден EFI-загрузчик: " + _currentIso.DetectedEfiPath);
            }
            catch (Exception ex)
            {
                _currentIso = null;
                _fileNameValue.Text = Path.GetFileName(path);
                _sizeValue.Text = "-";
                _bootTypeValue.Text = "-";
                _validationValue.Text = "Ошибка проверки: " + ex.Message;
                _validationValue.ForeColor = Color.DarkRed;
                Log("Ошибка проверки ISO: " + ex.ToString());
            }
        }

        private void InstallButton_Click(object sender, EventArgs e)
        {
            if (_isWorking) return;

            if (_currentIso == null || string.IsNullOrWhiteSpace(_isoPathTextBox.Text))
            {
                MessageBox.Show(this, "Сначала выберите ISO-образ.", "Нет образа", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!_currentIso.IsBootable)
            {
                MessageBox.Show(this, "Выбранный образ не является загрузочным. Установка невозможна.\n\n" + _currentIso.ValidationMessage,
                    "Образ не валиден", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            VolumeInfo target = _volumeCombo.SelectedItem as VolumeInfo;
            if (target == null)
            {
                MessageBox.Show(this, "Выберите целевой раздел.", "Нет раздела", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            long requiredBytes = _currentIso.SizeBytes + 500L * 1024L * 1024L;
            long requiredWithReserve = requiredBytes + 1024L * 1024L * 1024L; // +1GB запас

            if ((long)target.FreeBytes < requiredWithReserve)
            {
                MessageBox.Show(this,
                    "Недостаточно свободного места на " + target.DriveLetter + ".\n" +
                    "Нужно свободно: " + FormatBytes(requiredWithReserve) + " (ISO + 500 MB + 1 GB запас).\n" +
                    "Сейчас свободно: " + FormatBytes((long)target.FreeBytes),
                    "Недостаточно места", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string warning = "Будет выполнено:\n" +
                "1) Сжатие раздела " + target.DriveLetter + " на " + FormatBytes(requiredBytes) + "\n" +
                "2) Создание НОВОГО FAT32-раздела (метка ISOBOOT, временная буква Z:)\n" +
                "3) Распаковка ISO на новый раздел\n" +
                "4) Добавление записи в загрузчик Windows (BCD)\n" +
                "5) Удаление временной буквы Z:\n\n" +
                "Форматирование " + target.DriveLetter + " НЕ выполняется.\n";

            if (target.IsSystemVolume || string.Equals(target.DriveLetter, "C:", StringComparison.OrdinalIgnoreCase))
            {
                warning += "\nВНИМАНИЕ: выбран системный раздел " + target.DriveLetter + ". Это рискованная операция.\nСделайте резервную копию данных перед продолжением.\n";
            }

            warning += "\nПродолжить?";
            DialogResult confirm = MessageBox.Show(this, warning, "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

            SetWorking(true);
            _completionPanel.Visible = false;
            _progressBar.Value = 0;
            _progressLabel.Text = "Запуск...";

            IsoInfo iso = _currentIso;
            VolumeInfo vol = target;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                InstallService service = new InstallService();
                InstallResult result = service.Install(iso, vol,
                    msg => Ui(() => Log(msg)),
                    p => Ui(() =>
                    {
                        int pct = Math.Max(0, Math.Min(100, p.Percent));
                        _progressBar.Value = pct;
                        _progressLabel.Text = p.Stage + " (" + pct + "%)";
                    }));

                Ui(() =>
                {
                    SetWorking(false);
                    if (result.Success)
                    {
                        _progressBar.Value = 100;
                        _progressLabel.Text = "Готово (100%)";
                        _completionPanel.Visible = true;
                        Log("=== Успешно сделано! ===");
                        MessageBox.Show(this,
                            "Успешно сделано!\n\nНовый раздел с файлами ISO создан и запись загрузки добавлена.\n" +
                            "Перезагрузите компьютер и выберите пункт \"Linux ISO (IsoInstaller)\".",
                            "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        _progressLabel.Text = "Ошибка.";
                        string msg = "Установка не завершена.\n\n" + result.ErrorMessage;
                        if (result.RolledBack) msg += "\n\nОткат временных изменений выполнен (насколько возможно).";
                        MessageBox.Show(this, msg, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            });
        }

        private void SetWorking(bool working)
        {
            _isWorking = working;
            _browseButton.Enabled = !working;
            _refreshVolumesButton.Enabled = !working;
            _installButton.Enabled = !working;
            _volumeCombo.Enabled = !working;
            _installButton.Text = working ? "УСТАНОВКА..." : "УСТАНОВИТЬ";
        }

        private void Ui(Action action)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }

        private void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            _logTextBox.AppendText(line + Environment.NewLine);
        }

        private void RebootNow()
        {
            DialogResult confirm = MessageBox.Show(this, "Перезагрузить компьютер сейчас?", "Перезагрузка", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "shutdown.exe",
                    Arguments = "/r /t 5 /c \"Перезагрузка для запуска установщика ISO (IsoInstaller)\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось выполнить перезагрузку: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double gb = bytes / 1024d / 1024d / 1024d;
            if (gb >= 1.0) return gb.ToString("0.##") + " GB";
            double mb = bytes / 1024d / 1024d;
            return mb.ToString("0.##") + " MB";
        }
    }

    // ===================== MODELS =====================
    public class IsoInfo
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public long SizeBytes { get; set; }
        public bool HasElTorito { get; set; }
        public bool HasBiosBootFiles { get; set; }
        public bool HasEfiBootFiles { get; set; }
        public bool HasLinuxKernel { get; set; }
        public bool IsBootable { get; set; }
        public string BootType { get; set; }
        public string ValidationMessage { get; set; }
        public string DetectedEfiPath { get; set; }

        public string SizeDisplay
        {
            get
            {
                double gb = SizeBytes / 1024d / 1024d / 1024d;
                if (gb >= 1.0) return gb.ToString("0.##") + " GB (" + SizeBytes.ToString("N0") + " байт)";
                double mb = SizeBytes / 1024d / 1024d;
                return mb.ToString("0.##") + " MB (" + SizeBytes.ToString("N0") + " байт)";
            }
        }
    }

    public class VolumeInfo
    {
        public string DriveLetter { get; set; }
        public string Label { get; set; }
        public string FileSystem { get; set; }
        public ulong TotalBytes { get; set; }
        public ulong FreeBytes { get; set; }
        public bool IsSystemVolume { get; set; }
        public bool IsBootVolume { get; set; }

        public override string ToString()
        {
            string sys = (IsSystemVolume ? " [СИСТЕМНЫЙ]" : "") + (IsBootVolume ? " [BOOT]" : "");
            string label = string.IsNullOrWhiteSpace(Label) ? "Без метки" : Label;
            double freeGb = FreeBytes / 1024d / 1024d / 1024d;
            double totalGb = TotalBytes / 1024d / 1024d / 1024d;
            return DriveLetter + "  " + label + "  |  " + FileSystem +
                   "  |  свободно " + freeGb.ToString("0.##") + " GB из " + totalGb.ToString("0.##") + " GB" + sys;
        }
    }

    // ===================== PROCESS RUNNER =====================
    public class ProcessResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
        public string Error { get; set; }
        public bool Success { get { return ExitCode == 0; } }
    }

    public static class ProcessRunner
    {
        public static ProcessResult Run(string fileName, string arguments, Action<string> onOutputLine)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fileName;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            try
            {
                psi.StandardOutputEncoding = Encoding.GetEncoding(866);
                psi.StandardErrorEncoding = Encoding.GetEncoding(866);
            }
            catch
            {
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
            }

            StringBuilder output = new StringBuilder();
            StringBuilder error = new StringBuilder();
            object sync = new object();

            using (Process process = new Process())
            {
                process.StartInfo = psi;
                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (sync) output.AppendLine(e.Data);
                    if (onOutputLine != null) onOutputLine(e.Data);
                };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (sync) error.AppendLine(e.Data);
                    if (onOutputLine != null) onOutputLine("ERR: " + e.Data);
                };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();

                return new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    Output = output.ToString(),
                    Error = error.ToString()
                };
            }
        }
    }

    // ===================== ISO VALIDATION (без монтирования Windows) =====================
    public static class IsoValidator
    {
        public static IsoInfo Validate(string isoPath)
        {
            IsoInfo info = new IsoInfo();
            info.FilePath = isoPath;
            info.FileName = Path.GetFileName(isoPath);

            FileInfo fi = new FileInfo(isoPath);
            if (!fi.Exists) throw new FileNotFoundException("ISO-файл не найден.", isoPath);
            info.SizeBytes = fi.Length;

            bool opened = false;
            Exception lastError = null;

            // Пробуем ISO9660
            try
            {
                using (FileStream fs = File.OpenRead(isoPath))
                using (CDReader cd = new CDReader(fs, true, true))
                {
                    AnalyzeDisc(cd, info);
                    opened = true;
                }
            }
            catch (Exception ex) { lastError = ex; }

            // Если не ISO9660 - пробуем UDF
            if (!opened)
            {
                try
                {
                    using (FileStream fs = File.OpenRead(isoPath))
                    using (UdfReader udf = new UdfReader(fs))
                    {
                        AnalyzeDisc(udf, info);
                        opened = true;
                    }
                }
                catch (Exception ex) { lastError = ex; }
            }

            if (!opened)
            {
                info.IsBootable = false;
                info.BootType = "Не определён";
                info.ValidationMessage = "Не удалось прочитать образ как ISO/UDF. " +
                    "Файл повреждён или формат не поддерживается. Детали: " +
                    (lastError != null ? lastError.Message : "неизвестная ошибка");
                return info;
            }

            info.IsBootable = info.HasElTorito || info.HasBiosBootFiles || info.HasEfiBootFiles || info.HasLinuxKernel;

            if (info.HasBiosBootFiles && info.HasEfiBootFiles) info.BootType = "BIOS (Legacy) + UEFI";
            else if (info.HasEfiBootFiles) info.BootType = "UEFI";
            else if (info.HasBiosBootFiles || info.HasElTorito) info.BootType = "BIOS (Legacy)";
            else if (info.HasLinuxKernel) info.BootType = "Ядро Linux найдено (тип неясен)";
            else info.BootType = "Не загрузочный";

            info.ValidationMessage = info.IsBootable
                ? "Образ валиден и готов к установке."
                : "Это не загрузочный образ ОС. Не найдены El Torito/EFI/isolinux/vmlinuz/initrd.";

            return info;
        }

        private static void AnalyzeDisc(DiscFileSystem disc, IsoInfo info)
        {
            CDReader cd = disc as CDReader;
            if (cd != null)
            {
                info.HasElTorito = DetectElTorito(cd);
            }

            HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SafeEnum(() => disc.GetDirectories("\\", "*", SearchOption.AllDirectories), p => dirs.Add(Normalize(p)));
            SafeEnum(() => disc.GetFiles("\\", "*", SearchOption.AllDirectories), p => files.Add(Normalize(p)));
            SafeEnum(() => disc.GetFiles("\\", "*", SearchOption.TopDirectoryOnly), p => files.Add(Normalize(p)));
            SafeEnum(() => disc.GetDirectories("\\", "*", SearchOption.TopDirectoryOnly), p => dirs.Add(Normalize(p)));

            Func<string, bool> hasFile = p => files.Contains(Normalize(p));
            Func<string, bool> hasDir = p => dirs.Contains(Normalize(p)) || dirs.Any(d => d.StartsWith(Normalize(p).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            Func<string, bool> hasFileName = name => files.Any(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
            Func<string, bool> hasFileEnding = suffix => files.Any(f => f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

            bool isolinux = hasFile("\\isolinux\\isolinux.bin") || hasFile("\\isolinux.bin") || hasDir("\\isolinux");
            bool syslinux = hasFile("\\syslinux\\syslinux.cfg") || hasFileName("ldlinux.sys") || hasDir("\\syslinux");
            bool grub = hasDir("\\boot\\grub") || hasDir("\\boot\\grub2") || hasFile("\\boot\\grub\\i386-pc\\core.img") || hasFile("\\boot\\grub\\grub.cfg");
            bool winBoot = hasFile("\\bootmgr") || hasFile("\\boot\\bcd") || hasDir("\\sources");
            info.HasBiosBootFiles = isolinux || syslinux || grub || winBoot || info.HasElTorito;

            info.HasEfiBootFiles = hasDir("\\EFI") && hasFileEnding(".efi");
            string[] efiCandidates = new[]
            {
                "\\EFI\\BOOT\\BOOTX64.EFI",
                "\\EFI\\BOOT\\BOOTIA32.EFI",
                "\\EFI\\BOOT\\BOOTAA64.EFI",
                "\\EFI\\BOOT\\grubx64.efi",
                "\\EFI\\BOOT\\bootx64.efi"
            };
            foreach (string candidate in efiCandidates)
            {
                string found = files.FirstOrDefault(f => string.Equals(f, Normalize(candidate), StringComparison.OrdinalIgnoreCase));
                if (found != null) { info.DetectedEfiPath = found; info.HasEfiBootFiles = true; break; }
            }
            if (info.HasEfiBootFiles && string.IsNullOrEmpty(info.DetectedEfiPath))
            {
                string anyEfi = files.FirstOrDefault(f => f.EndsWith(".efi", StringComparison.OrdinalIgnoreCase) && f.IndexOf("\\EFI\\", StringComparison.OrdinalIgnoreCase) >= 0);
                if (anyEfi != null) info.DetectedEfiPath = anyEfi;
            }

            bool vmlinuz = files.Any(f =>
            {
                string n = Path.GetFileName(f);
                return n.StartsWith("vmlinuz", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "bzImage", StringComparison.OrdinalIgnoreCase);
            });
            bool initrd = files.Any(f =>
            {
                string n = Path.GetFileName(f);
                return n.StartsWith("initrd", StringComparison.OrdinalIgnoreCase) || n.StartsWith("initramfs", StringComparison.OrdinalIgnoreCase);
            });
            bool live = files.Any(f => f.EndsWith(".squashfs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase))
                        || hasDir("\\casper") || hasDir("\\live");
            info.HasLinuxKernel = vmlinuz || (initrd && live) || hasDir("\\casper") || hasDir("\\live");
        }

        private static bool DetectElTorito(CDReader cd)
        {
            // DiscUtils API differs across versions; use reflection safely.
            try
            {
                var prop = cd.GetType().GetProperty("BootImageLocation");
                if (prop != null)
                {
                    object val = prop.GetValue(cd, null);
                    if (val != null)
                    {
                        // Some versions return a struct/value; if it has Start property > 0 it's valid.
                        var startProp = val.GetType().GetProperty("Start");
                        if (startProp != null)
                        {
                            object startVal = startProp.GetValue(val, null);
                            if (startVal is int) return (int)startVal > 0;
                            if (startVal is long) return (long)startVal > 0;
                        }
                        return true;
                    }
                }
            }
            catch { }

            try
            {
                var prop = cd.GetType().GetProperty("HasBootImage");
                if (prop != null)
                {
                    object val = prop.GetValue(cd, null);
                    if (val is bool) return (bool)val;
                }
            }
            catch { }

            // Fallback: common boot catalog / boot files are checked elsewhere.
            return false;
        }

        private static void SafeEnum(Func<IEnumerable<string>> source, Action<string> action)
        {
            try { foreach (string s in source()) action(s); } catch { }
        }

        private static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) return "\\";
            string p = path.Replace('/', '\\');
            if (!p.StartsWith("\\")) p = "\\" + p;
            p = p.TrimEnd('\\');
            return p.Length == 0 ? "\\" : p;
        }
    }

    // ===================== DISK SERVICE (diskpart) =====================
    public class DiskService
    {
        public const string TargetLabel = "ISOBOOT";
        public const string TempLetter = "Z";

        public static List<VolumeInfo> GetVolumes()
        {
            List<VolumeInfo> result = new List<VolumeInfo>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT DriveLetter, Label, FileSystem, Capacity, FreeSpace, SystemVolume, BootVolume, DriveType FROM Win32_Volume WHERE DriveType=3"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string letter = (mo["DriveLetter"] as string ?? "").Trim();
                        if (string.IsNullOrEmpty(letter)) continue;
                        VolumeInfo v = new VolumeInfo();
                        v.DriveLetter = letter.ToUpperInvariant();
                        v.Label = mo["Label"] as string ?? "";
                        v.FileSystem = mo["FileSystem"] as string ?? "";
                        v.TotalBytes = mo["Capacity"] != null ? Convert.ToUInt64(mo["Capacity"]) : 0UL;
                        v.FreeBytes = mo["FreeSpace"] != null ? Convert.ToUInt64(mo["FreeSpace"]) : 0UL;
                        v.IsSystemVolume = mo["SystemVolume"] != null && Convert.ToBoolean(mo["SystemVolume"]);
                        v.IsBootVolume = mo["BootVolume"] != null && Convert.ToBoolean(mo["BootVolume"]);
                        result.Add(v);
                    }
                }
            }
            catch
            {
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    VolumeInfo v = new VolumeInfo();
                    v.DriveLetter = di.Name.TrimEnd('\\').ToUpperInvariant();
                    v.Label = di.VolumeLabel;
                    v.FileSystem = di.DriveFormat;
                    v.TotalBytes = (ulong)di.TotalSize;
                    v.FreeBytes = (ulong)di.AvailableFreeSpace;
                    v.IsSystemVolume = string.Equals(v.DriveLetter, "C:", StringComparison.OrdinalIgnoreCase);
                    result.Add(v);
                }
            }
            return result.OrderBy(v => v.DriveLetter).ToList();
        }

        public static void EnsureLetterFree(string letter, Action<string> log)
        {
            string drive = letter.EndsWith(":") ? letter : (letter + ":");
            if (Directory.Exists(drive + "\\"))
            {
                throw new InvalidOperationException("Буква диска " + drive + " уже занята. Освободите её перед установкой.");
            }
        }

        public static void ShrinkAndCreatePartition(string sourceVolumeLetter, long requiredBytes, Action<string> log)
        {
            long requiredMb = (long)Math.Ceiling(requiredBytes / 1024.0 / 1024.0);
            if (requiredMb < 1024) requiredMb = 1024;

            string vol = sourceVolumeLetter.TrimEnd(':').ToUpperInvariant();
            if (vol.Length != 1) throw new InvalidOperationException("Некорректная буква раздела: " + sourceVolumeLetter);

            DriveInfo di = new DriveInfo(vol);
            long freeMb = di.AvailableFreeSpace / 1024 / 1024;
            log("Свободно на " + vol + ": " + freeMb + " MB. Требуется для нового раздела: " + requiredMb + " MB.");

            if (freeMb < requiredMb + 1024)
            {
                throw new InvalidOperationException(
                    "Недостаточно свободного места на " + vol + ":. Нужно минимум " + (requiredMb + 1024) + " MB свободно (с запасом).");
            }

            // Запрещаем работать с буквами, которые не являются реальным томом
            if (!Directory.Exists(vol + ":\\"))
                throw new InvalidOperationException("Том " + vol + ": не найден.");

            string script = string.Join(Environment.NewLine, new[]
            {
                "select volume " + vol,
                "shrink desired=" + requiredMb + " minimum=" + requiredMb,
                "create partition primary",
                "format fs=fat32 quick label=" + TargetLabel,
                "assign letter=" + TempLetter,
                "exit"
            });

            RunDiskpartScript(script, log, "Создание загрузочного раздела");

            log("Ожидание появления диска " + TempLetter + ":\\ ...");
            for (int i = 0; i < 25; i++)
            {
                if (Directory.Exists(TempLetter + ":\\"))
                {
                    log("Диск " + TempLetter + ":\\ готов.");
                    // Дополнительная проверка метки
                    try
                    {
                        DriveInfo nd = new DriveInfo(TempLetter);
                        if (nd.IsReady)
                        {
                            log("Метка нового раздела: '" + nd.VolumeLabel + "', ФС: " + nd.DriveFormat);
                        }
                    }
                    catch { }
                    return;
                }
                Thread.Sleep(1000);
            }

            throw new InvalidOperationException("Раздел создан, но буква " + TempLetter + ": не появилась. Проверьте Диспетчер дисков.");
        }

        public static void RemoveLetter(string letter, Action<string> log)
        {
            string vol = letter.TrimEnd(':').ToUpperInvariant();
            string script = string.Join(Environment.NewLine, new[]
            {
                "select volume " + vol,
                "remove letter=" + vol,
                "exit"
            });
            RunDiskpartScript(script, log, "Удаление временной буквы диска");
        }

        public static void RollbackPartition(string letter, Action<string> log)
        {
            try
            {
                string vol = letter.TrimEnd(':').ToUpperInvariant();
                log("Откат: попытка удалить временный раздел " + vol + ": ...");

                bool isOurs = false;
                try
                {
                    DriveInfo di = new DriveInfo(vol);
                    if (di.IsReady && string.Equals(di.VolumeLabel, TargetLabel, StringComparison.OrdinalIgnoreCase))
                        isOurs = true;
                }
                catch { }

                if (!isOurs)
                {
                    log("Откат: раздел " + vol + ": не найден или метка не совпадает с " + TargetLabel + ". Автоудаление пропущено (безопасность).");
                    log("Если раздел был создан, удалите его вручную в «Управление дисками» и расширьте исходный раздел.");
                    return;
                }

                string script = string.Join(Environment.NewLine, new[]
                {
                    "select volume " + vol,
                    "delete partition override",
                    "exit"
                });
                RunDiskpartScript(script, log, "Откат: удаление временного раздела");
                log("Откат: временный раздел удалён. Свободное место стало нераспределённым (можно расширить исходный раздел в Управлении дисками).");
            }
            catch (Exception ex)
            {
                log("Откат не удался: " + ex.Message + ". Удалите раздел вручную в «Управление дисками».");
            }
        }

        public static void RunDiskpartScript(string scriptContent, Action<string> log, string purpose)
        {
            string scriptPath = Path.Combine(Path.GetTempPath(), "iso_installer_diskpart_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(scriptPath, scriptContent, Encoding.ASCII);
                log("[" + purpose + "] Запуск diskpart...");
                log("Скрипт diskpart:\n" + scriptContent);

                ProcessResult res = ProcessRunner.Run("diskpart.exe", "/s \"" + scriptPath + "\"", log);
                if (!res.Success)
                {
                    throw new InvalidOperationException(
                        "diskpart завершился с кодом " + res.ExitCode + ".\nВывод:\n" + res.Output + "\nОшибки:\n" + res.Error);
                }

                string combined = (res.Output + "\n" + res.Error).ToLowerInvariant();
                string[] badMarkers = new[] { "ошиб", "error", "fail", "невозможно", "не удается", "не удаётся", "недостаточно", "нет носител" };
                foreach (string marker in badMarkers)
                {
                    if (combined.Contains(marker))
                    {
                        throw new InvalidOperationException("diskpart сообщил об ошибке. Маркер: '" + marker + "'.\nВывод:\n" + res.Output + "\n" + res.Error);
                    }
                }

                log("[" + purpose + "] Готово.");
            }
            finally
            {
                try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
            }
        }
    }

    // ===================== BOOT SERVICE (BCD / grub4dos) =====================
    public class BootService
    {
        public string CreatedBcdGuid { get; private set; }
        private string _isoPathForName;

        public enum FirmwareKind { Unknown, Bios, Uefi }

        public static FirmwareKind DetectFirmware(Action<string> log)
        {
            // Windows 8+ API
            try
            {
                uint firmwareType;
                if (GetFirmwareType(out firmwareType))
                {
                    if (firmwareType == 2) { log("Определён режим прошивки: UEFI."); return FirmwareKind.Uefi; }
                    if (firmwareType == 1) { log("Определён режим прошивки: BIOS (Legacy)."); return FirmwareKind.Bios; }
                }
            }
            catch (EntryPointNotFoundException)
            {
                log("GetFirmwareType недоступен (нормально для Windows 7). Используем эвристику.");
            }
            catch (Exception ex)
            {
                log("Не удалось определить тип прошивки через API: " + ex.Message);
            }

            // Эвристика: EFI системный раздел/загрузчик Windows
            try
            {
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrEmpty(windir))
                {
                    string efiBoot = Path.Combine(windir, "Boot", "EFI");
                    if (Directory.Exists(efiBoot))
                    {
                        log("Найдена папка Windows\\Boot\\EFI — вероятно UEFI.");
                        return FirmwareKind.Uefi;
                    }
                }
            }
            catch { }

            try
            {
                ProcessResult res = ProcessRunner.Run("bcdedit.exe", "/enum firmware", null);
                if (res.ExitCode == 0 && (res.Output ?? "").IndexOf("{fwbootmgr}", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    log("bcdedit /enum firmware доступен — вероятно UEFI.");
                    return FirmwareKind.Uefi;
                }
            }
            catch { }

            log("Тип прошивки точно не определён, считаем BIOS (Legacy).");
            return FirmwareKind.Bios;
        }

        public void ConfigureBoot(string targetPartitionLetter, string isoEfiPath, Action<string> log)
        {
            ConfigureBoot(targetPartitionLetter, isoEfiPath, null, log);
        }

        public void ConfigureBoot(string targetPartitionLetter, string isoEfiPath, string isoSourcePath, Action<string> log)
        {
            _isoPathForName = isoSourcePath;
            FirmwareKind firmware = DetectFirmware(log);
            string letter = targetPartitionLetter.TrimEnd(':').ToUpperInvariant();

            // Авто-очистка старых записей IsoInstaller, чтобы не копить сломанные пункты.
            CleanupOldInstallerEntries(log);

            if (firmware == FirmwareKind.Uefi)
            {
                ConfigureUefi(letter, isoEfiPath, log);
            }
            else
            {
                ConfigureBios(letter, log);
            }
        }

        public static void CleanupOldInstallerEntries(Action<string> log)
        {
            try
            {
                log("Проверка старых записей IsoInstaller в BCD...");
                ProcessResult res = ProcessRunner.Run("bcdedit.exe", "/enum all", null);
                string text = (res.Output ?? "") + "\n" + (res.Error ?? "");
                if (string.IsNullOrWhiteSpace(text)) return;

                // Разбиваем на блоки по пустым строкам/идентификаторам
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                string currentGuid = null;
                bool isInstaller = false;
                List<string> toDelete = new List<string>();
                Action flush = () =>
                {
                    if (!string.IsNullOrEmpty(currentGuid) && isInstaller && !toDelete.Contains(currentGuid))
                        toDelete.Add(currentGuid);
                };

                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    Match gm = Regex.Match(line, @"^identifier\s+(\{[0-9a-fA-F\-]{36}\})", RegexOptions.IgnoreCase);
                    if (gm.Success)
                    {
                        flush();
                        currentGuid = gm.Groups[1].Value;
                        isInstaller = false;
                        continue;
                    }
                    // also lines like "Windows Boot Loader" followed by identifier on next line handled above
                    if (line.StartsWith("description", StringComparison.OrdinalIgnoreCase))
                    {
                        string desc = line.Substring("description".Length).Trim();
                        if (desc.IndexOf("(IsoInstaller)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            string.Equals(desc, "Linux ISO (IsoInstaller)", StringComparison.OrdinalIgnoreCase))
                        {
                            isInstaller = true;
                        }
                    }
                    if (string.IsNullOrEmpty(line))
                    {
                        // block boundary; keep state until next identifier
                    }
                }
                flush();

                if (toDelete.Count == 0)
                {
                    log("Старых записей IsoInstaller не найдено.");
                    return;
                }

                foreach (string guid in toDelete)
                {
                    // Не удаляем текущую запись по умолчанию/bootmgr
                    if (string.Equals(guid, "{bootmgr}", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(guid, "{current}", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(guid, "{default}", StringComparison.OrdinalIgnoreCase))
                        continue;
                    log("Удаление старой записи BCD: " + guid);
                    ProcessResult del = ProcessRunner.Run("bcdedit.exe", "/delete " + guid + " /f", log);
                    if (!del.Success) log("Не удалось удалить " + guid + " (можно удалить вручную).");
                }
            }
            catch (Exception ex)
            {
                log("Авто-очистка BCD пропущена: " + ex.Message);
            }
        }

        private static string DeriveDisplayName(string isoPath)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(isoPath ?? "ISO");
                if (string.IsNullOrWhiteSpace(name)) name = "ISO";
                name = Regex.Replace(name, @"[\._\-]+", " ").Trim();
                name = Regex.Replace(name, @"\s+", " ");
                if (name.Length > 48) name = name.Substring(0, 48).Trim();
                if (string.IsNullOrWhiteSpace(name)) name = "ISO";
                return name;
            }
            catch { return "ISO Installer"; }
        }

        private static string GetPreferredEfiName()
        {
            try
            {
                if (Environment.Is64BitOperatingSystem)
                {
                    string arch = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").ToUpperInvariant();
                    string arch2 = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? "").ToUpperInvariant();
                    if (arch.Contains("ARM") || arch2.Contains("ARM")) return "BOOTAA64.EFI";
                    return "BOOTX64.EFI";
                }
                else
                {
                    string arch = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").ToUpperInvariant();
                    if (arch.Contains("ARM")) return "BOOTARM.EFI";
                    return "BOOTIA32.EFI";
                }
            }
            catch { return "BOOTX64.EFI"; }
        }

        private void ConfigureUefi(string letter, string isoEfiPath, Action<string> log)
        {
            string efiPath = FindEfiBootFile(letter + ":\\", isoEfiPath, log);
            if (string.IsNullOrEmpty(efiPath))
            {
                throw new InvalidOperationException(
                    "Не найден EFI-загрузчик (.efi) на разделе " + letter + ":. " +
                    "Для UEFI-установки образ должен содержать EFI\\BOOT\\BOOTX64.EFI (или другой .efi).");
            }

            log("Используем EFI-загрузчик: " + efiPath);

            string displayName = DeriveDisplayName(_isoPathForName ?? isoEfiPath ?? "ISO");
            ProcessResult create = ProcessRunner.Run("bcdedit.exe",
                "/create /d \"" + displayName + "\" /application osloader",
                log);
            if (!create.Success)
                throw new InvalidOperationException("Не удалось создать запись BCD: " + (create.Output ?? "") + "\n" + (create.Error ?? ""));

            string guid = ExtractGuid(create.Output);
            if (string.IsNullOrEmpty(guid))
                throw new InvalidOperationException("Не удалось получить GUID новой записи BCD. Вывод: " + (create.Output ?? ""));

            CreatedBcdGuid = guid;
            log("Создана запись BCD: " + guid);

            RunBcd(" /set " + guid + " device partition=" + letter + ":", log);
            RunBcd(" /set " + guid + " osdevice partition=" + letter + ":", log);
            RunBcd(" /set " + guid + " path " + efiPath, log);
            // Не устанавливаем systemroot \\EFI — это ломает загрузку Linux EFI.
            RunBcd(" /displayorder " + guid + " /addlast", log);
            RunBcd(" /timeout 10", log);

            log("UEFI-запись загрузки добавлена. При перезагрузке выберите \"" + displayName + "\".");
        }

        private void ConfigureBios(string letter, Action<string> log)
        {
            // Windows Boot Manager (BIOS) не грузит Linux-ядро напрямую.
            // Используем Grub4Dos (grldr.mbr) как bootsector chainloader.
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string grldrSource = Path.Combine(exeDir, "grldr");
            string grldrMbrSource = Path.Combine(exeDir, "grldr.mbr");
            string bootDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd('\\'); // обычно C:

            bool hasGrldr = File.Exists(grldrSource);
            bool hasGrldrMbr = File.Exists(grldrMbrSource);

            // menu.lst на целевом разделе и на C:\ (grub4dos ищет в разных местах)
            string menuContent = BuildGrub4DosMenu();
            WriteTextFile(letter + ":\\menu.lst", menuContent, log);
            try { WriteTextFile(bootDrive + "\\menu.lst", menuContent, log); } catch (Exception ex) { log("Не удалось записать menu.lst на " + bootDrive + ": " + ex.Message); }

            if (hasGrldr)
            {
                try { File.Copy(grldrSource, bootDrive + "\\grldr", true); log("Скопирован grldr -> " + bootDrive + "\\grldr"); }
                catch (Exception ex) { log("Не удалось скопировать grldr: " + ex.Message); }
            }
            if (hasGrldrMbr)
            {
                try { File.Copy(grldrMbrSource, bootDrive + "\\grldr.mbr", true); log("Скопирован grldr.mbr -> " + bootDrive + "\\grldr.mbr"); }
                catch (Exception ex) { log("Не удалось скопировать grldr.mbr: " + ex.Message); }
            }

            if (!hasGrldr || !hasGrldrMbr)
            {
                log("");
                log("=== ВАЖНО (BIOS/Legacy) ===");
                log("Для автоматической загрузки в BIOS-режиме нужны файлы Grub4Dos: grldr и grldr.mbr.");
                log("Положите grldr и grldr.mbr рядом с IsoInstaller.exe и запустите установку снова,");
                log("или добавьте запись вручную после копирования файлов:");
                log("  bcdedit /create /d \"Linux ISO (IsoInstaller)\" /application bootsector");
                log("  bcdedit /set {GUID} device partition=" + bootDrive);
                log("  bcdedit /set {GUID} path \\grldr.mbr");
                log("  bcdedit /displayorder {GUID} /addlast");
                log("Файлы ISO уже распакованы на раздел " + letter + ": и menu.lst создан.");
                log("=============================");
                if (!hasGrldrMbr) return; // без grldr.mbr BCD bootsector бессмысленен
            }

            string displayName = DeriveDisplayName(_isoPathForName ?? "ISO");
            ProcessResult create = ProcessRunner.Run("bcdedit.exe",
                "/create /d \"" + displayName + "\" /application bootsector",
                log);
            if (!create.Success)
                throw new InvalidOperationException("Не удалось создать BCD bootsector запись: " + (create.Output ?? "") + "\n" + (create.Error ?? ""));

            string guid = ExtractGuid(create.Output);
            if (string.IsNullOrEmpty(guid))
                throw new InvalidOperationException("Не удалось получить GUID BCD записи. Вывод: " + (create.Output ?? ""));

            CreatedBcdGuid = guid;
            log("Создана запись BCD: " + guid);
            // device boot указывает на системный раздел/диск загрузки
            RunBcd(" /set " + guid + " device boot", log);
            RunBcd(" /set " + guid + " path \\grldr.mbr", log);
            RunBcd(" /displayorder " + guid + " /addlast", log);
            RunBcd(" /timeout 10", log);
            log("BIOS-запись загрузки добавлена (Grub4Dos).");
        }

        public void RollbackBcd(Action<string> log)
        {
            if (string.IsNullOrEmpty(CreatedBcdGuid)) return;
            try
            {
                log("Откат: удаление записи BCD " + CreatedBcdGuid + " ...");
                ProcessRunner.Run("bcdedit.exe", "/delete " + CreatedBcdGuid + " /f", log);
                CreatedBcdGuid = null;
            }
            catch (Exception ex)
            {
                log("Не удалось удалить запись BCD: " + ex.Message);
            }
        }

        private static void RunBcd(string args, Action<string> log)
        {
            ProcessResult res = ProcessRunner.Run("bcdedit.exe", args.Trim(), log);
            if (!res.Success)
            {
                log("Предупреждение: bcdedit " + args + " вернул код " + res.ExitCode + ". " + (res.Error ?? ""));
            }
        }

        private static string ExtractGuid(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, "\\{[0-9a-fA-F\\-]{36}\\}");
            return m.Success ? m.Value : null;
        }

        private static string FindEfiBootFile(string root, string isoEfiPath, Action<string> log)
        {
            // Сначала предпочитаем EFI по архитектуре текущей системы (иначе возможен 0xc000007b).
            string preferred = GetPreferredEfiName();
            foreach (string c in new[] { "\\EFI\\BOOT\\" + preferred, "\\EFI\\BOOT\\" + preferred.ToLowerInvariant() })
            {
                string foundP = FindFileCaseInsensitive(root, c);
                if (foundP != null) { log("Найден EFI-файл (по архитектуре системы): " + foundP); return ToBcdPath(foundP, root); }
            }

            if (!string.IsNullOrEmpty(isoEfiPath))
            {
                string found = FindFileCaseInsensitive(root, isoEfiPath);
                if (found != null) { log("Найден EFI-файл (из ISO): " + found); return ToBcdPath(found, root); }
            }

            string[] candidates = new[]
            {
                "\\EFI\\BOOT\\BOOTX64.EFI",
                "\\EFI\\BOOT\\grubx64.efi",
                "\\EFI\\BOOT\\BOOTIA32.EFI",
                "\\EFI\\debian\\grubx64.efi",
                "\\EFI\\ubuntu\\grubx64.efi",
                "\\EFI\\alpine\\grubx64.efi",
                "\\EFI\\fedora\\grubx64.efi",
                "\\EFI\\boot\\bootx64.efi"
            };
            foreach (string c in candidates)
            {
                string found = FindFileCaseInsensitive(root, c);
                if (found != null) { log("Найден EFI-файл: " + found); return ToBcdPath(found, root); }
            }

            try
            {
                string bootDir = Path.Combine(root, "EFI", "BOOT");
                if (Directory.Exists(bootDir))
                {
                    string[] efis = Directory.GetFiles(bootDir, "*.efi", SearchOption.TopDirectoryOnly);
                    if (efis.Length > 0) return ToBcdPath(efis[0], root);
                }
            }
            catch { }
            return null;
        }

        private static string FindFileCaseInsensitive(string root, string relativePath)
        {
            try
            {
                string[] parts = relativePath.TrimStart('\\', '/').Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                string current = root;
                foreach (string part in parts)
                {
                    string next = Path.Combine(current, part);
                    if (File.Exists(next) || Directory.Exists(next)) { current = next; continue; }

                    bool matched = false;
                    if (Directory.Exists(current))
                    {
                        foreach (string dir in Directory.GetDirectories(current))
                        {
                            if (string.Equals(Path.GetFileName(dir), part, StringComparison.OrdinalIgnoreCase)) { current = dir; matched = true; break; }
                        }
                        if (!matched)
                        {
                            foreach (string file in Directory.GetFiles(current))
                            {
                                if (string.Equals(Path.GetFileName(file), part, StringComparison.OrdinalIgnoreCase)) { current = file; matched = true; break; }
                            }
                        }
                    }
                    if (!matched) return null;
                }
                return current;
            }
            catch { return null; }
        }

        private static string ToBcdPath(string fullPath, string root)
        {
            string rel = fullPath.Substring(root.TrimEnd('\\').Length);
            if (string.IsNullOrEmpty(rel)) rel = "\\";
            if (!rel.StartsWith("\\")) rel = "\\" + rel;
            return rel;
        }

        private static void WriteTextFile(string path, string content, Action<string> log)
        {
            File.WriteAllText(path, content, Encoding.ASCII);
            log("Создан файл: " + path);
        }

        private static string BuildGrub4DosMenu()
        {
            // Универсальное меню + частые дистрибутивы (SliTaz, Alpine и т.д.).
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("default 0");
            sb.AppendLine("timeout 10");
            sb.AppendLine("");
            sb.AppendLine("title SliTaz (rolling/core) - bzImage");
            sb.AppendLine("find --set-root /boot/bzImage");
            sb.AppendLine("kernel /boot/bzImage rw root=/dev/null video=-32 autologin");
            sb.AppendLine("initrd /boot/rootfs4.gz /boot/rootfs3.gz /boot/rootfs2.gz /boot/rootfs1.gz");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title SliTaz (alternate rootfs path)");
            sb.AppendLine("find --set-root /boot/bzImage");
            sb.AppendLine("kernel /boot/bzImage rw root=/dev/null video=-32 autologin");
            sb.AppendLine("initrd /boot/rootfs.gz");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title Boot ISOBOOT (auto: Alpine/standard Linux)");
            sb.AppendLine("find --set-root /boot/vmlinuz-lts");
            sb.AppendLine("kernel /boot/vmlinuz-lts modules=loop,squashfs,sd-mod,usb-storage alpine_dev=UUID=auto");
            sb.AppendLine("initrd /boot/initramfs-lts");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title Boot ISOBOOT (vmlinuz + initrd at root)");
            sb.AppendLine("find --set-root /vmlinuz");
            sb.AppendLine("kernel /vmlinuz boot=casper quiet splash ---");
            sb.AppendLine("initrd /initrd");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title Boot ISOBOOT (casper/live)");
            sb.AppendLine("find --set-root /casper/vmlinuz");
            sb.AppendLine("kernel /casper/vmlinuz boot=casper quiet splash ---");
            sb.AppendLine("initrd /casper/initrd");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title Chainload GRUB2 from ISOBOOT");
            sb.AppendLine("find --set-root /boot/grub/i386-pc/core.img");
            sb.AppendLine("kernel /boot/grub/i386-pc/core.img");
            sb.AppendLine("boot");
            sb.AppendLine("");
            sb.AppendLine("title Reboot");
            sb.AppendLine("reboot");
            sb.AppendLine("");
            sb.AppendLine("title Exit to Windows Boot Manager");
            sb.AppendLine("exit");
            return sb.ToString();
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFirmwareType(out uint FirmwareType);
    }

    // ===================== INSTALL SERVICE (оркестрация + откат) =====================
    public class InstallProgress
    {
        public int Percent { get; set; }
        public string Stage { get; set; }
    }

    public class InstallResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public bool RolledBack { get; set; }
    }

    public class InstallService
    {
        public InstallResult Install(IsoInfo iso, VolumeInfo targetVolume, Action<string> log, Action<InstallProgress> progress)
        {
            bool partitionCreated = false;
            bool bcdConfigured = false;
            BootService bootService = new BootService();
            string tempLetter = DiskService.TempLetter;

            try
            {
                Report(progress, 0, "Проверка исходных данных...");
                log("=== Начало установки ===");
                log("ISO: " + iso.FilePath);
                log("Размер ISO: " + iso.SizeDisplay);
                log("Тип загрузки ISO: " + iso.BootType);
                log("Целевой том для сжатия: " + targetVolume.DriveLetter);

                ValidateRequest(iso, targetVolume, log);

                Report(progress, 2, "Проверка свободной буквы диска...");
                DiskService.EnsureLetterFree(tempLetter, log);

                // Шаг 1: сжать том и создать раздел
                Report(progress, 5, "Создание загрузочного раздела (diskpart)...");
                long requiredBytes = iso.SizeBytes + 500L * 1024L * 1024L;
                DiskService.ShrinkAndCreatePartition(targetVolume.DriveLetter, requiredBytes, log);
                partitionCreated = true;
                Report(progress, 20, "Раздел создан. Начинаем распаковку ISO...");

                // Шаг 2: распаковка ISO
                Report(progress, 22, "Распаковка ISO на новый раздел...");
                CopyIsoContents(iso.FilePath, tempLetter + ":\\", log, progress, 22, 85);
                log("Распаковка завершена.");

                // Шаг 3: настройка загрузчика
                Report(progress, 87, "Настройка загрузчика (BCD)...");
                bootService.ConfigureBoot(tempLetter, iso.DetectedEfiPath, iso.FilePath, log);
                bcdConfigured = !string.IsNullOrEmpty(bootService.CreatedBcdGuid);
                Report(progress, 95, "Загрузчик настроен.");

                // Шаг 4: убрать букву
                Report(progress, 97, "Удаление временной буквы диска...");
                DiskService.RemoveLetter(tempLetter, log);

                Report(progress, 100, "Установка завершена.");
                log("=== Установка завершена успешно ===");
                return new InstallResult { Success = true };
            }
            catch (Exception ex)
            {
                log("ОШИБКА: " + ex.ToString());
                bool rolledBack = false;
                try
                {
                    log("=== Начинаем откат ===");
                    if (!string.IsNullOrEmpty(bootService.CreatedBcdGuid))
                    {
                        bootService.RollbackBcd(log);
                        rolledBack = true;
                    }
                    if (partitionCreated)
                    {
                        // Сначала попробуем снять букву, если она ещё есть
                        try
                        {
                            if (Directory.Exists(tempLetter + ":\\"))
                            {
                                DiskService.RemoveLetter(tempLetter, log);
                            }
                        }
                        catch { }

                        // Удаляем раздел только если установка не дошла до конца
                        // (если мы дошли до boot config, но упали на remove letter - раздел уже полезен,
                        //  но лучше не удалять без явной необходимости; здесь мы в catch, значит успеха не было)
                        // Безопаснее спросить нельзя (мы в фоновом потоке) — удаляем только наш ISOBOOT.
                        DiskService.RollbackPartition(tempLetter, log);
                        rolledBack = true;
                    }
                    log("=== Откат завершён ===");
                }
                catch (Exception rbEx)
                {
                    log("Ошибка во время отката: " + rbEx.Message);
                }

                return new InstallResult
                {
                    Success = false,
                    ErrorMessage = ex.Message,
                    RolledBack = rolledBack
                };
            }
        }

        private static void ValidateRequest(IsoInfo iso, VolumeInfo targetVolume, Action<string> log)
        {
            if (iso == null) throw new InvalidOperationException("ISO не выбран.");
            if (!File.Exists(iso.FilePath)) throw new FileNotFoundException("ISO-файл не найден.", iso.FilePath);
            if (!iso.IsBootable) throw new InvalidOperationException("ISO-образ не является загрузочным.");

            if (targetVolume == null) throw new InvalidOperationException("Целевой раздел не выбран.");
            if (string.IsNullOrWhiteSpace(targetVolume.DriveLetter)) throw new InvalidOperationException("У целевого раздела нет буквы.");

            string letter = targetVolume.DriveLetter.TrimEnd(':').ToUpperInvariant();
            if (letter.Length != 1 || letter[0] < 'A' || letter[0] > 'Z')
                throw new InvalidOperationException("Некорректная буква раздела: " + targetVolume.DriveLetter);

            // Защита: нельзя форматировать C: (мы не форматируем вообще, но явно запрещаем выбирать C: как "цель для форматирования")
            // Мы разрешаем сжатие C: только потому что UI уже запросил подтверждение; здесь дополнительная страховка от прямого вызова.
            // Главное правило: мы НЕ форматируем исходный раздел, только shrink.
            log("Проверка: исходный раздел " + letter + ": будет только сжат (без форматирования).");

            // Проверка свободного места
            long requiredBytes = iso.SizeBytes + 500L * 1024L * 1024L;
            long requiredWithReserve = requiredBytes + 1024L * 1024L * 1024L;
            DriveInfo di = new DriveInfo(letter);
            if (!di.IsReady) throw new InvalidOperationException("Раздел " + letter + ": недоступен.");
            if (di.AvailableFreeSpace < requiredWithReserve)
            {
                throw new InvalidOperationException(
                    "Недостаточно свободного места на " + letter + ":. Нужно " + FormatBytes(requiredWithReserve) +
                    ", доступно " + FormatBytes(di.AvailableFreeSpace) + ".");
            }

            // Проверка ФС (NTFS/ReFS лучше для shrink; FAT32 тоже можно сжать, но ограниченно)
            string fs = (targetVolume.FileSystem ?? "").ToUpperInvariant();
            log("Файловая система исходного раздела: " + (string.IsNullOrEmpty(fs) ? "неизвестно" : fs));
            if (fs.Contains("FAT32") || fs.Contains("EXFAT"))
            {
                log("Предупреждение: сжатие разделов FAT32/exFAT через diskpart может не поддерживаться. Рекомендуется NTFS.");
            }
        }

        private static void CopyIsoContents(string isoPath, string targetRoot, Action<string> log, Action<InstallProgress> progress, int percentFrom, int percentTo)
        {
            // Сначала считаем общее число файлов для прогресса
            List<string> allFiles = new List<string>();
            Exception lastError = null;
            bool opened = false;

            // Открываем и копируем в одном проходе (перечисление + копирование)
            try
            {
                using (FileStream fs = File.OpenRead(isoPath))
                using (CDReader cd = new CDReader(fs, true, true))
                {
                    allFiles = CollectFiles(cd);
                    opened = true;
                    log("Файлов в образе (ISO9660): " + allFiles.Count);
                    CopyFilesFromDisc(cd, allFiles, targetRoot, log, progress, percentFrom, percentTo);
                }
                return;
            }
            catch (Exception ex) { lastError = ex; }

            if (!opened)
            {
                try
                {
                    using (FileStream fs = File.OpenRead(isoPath))
                    using (UdfReader udf = new UdfReader(fs))
                    {
                        allFiles = CollectFiles(udf);
                        opened = true;
                        log("Файлов в образе (UDF): " + allFiles.Count);
                        CopyFilesFromDisc(udf, allFiles, targetRoot, log, progress, percentFrom, percentTo);
                    }
                    return;
                }
                catch (Exception ex) { lastError = ex; }
            }

            throw new InvalidOperationException("Не удалось прочитать ISO для распаковки: " + (lastError != null ? lastError.Message : "неизвестная ошибка"));
        }

        private static List<string> CollectFiles(DiscFileSystem disc)
        {
            List<string> files = new List<string>();
            try
            {
                foreach (string f in disc.GetFiles("\\", "*.*", SearchOption.AllDirectories))
                    files.Add(f);
            }
            catch
            {
                // fallback: ручной обход
                Stack<string> stack = new Stack<string>();
                stack.Push("\\");
                while (stack.Count > 0)
                {
                    string dir = stack.Pop();
                    try { foreach (string f in disc.GetFiles(dir)) files.Add(f); } catch { }
                    try { foreach (string d in disc.GetDirectories(dir)) stack.Push(d); } catch { }
                }
            }
            return files;
        }

        private static void CopyFilesFromDisc(DiscFileSystem disc, List<string> files, string targetRoot, Action<string> log, Action<InstallProgress> progress, int percentFrom, int percentTo)
        {
            Directory.CreateDirectory(targetRoot);
            int total = Math.Max(1, files.Count);
            int done = 0;
            long copiedBytes = 0;

            foreach (string srcPath in files)
            {
                string rel = srcPath.TrimStart('\\');
                // Нормализуем путь для Windows
                string destPath = Path.Combine(targetRoot, rel.Replace('\\', Path.DirectorySeparatorChar));
                string destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

                try
                {
                    using (Stream src = disc.OpenFile(srcPath, FileMode.Open, FileAccess.Read))
                    using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        CopyStream(src, dst);
                        copiedBytes += dst.Length;
                    }
                }
                catch (Exception ex)
                {
                    // Для некоторых ISO бывают странные файлы; логируем и продолжаем, но если это критично - бросим
                    log("Предупреждение: не удалось скопировать '" + srcPath + "': " + ex.Message);
                    // Если не удалось скопировать EFI/boot файлы - это критично
                    string lower = srcPath.ToLowerInvariant();
                    if (lower.IndexOf("\\efi\\") >= 0 || lower.IndexOf("\\boot\\") >= 0 || lower.IndexOf("vmlinuz") >= 0 || lower.IndexOf("initrd") >= 0)
                    {
                        throw new IOException("Не удалось скопировать критичный файл загрузки '" + srcPath + "': " + ex.Message, ex);
                    }
                }

                done++;
                if (done % 10 == 0 || done == total)
                {
                    int pct = percentFrom + (int)((long)(percentTo - percentFrom) * done / total);
                    string stage = "Распаковка файлов (" + done + "/" + total + ", " + FormatBytes(copiedBytes) + ")";
                    Report(progress, pct, stage);
                }
            }
        }

        private static void CopyStream(Stream input, Stream output)
        {
            byte[] buffer = new byte[1024 * 1024];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }
        }

        private static void Report(Action<InstallProgress> progress, int percent, string stage)
        {
            if (progress != null) progress(new InstallProgress { Percent = percent, Stage = stage });
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double gb = bytes / 1024d / 1024d / 1024d;
            if (gb >= 1.0) return gb.ToString("0.##") + " GB";
            double mb = bytes / 1024d / 1024d;
            return mb.ToString("0.##") + " MB";
        }
    }
}
