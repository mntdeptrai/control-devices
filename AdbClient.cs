using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MirrorDevices;

public readonly record struct ScreenSize(int Width, int Height);

public sealed record DeviceInfo(string Serial, string State, string Model)
{
    public string DisplayName => string.IsNullOrEmpty(Model)
        ? $"{Serial} ({State})"
        : $"{Model} [{Serial}] ({State})";

    public override string ToString() => DisplayName;
}

public static class ToolLocator
{
    public static string? FindScrcpy()
    {
        var exe = OperatingSystem.IsWindows() ? "scrcpy.exe" : "scrcpy";
        var bundled = FindBundledTool(exe);
        if (bundled is not null) return bundled;
        var fromPath = FindOnPath(exe);
        if (fromPath is not null) return fromPath;
        if (!OperatingSystem.IsWindows())
        {
            string[] unixCandidates = ["/opt/homebrew/bin/scrcpy", "/usr/local/bin/scrcpy", "/usr/bin/scrcpy"];
            return unixCandidates.FirstOrDefault(File.Exists);
        }
        return null;
    }

    public static string? FindAdb()
    {
        var exe = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var bundled = FindBundledTool(exe);
        if (bundled is not null) return bundled;

        var fromPath = FindOnPath(exe);
        if (fromPath is not null) return fromPath;

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            [
                Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe"),
                @"C:\platform-tools\adb.exe",
                @"C:\scrcpy\adb.exe"
            ];
            return candidates.FirstOrDefault(File.Exists);
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] unixCandidates =
        [
            Path.Combine(home, "Library", "Android", "sdk", "platform-tools", "adb"),
            Path.Combine(home, "Android", "Sdk", "platform-tools", "adb"),
            "/opt/homebrew/bin/adb",
            "/usr/local/bin/adb",
            "/usr/bin/adb"
        ];
        return unixCandidates.FirstOrDefault(File.Exists);
    }

    private static string? FindBundledTool(string exeName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "scrcpy", exeName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    public static string? FindFfmpeg()
    {
        var fromPath = FindOnPath("ffmpeg.exe");
        if (fromPath is not null) return fromPath;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetLink = Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "ffmpeg.exe");
        return File.Exists(wingetLink) ? wingetLink : null;
    }

    private static string? FindOnPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var full = Path.Combine(dir.Trim(), exeName);
            if (File.Exists(full)) return full;
        }
        return null;
    }
}

public sealed class AdbClient : IDisposable
{
    private readonly string _adbPath;
    private Process? _inputShell;
    private readonly object _inputLock = new();

    public AdbClient(string adbPath)
    {
        _adbPath = adbPath;
    }

    public string AdbPath => _adbPath;

    public static List<DeviceInfo> ParseDevicesOutput(string output)
    {
        var devices = new List<DeviceInfo>();
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            var serial = parts[0];
            var state = parts[1];
            var model = "";
            foreach (var token in parts.Skip(2))
            {
                if (token.StartsWith("model:", StringComparison.OrdinalIgnoreCase))
                {
                    model = token["model:".Length..].Replace('_', ' ');
                    break;
                }
            }

            devices.Add(new DeviceInfo(serial, state, model));
        }
        return devices;
    }

    public static ScreenSize? ParseScreenSize(string wmSizeOutput)
    {
        var matches = Regex.Matches(wmSizeOutput, @"(\d+)x(\d+)");
        if (matches.Count == 0) return null;
        var last = matches[^1];
        if (int.TryParse(last.Groups[1].Value, out var w) &&
            int.TryParse(last.Groups[2].Value, out var h) &&
            w > 0 && h > 0)
        {
            return new ScreenSize(w, h);
        }
        return null;
    }

    public async Task<List<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default)
    {
        var output = await RunAdbAsync("devices -l", ct);
        return ParseDevicesOutput(output);
    }

    public async Task<ScreenSize> GetScreenSizeAsync(string serial, CancellationToken ct = default)
    {
        var output = await RunAdbAsync($"-s {serial} shell wm size", ct);
        return ParseScreenSize(output) ?? new ScreenSize(720, 1280);
    }

    public async Task<string> DumpUiXmlAsync(string serial, CancellationToken ct = default)
    {
        var output = await RunAdbAsync($"-s {serial} exec-out uiautomator dump /dev/tty", ct);
        var idx = output.IndexOf("<?xml", StringComparison.Ordinal);
        if (idx >= 0) return output[idx..];

        await RunAdbAsync($"-s {serial} shell uiautomator dump /sdcard/ui.xml", ct);
        return await RunAdbAsync($"-s {serial} shell cat /sdcard/ui.xml", ct);
    }

    public async Task LaunchPackageAsync(string serial, string packageName, CancellationToken ct = default)
    {
        await RunAdbAsync($"-s {serial} shell monkey -p {packageName} -c android.intent.category.LAUNCHER 1", ct);
    }

    public async Task<byte[]?> CaptureScreenshotPngAsync(string serial, CancellationToken ct = default)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = $"-s {serial} exec-out screencap -p",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        proc.Start();
        using var ms = new MemoryStream();
        await proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        await proc.WaitForExitAsync(ct);
        var data = ms.ToArray();
        return data.Length > 8 ? data : null;
    }

    public void OpenInputSession(string serial)
    {
        CloseInputSession();
        var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = $"-s {serial} shell",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false)
            }
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        lock (_inputLock)
        {
            _inputShell = proc;
        }
    }

    public void CloseInputSession()
    {
        lock (_inputLock)
        {
            if (_inputShell is null) return;
            try
            {
                if (!_inputShell.HasExited)
                {
                    _inputShell.Kill(true);
                }
            }
            catch
            {
            }
            _inputShell.Dispose();
            _inputShell = null;
        }
    }

    public void SendTap(int x, int y) => SendShellCommand($"input tap {x} {y}");

    public void SendSwipe(int x1, int y1, int x2, int y2, int durationMs)
        => SendShellCommand($"input swipe {x1} {y1} {x2} {y2} {Math.Clamp(durationMs, 40, 2000)}");

    public void SendKeyEvent(int keyCode) => SendShellCommand($"input keyevent {keyCode}");

    public void SendText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var escaped = EscapeForAndroidInputText(text);
        if (escaped.Length > 0)
        {
            SendShellCommand($"input text \"{escaped}\"");
        }
    }

    public static string EscapeForAndroidInputText(string text)
    {
        var sb = new StringBuilder(text.Length * 2);
        foreach (var ch in text)
        {
            if (ch == ' ')
            {
                sb.Append("%s");
            }
            else if (ch is '"' or '\\' or '$' or '`' or '&' or '|' or ';' or '<' or '>' or '(' or ')' or '\'' or '*' or '?' or '!' or '#')
            {
                sb.Append('\\').Append(ch);
            }
            else if (!char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }

    private void SendShellCommand(string command)
    {
        lock (_inputLock)
        {
            if (_inputShell is null || _inputShell.HasExited) return;
            try
            {
                _inputShell.StandardInput.WriteLine(command);
                _inputShell.StandardInput.Flush();
            }
            catch
            {
            }
        }
    }

    private async Task<string> RunAdbAsync(string arguments, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        proc.Start();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
    }

    public void Dispose()
    {
        CloseInputSession();
    }
}
