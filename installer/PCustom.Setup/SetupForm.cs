namespace PCustom.Setup;

/// <summary>A small dark window: what it will do, an Install button, then the progress.</summary>
internal sealed class SetupForm : Form
{
    private static readonly Color Back = Color.FromArgb(0x20, 0x20, 0x24);
    private static readonly Color Text_ = Color.FromArgb(0xF3, 0xF3, 0xF3);
    private static readonly Color Subtle = Color.FromArgb(0xA0, 0xA0, 0xA8);

    private readonly Label _status;
    private readonly ProgressBar _bar;
    private readonly Button _install;
    private bool _done;

    /// <param name="update">Started by PCustom to update itself: installs at once and closes when done.</param>
    public SetupForm(bool update = false)
    {
        Text = "Instalar PCustom";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(440, 236);
        BackColor = Back;
        ForeColor = Text_;
        Font = new Font("Segoe UI", 10f);

        var title = new Label { Text = "PCustom", Font = new Font("Segoe UI Semibold", 18f), AutoSize = true, Location = new Point(24, 18) };
        var about = new Label
        {
            Text = "Barra de tareas, reloj, accesos, indicadores y avisos para Windows.\n"
                   + "Todo va incluido: no hace falta descargar nada más.",
            ForeColor = Subtle, AutoSize = false, Size = new Size(392, 44), Location = new Point(26, 62),
        };
        _status = new Label
        {
            Text = "No pide permisos de administrador: se instala solo para tu usuario.",
            ForeColor = Subtle, AutoSize = false, Size = new Size(392, 60), Location = new Point(26, 108),
        };
        _bar = new ProgressBar { Location = new Point(26, 176), Size = new Size(270, 8), Visible = false };
        _install = new Button
        {
            Text = "Instalar", Size = new Size(110, 34), Location = new Point(306, 186),
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0x3D, 0x7E, 0xF0), ForeColor = Color.White,
        };
        _install.FlatAppearance.BorderSize = 0;
        _install.Click += async (_, _) =>
        {
            if (_done) Close();
            else await Install();
        };
        Controls.AddRange(new Control[] { title, about, _status, _bar, _install });
        AcceptButton = _install;
        if (update)
        {
            Text = "Actualizar PCustom";
            _status.Text = "Actualizando PCustom…";
            Shown += async (_, _) =>
            {
                await Install();
                if (!_done) return;
                await Task.Delay(1500);
                Close();
            };
        }
    }

    private async Task Install()
    {
        _install.Enabled = false;
        _bar.Visible = true;
        var progress = new Progress<(string Step, int Percent)>(p =>
        {
            _status.ForeColor = Subtle;
            _status.Text = p.Step;
            _bar.Value = Math.Clamp(p.Percent, 0, 100);
        });
        try
        {
            var packaged = await Program.InstallAsync(progress);
            _status.ForeColor = Text_;
            _status.Text = packaged
                ? "PCustom está instalado y abierto. Se iniciará solo con Windows."
                : "PCustom está instalado y abierto. Se iniciará solo con Windows. Sin administrador no puede leer las notificaciones de WhatsApp e Instagram.";
            _install.Text = "Cerrar";
            _install.Enabled = true;
            _done = true;
        }
        catch (Exception ex) when (ex is SetupException or IOException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException)
        {
            // Progress reports are posted to this thread; queue behind them so the last word is the error.
            SynchronizationContext.Current!.Post(_ =>
            {
                _status.ForeColor = Color.FromArgb(0xFF, 0x8A, 0x80);
                _status.Text = ex.Message;
                _bar.Visible = false;
                _install.Text = "Reintentar";
                _install.Enabled = true;
            }, null);
        }
    }
}
