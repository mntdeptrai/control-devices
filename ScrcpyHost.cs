using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MirrorDevices;

public sealed class ScrcpyHost : IDisposable
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int SwHide = 0;
    private const int SwShow = 5;
    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsThickFrame = 0x00040000;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsMaximizeBox = 0x00010000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsExAppWindow = 0x00040000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;

    private readonly string _scrcpyPath;
    private Process? _process;
    private IntPtr _childHwnd;
    private Control? _host;

    public event Action<string>? StatusChanged;
    public event Action? Exited;

    public ScrcpyHost(string scrcpyPath)
    {
        _scrcpyPath = scrcpyPath;
    }

    public async Task<bool> StartAsync(string serial, Control hostControl, CancellationToken ct = default)
    {
        Stop();
        _host = hostControl;

        var title = $"MirrorDevices_{serial}_{Environment.ProcessId}";
        var workDir = Path.GetDirectoryName(_scrcpyPath) ?? AppContext.BaseDirectory;
        var w = Math.Max(200, hostControl.ClientSize.Width);
        var h = Math.Max(300, hostControl.ClientSize.Height);

        var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _scrcpyPath,
                WorkingDirectory = workDir,
                Arguments = $"--serial {serial} --window-borderless --window-title \"{title}\" --window-x -32000 --window-y -32000 --window-width {w} --window-height {h} --render-driver=opengl --no-audio --video-bit-rate 4M --max-fps 60 --stay-awake",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };

        proc.Exited += (_, _) => Exited?.Invoke();
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        _process = proc;

        StatusChanged?.Invoke("Starting scrcpy...");

        var hwnd = await WaitForVisibleWindowAsync(proc, title, TimeSpan.FromSeconds(10), ct);
        if (hwnd == IntPtr.Zero)
        {
            Stop();
            StatusChanged?.Invoke("Failed to embed scrcpy window");
            return false;
        }

        _childHwnd = hwnd;
        EmbedWindow(hwnd, hostControl);
        StatusChanged?.Invoke("Live (scrcpy 60fps)");
        return true;
    }

    public void ResizeToHost()
    {
        if (_childHwnd == IntPtr.Zero || _host is null || _host.IsDisposed) return;
        MoveWindow(_childHwnd, 0, 0, Math.Max(1, _host.ClientSize.Width), Math.Max(1, _host.ClientSize.Height), true);
    }

    public void FocusChild()
    {
        if (_childHwnd != IntPtr.Zero)
        {
            SetFocus(_childHwnd);
        }
    }

    public void Stop()
    {
        _childHwnd = IntPtr.Zero;
        if (_process is null) return;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(true);
            }
        }
        catch
        {
        }
        _process.Dispose();
        _process = null;
    }

    private static async Task<IntPtr> WaitForVisibleWindowAsync(Process proc, string title, TimeSpan timeout, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout && !ct.IsCancellationRequested && !proc.HasExited)
        {
            var hwnd = FindWindow(null, title);
            if (hwnd != IntPtr.Zero && IsWindowVisible(hwnd))
            {
                await Task.Delay(120, ct);
                return hwnd;
            }
            await Task.Delay(50, ct);
        }
        return IntPtr.Zero;
    }

    private void EmbedWindow(IntPtr hwnd, Control host)
    {
        ShowWindow(hwnd, SwHide);

        var exStyle = (uint)GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle &= ~WsExAppWindow;
        exStyle |= WsExToolWindow;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(unchecked((long)exStyle)));

        SetParent(hwnd, host.Handle);

        var style = (uint)GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        style &= ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu | WsPopup);
        style |= WsChild | WsVisible;
        SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(unchecked((long)style)));

        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            Math.Max(1, host.ClientSize.Width),
            Math.Max(1, host.ClientSize.Height),
            SwpFrameChanged | SwpNoZOrder | SwpShowWindow);

        ShowWindow(hwnd, SwShow);
    }

    public void Dispose()
    {
        Stop();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
