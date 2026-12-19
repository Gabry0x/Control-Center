using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Commands;

namespace PcControlCenter.Agent.Desktop;

/// <summary>
/// Command bar on the PC: Ctrl+Alt+Space opens a small box at the top of the screen. Typing shows suggestions (apps,
/// macros, settings pages, recent commands); Enter shows the plan (what will happen, step by step); Enter again runs
/// it through the same command center the app uses, with the same checks and confirmations. Esc closes it.
/// The command text is not logged.
/// </summary>
public sealed class CommandBar(CommandCenter center, ILogger<CommandBar> log) : IHostedService
{
    private const int HotkeyId = 0x5043; // "PC"
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000, VkSpace = 0x20;
    private Thread? _thread;
    private HotkeyWindow? _hotkey;
    private BarForm? _form;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "CommandBar" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return Task.CompletedTask;
    }

    private void Run()
    {
        _form = new BarForm(center);
        _hotkey = new HotkeyWindow(() => _form.Toggle());
        if (!RegisterHotKey(_hotkey.Handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, VkSpace))
            log.LogWarning("Command bar: Ctrl+Alt+Space is already used by another program");
        Application.Run();
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        var form = _form;
        if (form is { IsHandleCreated: true })
            form.BeginInvoke(new Action(() =>
            {
                if (_hotkey is not null) { UnregisterHotKey(_hotkey.Handle, HotkeyId); _hotkey.DestroyHandle(); }
                form.Dispose();
                Application.ExitThread();
            }));
        return Task.CompletedTask;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private sealed class HotkeyWindow : NativeWindow
    {
        private const int WmHotkey = 0x0312;
        private readonly Action _pressed;
        public HotkeyWindow(Action pressed) { _pressed = pressed; CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && (int)m.WParam == HotkeyId) _pressed();
            base.WndProc(ref m);
        }
    }

    private sealed class BarForm : Form
    {
        private readonly CommandCenter _center;
        private readonly TextBox _input;
        private readonly ListBox _list;
        private readonly Label _status;
        private CommandPlan? _plan;
        private IReadOnlyList<CommandSuggestion> _suggestions = Array.Empty<CommandSuggestion>();
        private bool _busy;

        public BarForm(CommandCenter center)
        {
            _center = center;
            Text = "Aurora — comandi";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Color.FromArgb(14, 18, 32);
            Padding = new Padding(10);
            Width = 680;
            Height = 330;
            var font = new Font("Segoe UI", 13f);
            _input = new TextBox { Dock = DockStyle.Top, Font = font, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(24, 30, 50), ForeColor = Color.White, PlaceholderText = "Scrivi un comando: \"apri Discord e Spotify\", \"volume al 25%\"…" };
            _status = new Label { Dock = DockStyle.Bottom, Height = 46, Font = new Font("Segoe UI", 10f), ForeColor = Color.FromArgb(150, 220, 255), Padding = new Padding(0, 6, 0, 0) };
            _list = new ListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f), BorderStyle = BorderStyle.None, BackColor = BackColor, ForeColor = Color.Gainsboro, IntegralHeight = false };
            Controls.Add(_list);
            Controls.Add(_status);
            Controls.Add(_input);
            _input.TextChanged += (_, _) => { _plan = null; Suggest(); };
            _list.DoubleClick += (_, _) => Pick();
            KeyDown += OnKey;
            Deactivate += (_, _) => { if (!_busy) Hide(); };
            CreateHandle();
        }

        public void Toggle()
        {
            if (Visible) { Hide(); return; }
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + area.Height / 5);
            _input.Text = "";
            _plan = null;
            _status.Text = "Invio: mostra cosa farò · Invio di nuovo: esegui · Esc: chiudi";
            Suggest();
            Show();
            Activate();
            _input.Focus();
        }

        private void Suggest()
        {
            _suggestions = _center.Suggest(_input.Text, 8);
            _list.Items.Clear();
            foreach (var s in _suggestions) _list.Items.Add($"{s.Category}  ·  {s.Title}" + (s.Detail is null ? "" : $"  ({s.Detail})"));
        }

        private void Pick()
        {
            if (_plan is null && _list.SelectedIndex >= 0 && _list.SelectedIndex < _suggestions.Count)
            {
                _input.Text = _suggestions[_list.SelectedIndex].Command;
                _input.SelectionStart = _input.Text.Length;
                _input.Focus();
            }
        }

        private async void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Hide(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Down && _list.Items.Count > 0 && _input.Focused) { _list.Focus(); _list.SelectedIndex = 0; e.Handled = true; return; }
            if (e.KeyCode != Keys.Enter || _busy) return;
            e.Handled = e.SuppressKeyPress = true;
            if (_list.Focused && _plan is null) { Pick(); return; }
            _busy = true;
            try
            {
                if (_plan is null) await ShowPlanAsync();
                else await RunAsync(_plan, null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _status.Text = "Errore: " + ex.Message;
            }
            finally { _busy = false; }
        }

        private async Task ShowPlanAsync()
        {
            var text = _input.Text.Trim();
            if (text.Length == 0) return;
            _status.Text = "Sto capendo il comando…";
            var plan = await Task.Run(() => _center.PlanAsync(text));
            _list.Items.Clear();
            foreach (var s in plan.Steps) _list.Items.Add((s.Problem is null ? "▸ " : "✕ ") + s.Title + (s.Problem is null ? "" : $" — {s.Problem}"));
            if (!plan.CanRun) { _status.Text = plan.Note ?? "Questo comando non si può eseguire"; return; }
            _plan = plan;
            _status.Text = (plan.Origin == PlanOrigin.Ai ? "Interpretato da Aurora. " : "") + (plan.NeedsConfirmation ? "Invio: esegui (ti chiederò conferma)" : "Invio: esegui");
        }

        private async Task RunAsync(CommandPlan plan, string? token)
        {
            _status.Text = "Eseguo…";
            var run = await Task.Run(() => _center.RunAsync(plan.Id, token));
            if (run.Status == CommandRunStatus.ConfirmationRequired)
            {
                var ok = MessageBox.Show(this, run.Message, "Conferma", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                if (!ok) { _status.Text = "Annullato"; _plan = null; return; }
                await RunAsync(plan, run.ConfirmationToken);
                return;
            }
            _plan = null;
            _list.Items.Clear();
            foreach (var s in run.Steps) _list.Items.Add((s.Status == ActionStatus.Succeeded ? "✓ " : "✕ ") + s.Title + (string.IsNullOrEmpty(s.Message) ? "" : $" — {s.Message}"));
            _status.Text = run.Message;
        }
    }
}
