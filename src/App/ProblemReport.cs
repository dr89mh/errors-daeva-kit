using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using CubeRadar.Cli;
using CubeRadar.Core.Protocol;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Protocol;

namespace DaevaKit;

/// <summary>
/// "Report a problem": a short note from the user plus what helps to find the cause (versions, which modules are on,
/// the capture state, the error logs of the modules), sent to the guild's admin as a share (<see cref="KitShare"/>).
/// The user gets a code to tell the admin. No recordings, no player names; the Windows user name is removed.
/// </summary>
internal static class ProblemReport
{
    private const int LogBytes = 200 * 1024;

    public static void Show(KitApp kit, IWin32Window? owner)
    {
        using var f = new ReportForm();
        if (f.ShowDialog(owner) != DialogResult.OK) return;
        var files = Collect(kit, f.Note);
        _ = SendAsync(kit, files);
    }

    private static async Task SendAsync(KitApp kit, List<(string, byte[])> files)
    {
        kit.Notify(KitText.AppName, "Sending the problem report …", ToolTipIcon.None);
        var result = await Task.Run(() => KitShare.SendAsync("report", files));
        if (result.Code is { } code)
        {
            try
            {
                Clipboard.SetText(code);
            }
            catch (ExternalException) { }
            kit.Notify("Problem report sent", $"Your code: {code} (copied). Tell it to the guild's admin, e.g. in Discord.");
        }
        else kit.Notify("Problem report not sent", result.Error ?? "", ToolTipIcon.Warning);
    }

    /// <summary>The files of a report: report.txt and the end of every module's error log.</summary>
    public static List<(string, byte[])> Collect(KitApp kit, string note)
    {
        var text = new StringBuilder();
        text.AppendLine($"{KitText.AppName} {Program.Version} – problem report");
        text.AppendLine($"Time (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine($"Windows: {Environment.OSVersion.VersionString}, {(Environment.Is64BitOperatingSystem ? "64" : "32")}-bit, .NET {Environment.Version}");
        text.AppendLine($"Admin rights: {(Elevation.IsElevated ? "yes" : "no")}");
        text.AppendLine($"Capture: {kit.CaptureStatus} · game connected: {(kit.Connected ? "yes" : "no")} · ping: " +
                        (double.IsNaN(kit.PingMs) ? "unknown" : $"{kit.PingMs:0} ms"));
        text.AppendLine($"Opcode table: {Op.Version} ({Op.Source}) · frames known: " +
                        (double.IsNaN(kit.KnownShare) ? "–" : $"{kit.KnownShare:P0}") + (kit.OpcodesOutdated ? " · OUTDATED" : ""));
        text.AppendLine("Modules:");
        foreach (var line in kit.ModuleLines()) text.AppendLine("  " + line);
        text.AppendLine();
        text.AppendLine("What went wrong:");
        text.AppendLine(note.Length > 0 ? note : "(nothing written)");
        var files = new List<(string, byte[])> { ("report.txt", Encoding.UTF8.GetBytes(KitShare.Scrub(text.ToString()))) };

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void Log(string name, string path)
        {
            var tail = KitShare.Tail(path, LogBytes);
            if (tail.Length > 0) files.Add((name, Encoding.UTF8.GetBytes(tail)));
        }
        Log("errors-kit.log", KitPaths.ErrorLog);
        Log("errors-meter.log", Path.Combine(appData, "DpsMeter", "errors.log"));
        Log("errors-announcer.log", Path.Combine(appData, "RaidAnsager", "errors.log"));
        var radar = Path.Combine(local, "CubeRadar");
        if (Directory.Exists(radar))
            foreach (var log in Directory.EnumerateFiles(radar, "*.log", SearchOption.TopDirectoryOnly)
                         .Concat(Directory.Exists(Path.Combine(radar, "logs")) ? Directory.EnumerateFiles(Path.Combine(radar, "logs"), "*.log") : [])
                         .OrderByDescending(File.GetLastWriteTimeUtc).Take(3))
                Log("radar-" + Path.GetFileName(log), log);
        return files;
    }

    /// <summary>The dialog as a PNG (development; nothing is sent).</summary>
    public static int Preview(string png)
    {
        using var f = new ReportForm { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, 0) };
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
        return 0;
    }

    /// <summary>The dialog: what went wrong, and what is sent along.</summary>
    private sealed class ReportForm : Form
    {
        private readonly TextBox _note;

        public string Note => _note.Text.Trim();

        public ReportForm()
        {
            Text = "Report a problem – " + KitText.AppName;
            Icon = KitApp.AppIcon(32);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(D(460), D(300));
            var ask = new Label
            {
                Text = "What went wrong? (optional: what you did, what you expected, what happened)",
                Location = new Point(D(14), D(12)), Size = new Size(D(432), D(40)), UseMnemonic = false,
            };
            _note = new TextBox
            {
                Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Location = new Point(D(14), D(54)),
                Size = new Size(D(432), D(96)), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            };
            var what = new Label
            {
                Text = "Sent along to the guild's admin: the kit version, the Windows version, which modules are on, the " +
                       "capture state and the error logs of the modules. Your Windows user name and PC name are removed. " +
                       "No recordings and no player names. You get a code to tell the admin.",
                Location = new Point(D(14), D(160)), Size = new Size(D(432), D(80)), ForeColor = Theme.Dim, UseMnemonic = false,
            };
            var send = Button("Send", DialogResult.OK);
            var cancel = Button("Cancel", DialogResult.Cancel);
            send.Location = new Point(D(270), D(252));
            cancel.Location = new Point(D(364), D(252));
            Controls.AddRange([ask, _note, what, send, cancel]);
            AcceptButton = null; // Enter makes a new line in the note
            CancelButton = cancel;
        }

        private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

        private Button Button(string text, DialogResult result)
        {
            var b = new Button
            {
                Text = text, DialogResult = result, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
                Size = new Size(D(82), D(30)), Cursor = Cursors.Hand, UseMnemonic = false,
            };
            b.FlatAppearance.BorderColor = Theme.Line;
            b.FlatAppearance.MouseOverBackColor = Theme.Hover;
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var on = 1;
            _ = DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
