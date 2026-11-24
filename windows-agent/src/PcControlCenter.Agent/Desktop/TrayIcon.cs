using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using PcControlCenter.Agent.Services;
using QRCoder;

namespace PcControlCenter.Agent.Desktop;

/// <summary>System tray icon: status, pairing QR code, paired devices, data folder, exit.</summary>
public sealed class TrayIcon(AgentOptions options, AgentRuntime runtime, DeviceRegistry devices, IHostApplicationLifetime lifetime) : IHostedService
{
    private Thread? _thread;
    private NotifyIcon? _icon;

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
        menu.Items.Add("Paired devices…", null, (_, _) =>
        {
            var list = devices.List();
            var text = list.Count == 0
                ? "No devices"
                : string.Join(Environment.NewLine, list.Select(d => $"{d.Name}  (paired {d.PairedAt:g}, last seen {d.LastSeen:g})"));
            MessageBox.Show(text, "PC Control Center — devices");
        });
        menu.Items.Add("Open data folder", null, (_, _) => Process.Start(new ProcessStartInfo { FileName = options.DataDirectory, UseShellExecute = true }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit agent", null, (_, _) => lifetime.StopApplication());
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Text = $"PC Control Center — {options.AgentName}:{options.Port}",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => ShowPairing();
        Application.Run();
    }

    private void ShowPairing()
    {
        var code = devices.CurrentPairingCode();
        var uri = PairingUri.Build(PairingUri.LocalAddress(), options.Port, code, runtime.CertificateFingerprint);
        using var data = new QRCodeGenerator().CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        using var form = new Form { Text = "Pair PC Control Center", Width = 460, Height = 600, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        var picture = new PictureBox { Image = Image.FromStream(new MemoryStream(png)), SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Top, Height = 400 };
        var label = new Label
        {
            Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericSansSerif, 11),
            Text = $"Scan with the phone camera, or enter manually:\n\nAddress: {PairingUri.LocalAddress()}:{options.Port}\nCode: {code}\nCertificate: {runtime.CertificateFingerprint?[..16]}…\n\nThe code changes after each pairing and every 10 minutes.",
        };
        form.Controls.Add(label);
        form.Controls.Add(picture);
        form.ShowDialog();
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_icon is not null) { _icon.Visible = false; _icon.Dispose(); }
        Application.ExitThread();
        return Task.CompletedTask;
    }
}
