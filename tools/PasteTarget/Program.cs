using System.Runtime.InteropServices;

namespace PasteTarget;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new PasteForm(args.Contains("--dark", StringComparer.OrdinalIgnoreCase)));
    }
}

internal sealed class PasteForm : Form
{
    private const int AsfwAny = -1;
    private readonly TextBox _editor;
    private readonly string _logPath;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    public PasteForm(bool dark)
    {
        _logPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".tmp", "paste-target.log"));
        var background = dark ? Color.FromArgb(22, 27, 38) : Color.White;
        Text = "EchoClip Paste Target";
        Width = 620;
        Height = 300;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = background;

        _editor = new TextBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            AcceptsTab = true,
            Font = new Font("Consolas", 12),
            BorderStyle = BorderStyle.None,
            Margin = new Padding(12),
            BackColor = background,
            ForeColor = dark ? Color.Gainsboro : Color.Black,
        };
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = background };
        host.Controls.Add(_editor);
        Controls.Add(host);

        _editor.TextChanged += (_, _) =>
        {
            Text = $"EchoClip Paste Target [{_editor.TextLength}]";
            Log($"text-changed length={_editor.TextLength} text={_editor.Text.Replace("\r", "\\r").Replace("\n", "\\n")}");
        };
        Shown += (_, _) =>
        {
            BringToFront();
            Activate();
            _editor.Focus();
            var allowed = AllowSetForegroundWindow(AsfwAny);
            Log($"shown allow={allowed}");
        };
        Activated += (_, _) =>
        {
            AllowSetForegroundWindow(AsfwAny);
            _editor.Focus();
        };
    }

    private void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            File.AppendAllText(_logPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Test helper only.
        }
    }
}
