namespace MirrorDevices;

public sealed class MainForm : Form
{
    private readonly ComboBox _deviceCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
    private readonly Button _refreshBtn = new() { Text = "Refresh", AutoSize = true };
    private readonly Button _connectBtn = new() { Text = "Connect", AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true, ForeColor = Color.Gainsboro, Padding = new Padding(8, 6, 0, 0) };
    private readonly Panel _screenHost = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(14, 14, 18) };
    private readonly Label _placeholderLabel = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.Gray,
        Text = "Select PDA and click Connect"
    };

    private readonly string? _adbPath;
    private readonly string? _scrcpyPath;
    private AdbClient? _adb;
    private ScrcpyHost? _scrcpy;
    private ControlApiServer? _apiServer;
    private string? _connectedSerial;

    public MainForm()
    {
        Text = "MirrorDevices";
        Width = 520;
        Height = 900;
        MinimumSize = new Size(400, 580);
        BackColor = Color.FromArgb(24, 24, 28);
        ForeColor = Color.White;

        _adbPath = ToolLocator.FindAdb();
        _scrcpyPath = ToolLocator.FindScrcpy();

        BuildLayout();
        WireEvents();

        try
        {
            _apiServer = new ControlApiServer(17321, () => _adb, () => _connectedSerial);
            _apiServer.Start();
        }
        catch
        {
        }

        Shown += async (_, _) => await RefreshDevicesAsync();
    }

    private void BuildLayout()
    {
        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(8, 8, 8, 4),
            BackColor = Color.FromArgb(32, 32, 38),
            WrapContents = false
        };
        topBar.Controls.AddRange([_deviceCombo, _refreshBtn, _connectBtn, _statusLabel]);

        var navBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            Padding = new Padding(8, 6, 8, 6),
            BackColor = Color.FromArgb(32, 32, 38),
            FlowDirection = FlowDirection.LeftToRight
        };

        navBar.Controls.Add(MakeNavButton("Back", () => SendNavKey(4)));
        navBar.Controls.Add(MakeNavButton("Home", () => SendNavKey(3)));
        navBar.Controls.Add(MakeNavButton("Recents", () => SendNavKey(187)));
        navBar.Controls.Add(MakeNavButton("Power", () => SendNavKey(26)));
        navBar.Controls.Add(MakeNavButton("Vol+", () => SendNavKey(24)));
        navBar.Controls.Add(MakeNavButton("Vol-", () => SendNavKey(25)));
        navBar.Controls.Add(MakeNavButton("Shot", async () => await SaveScreenshotAsync()));

        _screenHost.Controls.Add(_placeholderLabel);

        Controls.Add(_screenHost);
        Controls.Add(topBar);
        Controls.Add(navBar);
    }

    private static Button MakeNavButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(48, 48, 56),
            ForeColor = Color.White,
            TabStop = false,
            Margin = new Padding(2, 2, 2, 2),
            Padding = new Padding(4, 1, 4, 1)
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 82);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void WireEvents()
    {
        _refreshBtn.Click += async (_, _) => await RefreshDevicesAsync();
        _connectBtn.Click += async (_, _) =>
        {
            if (_connectedSerial is not null)
            {
                Disconnect();
            }
            else
            {
                await ConnectSelectedAsync();
            }
        };

        _screenHost.Resize += (_, _) => _scrcpy?.ResizeToHost();
    }

    private void SendNavKey(int keyCode)
    {
        _adb?.SendKeyEvent(keyCode);
        _scrcpy?.FocusChild();
    }

    private async Task RefreshDevicesAsync()
    {
        if (string.IsNullOrEmpty(_adbPath))
        {
            _statusLabel.Text = "adb.exe not found";
            return;
        }

        _adb ??= new AdbClient(_adbPath);
        _statusLabel.Text = "Scanning...";
        var devices = await _adb.ListDevicesAsync();
        if (devices.Any(d => string.Equals(d.State, "authorizing", StringComparison.OrdinalIgnoreCase)))
        {
            await Task.Delay(800);
            devices = await _adb.ListDevicesAsync();
        }

        _deviceCombo.Items.Clear();
        foreach (var d in devices)
        {
            _deviceCombo.Items.Add(d);
        }

        if (_deviceCombo.Items.Count > 0)
        {
            _deviceCombo.SelectedIndex = 0;
            var first = (DeviceInfo)_deviceCombo.Items[0]!;
            if (first.State == "device")
            {
                _statusLabel.Text = $"Found {devices.Count}";
                if (_connectedSerial is null && devices.Count == 1)
                {
                    await ConnectSelectedAsync();
                }
            }
            else
            {
                _statusLabel.Text = $"State: {first.State} (Allow USB debugging)";
            }
        }
        else
        {
            _statusLabel.Text = "No USB device";
        }
    }

    private async Task ConnectSelectedAsync()
    {
        if (_adb is null || _deviceCombo.SelectedItem is not DeviceInfo device)
        {
            _statusLabel.Text = "Select a device first";
            return;
        }

        if (string.IsNullOrEmpty(_scrcpyPath))
        {
            _statusLabel.Text = "scrcpy.exe not found";
            return;
        }

        if (!string.Equals(device.State, "device", StringComparison.OrdinalIgnoreCase))
        {
            _statusLabel.Text = $"Device is {device.State} - tap Allow on PDA";
            return;
        }

        _connectedSerial = device.Serial;
        _connectBtn.Text = "Disconnect";
        _deviceCombo.Enabled = false;
        _placeholderLabel.Visible = false;
        _statusLabel.Text = "Connecting...";

        _adb.OpenInputSession(device.Serial);

        _scrcpy = new ScrcpyHost(_scrcpyPath);
        _scrcpy.StatusChanged += status =>
        {
            if (!IsDisposed) BeginInvoke(() => _statusLabel.Text = status);
        };
        _scrcpy.Exited += () =>
        {
            if (!IsDisposed && _connectedSerial is not null)
            {
                BeginInvoke(Disconnect);
            }
        };

        var ok = await _scrcpy.StartAsync(device.Serial, _screenHost);
        if (!ok)
        {
            Disconnect();
            _statusLabel.Text = "Could not start scrcpy";
        }
    }

    private void Disconnect()
    {
        _scrcpy?.Dispose();
        _scrcpy = null;
        _adb?.CloseInputSession();
        _connectedSerial = null;
        _connectBtn.Text = "Connect";
        _deviceCombo.Enabled = true;
        _placeholderLabel.Visible = true;
        _statusLabel.Text = "Disconnected";
    }

    private async Task SaveScreenshotAsync()
    {
        if (_connectedSerial is null || _adb is null) return;
        var png = await _adb.CaptureScreenshotPngAsync(_connectedSerial);
        if (png is null) return;

        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            $"pda_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        await File.WriteAllBytesAsync(file, png);
        _statusLabel.Text = $"Saved {Path.GetFileName(file)}";
        _scrcpy?.FocusChild();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _apiServer?.Dispose();
        Disconnect();
        _adb?.Dispose();
        base.OnFormClosed(e);
    }
}
