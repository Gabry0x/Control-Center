using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using PcControlCenter.Agent.Services;
using QRCoder;

namespace PcControlCenter.Agent.Desktop;

/// <summary>System tray icon: status, pairing QR code, paired devices, updates, data folder, exit.</summary>
public sealed class TrayIcon(AgentOptions options, AgentRuntime runtime, DeviceRegistry devices, UpdateService updates, IHostApplicationLifetime lifetime, DesktopPrompts prompts, RemoteAccess remote, TransferCodes transfers) : IHostedService
{
    private Thread? _thread;
    private NotifyIcon? _icon;
    private ToolStripMenuItem? _install;
    private SynchronizationContext? _ui;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "TrayIcon" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return Task.CompletedTask;
    }

    private void Run()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Pair a phone (QR code)…", null, (_, _) => ShowPairing());
        menu.Items.Add("Set up the Linux server…", null, (_, _) => ShowServerSetup());
        menu.Items.Add("Paired devices…", null, (_, _) =>
        {
            var list = devices.List();
            var text = list.Count == 0
                ? "No devices"
                : string.Join(Environment.NewLine, list.Select(d => $"{d.Name}  (paired {d.PairedAt:g}, last seen {d.LastSeen:g})"));
            MessageBox.Show(text, "PC Control Center — devices");
        });
        var away = new ToolStripMenuItem("Access from outside home (Tailscale)") { CheckOnClick = true, Checked = remote.Enabled };
        away.Click += (_, _) => ToggleRemote(away.Checked);
        remote.Changed += on => _ui?.Post(_ => away.Checked = on, null);
        menu.Items.Add(away);
        menu.Items.Add(new ToolStripSeparator());
        _install = new ToolStripMenuItem("Install update", null, (_, _) => InstallUpdate()) { Visible = false };
        menu.Items.Add(_install);
        menu.Items.Add("Check for updates", null, (_, _) => _ = CheckUpdatesAsync());
        menu.Items.Add("Open data folder", null, (_, _) => Process.Start(new ProcessStartInfo { FileName = options.DataDirectory, UseShellExecute = true }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit agent", null, (_, _) => lifetime.StopApplication());
        _icon = new NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = $"PC Control Center — {options.AgentName}:{options.Port}",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => ShowPairing();
        _icon.BalloonTipClicked += (_, _) => { if (updates.Status.AgentUpdateReady) InstallUpdate(); };
        _ui = SynchronizationContext.Current; // WinForms context, installed by the first control
        updates.AgentUpdateReady += v => _ui?.Post(_ => ShowUpdateReady(v), null);
        if (updates.Status.AgentUpdateReady) ShowUpdateReady(updates.Status.LatestVersion ?? "");
        prompts.QrRequested += (content, title, text) => _ui?.Post(_ => ShowQr(content, title, text), null);
        prompts.QrDismissed += () => _ui?.Post(_ => { _qrForm?.Close(); _qrForm = null; }, null);
        Application.Run();
    }

    private void ShowPairing()
    {
        var code = devices.CurrentPairingCode();
        var away = remote.Enabled ? remote.TailscaleAddress() : null;
        var uri = PairingUri.Build(PairingUri.LocalAddress(), options.Port, code, runtime.CertificateFingerprint, away);
        using var data = new QRCodeGenerator().CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        using var form = new Form { Text = "Pair PC Control Center", Width = 460, Height = 600, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        var picture = new PictureBox { Image = Image.FromStream(new MemoryStream(png)), SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Top, Height = 400 };
        var label = new Label
        {
            Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericSansSerif, 11),
            Text = $"Scan with the phone camera, or enter manually:\n\nAddress: {PairingUri.LocalAddress()}:{options.Port}\nCode: {code}\nCertificate: {runtime.CertificateFingerprint?[..16]}…\n" + (away is null ? "" : $"Outside home (Tailscale): {away}\n") + "\nThe code changes after each pairing and every 10 minutes.",
        };
        form.Controls.Add(label);
        form.Controls.Add(picture);
        form.ShowDialog();
    }

    /// <summary>The command that links the Linux server and copies settings and accesses to it, with its one-time codes.</summary>
    private void ShowServerSetup()
    {
        var away = remote.Enabled ? remote.TailscaleAddress() : null;
        var address = away ?? PairingUri.LocalAddress();
        var command = $"./link.sh {address} {devices.CurrentPairingCode()} {transfers.New()}";
        using var form = new Form { Text = "Linux server", Width = 560, Height = 300, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        var box = new TextBox { Text = command, ReadOnly = true, Dock = DockStyle.Top, Font = new Font(FontFamily.GenericMonospace, 12) };
        var label = new Label
        {
            Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericSansSerif, 11),
            Text = "On the server, in the folder Control-Center/server, run this command within 10 minutes.\n\n" +
                   "It links this PC and copies the AI keys, sign-ins and settings to the server, over an encrypted connection. " +
                   "ChatGPT is then signed out on this PC.\n\n" +
                   (away is null ? "To use the Tailscale address, first turn on \"Access from outside home\"." : "Uses the Tailscale address of this PC."),
        };
        form.Controls.Add(label);
        form.Controls.Add(box);
        form.ShowDialog();
    }

    private void ToggleRemote(bool on)
    {
        remote.SetEnabled(on);
        if (!on) return;
        var address = remote.TailscaleAddress();
        MessageBox.Show(address is null
                ? "Access from outside home is on, but Tailscale is not connected on this PC.\n\n1. Install Tailscale (free) from tailscale.com/download and sign in.\n2. Install Tailscale on the phone and sign in with the same account.\n\nThe app finds the PC by itself once both are connected."
                : $"Access from outside home is on.\n\nTailscale address of this PC: {address}\n\nOpen the app once at home (or pair again) so it learns this address; then keep Tailscale on in the phone and the app connects from anywhere. Only your Tailscale devices can reach the PC: the rest of the Internet is still refused.",
            "PC Control Center — outside home");
    }

    private Form? _qrForm;

    /// <summary>Non-modal QR window (e.g. Smart Life login): closed by the user or when the login completes.</summary>
    private void ShowQr(string content, string title, string text)
    {
        _qrForm?.Close();
        using var data = new QRCodeGenerator().CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var form = new Form { Text = title, Width = 460, Height = 580, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        var picture = new PictureBox { Image = Image.FromStream(new MemoryStream(png)), SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Top, Height = 400 };
        var label = new Label { Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericSansSerif, 11), Text = text };
        form.Controls.Add(label);
        form.Controls.Add(picture);
        form.FormClosed += (_, _) => { if (_qrForm == form) _qrForm = null; };
        _qrForm = form;
        form.Show();
        form.Activate();
    }

    private void ShowUpdateReady(string version)
    {
        if (_install is null || _icon is null) return;
        _install.Text = $"Install update {version}";
        _install.Visible = true;
        _icon.ShowBalloonTip(10000, "PC Control Center", $"Agent update {version} downloaded. Click to install (Windows asks for administrator rights).", ToolTipIcon.Info);
    }

    private void InstallUpdate()
    {
        try { updates.InstallAgentUpdate(); }
        catch (InvalidOperationException ex) { MessageBox.Show(ex.Message, "PC Control Center — update"); }
    }

    private async Task CheckUpdatesAsync()
    {
        var s = await updates.CheckAsync(CancellationToken.None);
        var ui = _ui;
        void Show()
        {
            if (s.AgentUpdateReady) { ShowUpdateReady(s.LatestVersion ?? ""); return; }
            MessageBox.Show(s.LastError ?? $"The agent is up to date ({s.CurrentVersion}).", "PC Control Center — update");
        }
        if (ui is null) Show(); else ui.Post(_ => Show(), null);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_icon is not null) { _icon.Visible = false; _icon.Dispose(); }
        Application.ExitThread();
        return Task.CompletedTask;
    }

    /// <summary>The app icon at the tray's size (16 px at 100%, more at higher DPI), from the multi-size app.ico.</summary>
    private static Icon LoadTrayIcon()
    {
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("PcControlCenter.app.ico");
        if (stream is null) return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }
}
