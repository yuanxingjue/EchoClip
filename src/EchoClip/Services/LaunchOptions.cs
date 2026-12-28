namespace EchoClip.Services;

internal sealed record LaunchOptions(
    string DataRoot,
    string? ExplicitDataDirectory,
    bool DisableAutostart,
    bool DevCapture)
{
    public static LaunchOptions Parse(string[] args)
    {
        string? explicitDataDirectory = null;
        var disableAutostart = false;
        var devCapture = string.Equals(
            Environment.GetEnvironmentVariable("ECHOCLIP_DEV_CAPTURE"),
            "1",
            StringComparison.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, "--data-dir", StringComparison.OrdinalIgnoreCase) &&
                index + 1 < args.Length)
            {
                explicitDataDirectory = Path.GetFullPath(args[++index]);
            }
            else if (argument.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                explicitDataDirectory = Path.GetFullPath(argument["--data-dir=".Length..]);
            }
            else if (string.Equals(argument, "--no-autostart", StringComparison.OrdinalIgnoreCase))
            {
                disableAutostart = true;
            }
            else if (string.Equals(argument, "--dev-capture", StringComparison.OrdinalIgnoreCase))
            {
                // Development-only: allow the CUA screenshot enumerator to see the tool window.
                devCapture = true;
            }
        }

        var envDirectory = Environment.GetEnvironmentVariable("ECHOCLIP_DATA_DIR");
        var root = explicitDataDirectory
            ?? (!string.IsNullOrWhiteSpace(envDirectory) ? Path.GetFullPath(envDirectory) : null)
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EchoClip");
        return new LaunchOptions(
            root,
            explicitDataDirectory ?? (!string.IsNullOrWhiteSpace(envDirectory) ? root : null),
            disableAutostart,
            devCapture);
    }
}
