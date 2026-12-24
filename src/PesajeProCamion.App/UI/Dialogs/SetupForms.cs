using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Controls;
using PesajeProCamion.App.UI.Theme;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;
using PesajeProCamion.Hardware.Printing;
using PesajeProCamion.Hardware.Scale;

namespace PesajeProCamion.App.UI.Dialogs;

/// <summary>Configuración del Visor Serial RS-232 (ortografía corregida + tester en vivo + modo simulación).</summary>
public sealed class VisorSetupForm : Form
{
    private sealed record ComPortOption(int PortNumber, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AppServices _services;
    private readonly DigitalWeightDisplay _previewLcd = new();
    private readonly ComboBox _cmbCom = new();
    private readonly ComboBox _cmbBaud = new();
    private readonly ComboBox _cmbDataBits = new();
    private readonly ComboBox _cmbParity = new();
    private readonly NumericUpDown _numStx = new();
    private readonly NumericUpDown _numLen = new();
    private readonly NumericUpDown _numPos = new();
    private readonly NumericUpDown _numLimit = new();
    private readonly NumericUpDown _numDelta = new();
    private readonly TextBox _txtRaw = new();
    private readonly TextBox _txtParsed = new();
    private bool _isSaving;
    private bool _saved;

    public VisorSetupForm(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Text = "Configuración de Visor de Peso RS-232";
        AppTheme.ConfigureResponsiveDialog(this, 780, 595, 740, 545, resizable: true);
        BuildUi();
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, "Visor RS-232", LoadCurrentAsync);
        FormClosing += (_, _) =>
        {
            _services.Scale.ReadingReceived -= OnReading;
            if (!_saved)
            {
                _services.Scale.UpdateConfig(_services.ConfigActual);
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _services.Scale.ReadingReceived -= OnReading;
        }
        base.Dispose(disposing);
    }

    private void BuildUi()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 44 };
        header.Paint += (_, e) => AppTheme.PaintTealGradient(e.Graphics, header.ClientRectangle);
        header.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 0, 14, 0),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = AppTheme.FontBodyBold,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Visor de Pesaje RS-232 — Lectura Directa, Trama ASCII y Simulación"
        });

        var footerBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 8, 16, 8),
            BackColor = AppTheme.SurfaceCard
        };
        var btnClose = new Button { Size = new Size(124, 36) };
        AppTheme.StyleSecondaryButton(btnClose, AppIcon.Cancel, "Cerrar", "Cerrar ventana");
        btnClose.Click += (_, _) => Close();
        var btnSave = new Button { Size = new Size(184, 36) };
        AppTheme.StylePrimaryButton(btnSave, AppIcon.Save, "Guardar y Aplicar", "Guardar y aplicar configuración de visor");
        btnSave.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Guardar Visor RS-232", SaveAsync);
        footerBar.Controls.AddRange([btnClose, btnSave]);

        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };

        _previewLcd.Location = new Point(18, 12);
        _previewLcd.Size = new Size(368, 82);
        body.Controls.Add(_previewLcd);

        _txtParsed.Location = new Point(400, 12);
        _txtParsed.Width = 348;
        _txtParsed.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _txtParsed.BackColor = AppTheme.LcdBackground;
        _txtParsed.ForeColor = AppTheme.LcdDigitOn;
        _txtParsed.Font = new Font("Consolas", 11f, FontStyle.Bold);
        _txtParsed.ReadOnly = true;

        _txtRaw.Location = new Point(400, 44);
        _txtRaw.Size = new Size(348, 182);
        _txtRaw.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _txtRaw.Multiline = true;
        _txtRaw.ScrollBars = ScrollBars.Vertical;
        _txtRaw.BackColor = AppTheme.LcdBackground;
        _txtRaw.ForeColor = Color.LightGreen;
        _txtRaw.Font = new Font("Consolas", 8.75f);
        _txtRaw.ReadOnly = true;
        body.Controls.AddRange([_txtParsed, _txtRaw]);

        var grpSerial = new GroupBox { Text = "Configuración Puerto Serial", Location = new Point(18, 106), Size = new Size(368, 356), Font = AppTheme.FontBodyBold, ForeColor = AppTheme.NavyDark };
        _cmbCom.DropDownStyle = ComboBoxStyle.DropDownList;
        PopulateComPorts(1);
        _cmbBaud.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbBaud.Items.AddRange(["9600", "4800", "2400", "1200", "19200", "38400", "115200"]);
        _cmbDataBits.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbDataBits.Items.AddRange(["7", "8"]);
        _cmbParity.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbParity.Items.AddRange(["None", "Even", "Odd", "Space"]);

        AddPair(grpSerial, "Puerto Serial", _cmbCom, 28);
        AddPair(grpSerial, "Velocidad", _cmbBaud, 60);
        AddPair(grpSerial, "Largo Bits", _cmbDataBits, 92);
        AddPair(grpSerial, "Paridad", _cmbParity, 124);
        _cmbBaud.SelectedIndex = 0; _cmbDataBits.SelectedIndex = 1; _cmbParity.SelectedIndex = 0;

        var btnFlow = new FlowLayoutPanel { Location = new Point(10, 158), Size = new Size(348, 186) };
        var btnOpen = new Button { Size = new Size(104, 34) };
        AppTheme.StylePrimaryButton(btnOpen, AppIcon.SerialPort, "Abrir", "Abrir puerto serial físico del visor");
        btnOpen.Click += async (_, _) => await TestOpenSerialAsync();

        var btnCloseCom = new Button { Size = new Size(142, 34) };
        AppTheme.StyleSecondaryButton(btnCloseCom, AppIcon.Cancel, "Liberar COM", "Cerrar handle COM para Administrador de Dispositivos (devmgmt) u otra app", AppTheme.AccentDanger);
        btnCloseCom.Click += (_, _) =>
        {
            _services.Scale.ReleasePortForExternalTool();
            _previewLcd.UpdateReading(_services.Scale.CurrentWeightKg, false, _services.Scale.CurrentWeightKg == 0, false, false, false, false);
            _txtParsed.Text = "Estado: Puerto COM liberado (devmgmt listo)";
            _txtRaw.AppendText("[COM] Handle serial cerrado y liberado limpiamente para Windows / devmgmt.msc." + Environment.NewLine);
        };

        var btnSim = new Button { Size = new Size(112, 34) };
        AppTheme.StyleSecondaryButton(btnSim, AppIcon.Refresh, "Simular", "Emitir lectura simulada al visor", AppTheme.AccentEmerald);
        btnSim.Click += (_, _) => _services.Scale.EmitSimulatedWeight(18450, true);

        var btnTestFrame = new Button { Size = new Size(172, 34) };
        AppTheme.StyleSecondaryButton(btnTestFrame, AppIcon.Scale, "Probar Trama STX", "Inyectar trama ASCII de prueba según configuración STX/Pos/Len", AppTheme.NavyPrimary);
        btnTestFrame.Click += (_, _) =>
        {
            _services.Scale.UpdateConfig(BuildTempConfig());
            string sample = "\x02+ 18450 kg\r\n";
            _services.Scale.FeedRawAsciiTestFrame(sample);
        };

        var btnDiag = new Button { Size = new Size(166, 34) };
        AppTheme.StyleSecondaryButton(btnDiag, AppIcon.Search, "Detectar / Diag.", "Detectar puertos COM reales en Windows, ComDB y procesos ocupando puertos", AppTheme.NavyPrimary);
        btnDiag.Click += (_, _) => RunDiagnostics();

        var btnDefaults = new Button { Size = new Size(142, 34) };
        AppTheme.StyleSecondaryButton(btnDefaults, AppIcon.Settings, "Por Defecto", "Restaurar valores por defecto");
        btnDefaults.Click += (_, _) =>
        {
            SelectComNumber(1);
            _cmbBaud.SelectedIndex = 0; _cmbDataBits.SelectedIndex = 1; _cmbParity.SelectedIndex = 0;
            _numStx.Value = 2; _numLen.Value = 5; _numPos.Value = 3; _numLimit.Value = 1; _numDelta.Value = 10;
        };
        btnFlow.Controls.AddRange([btnOpen, btnCloseCom, btnSim, btnTestFrame, btnDiag, btnDefaults]);
        grpSerial.Controls.Add(btnFlow);
        body.Controls.Add(grpSerial);

        var grpDatos = new GroupBox { Text = "Trama de Datos (0 = línea CR/LF sin STX)", Location = new Point(400, 234), Size = new Size(348, 228), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Font = AppTheme.FontBodyBold, ForeColor = AppTheme.NavyDark };
        AddPairNum(grpDatos, "STX (ASCII)", _numStx, 0, 255, 28);
        AddPairNum(grpDatos, "Posición Dato", _numPos, 1, 50, 62);
        AddPairNum(grpDatos, "Largo Dato", _numLen, 1, 15, 96);
        AddPairNum(grpDatos, "Muestras Estab.", _numLimit, 1, 50, 130);
        AddPairNum(grpDatos, "Var. Estab. (kg)", _numDelta, 0, 1000, 164);
        _numStx.Value = 2; _numPos.Value = 3; _numLen.Value = 5; _numLimit.Value = 1; _numDelta.Value = 10;
        body.Controls.Add(grpDatos);

        Controls.AddRange([body, footerBar, header]);
        _previewLcd.UpdateReading(_services.Scale.CurrentWeightKg, true, _services.Scale.CurrentWeightKg == 0, false, false, false, _services.Scale.IsSimulationActive);
        _txtParsed.Text = $"Estado: {_services.Scale.StatusDescription}";
        _services.Scale.ReadingReceived += OnReading;
    }

    private void PopulateComPorts(int targetComNumber, bool probeOpen = false)
    {
        ComPortReport report = ComPortDiagnostics.InspectAllPorts(_services.Scale.ActivePortName, probeOpen);
        var presentByNum = report.PresentPorts.ToDictionary(p => p.PortNumber);
        int maxNum = Math.Max(16, Math.Max(targetComNumber, report.PresentPorts.Count > 0 ? report.PresentPorts.Max(p => p.PortNumber) : 16));

        _cmbCom.BeginUpdate();
        try
        {
            _cmbCom.Items.Clear();
            // Presentes primero en orden numérico
            foreach (ComPortEntry e in report.PresentPorts.OrderBy(p => p.PortNumber))
            {
                string tag = e.Availability switch
                {
                    ComPortAvailability.OwnedByCurrentApp => "Abierto aquí",
                    ComPortAvailability.Available => "Disponible",
                    ComPortAvailability.InUseByOtherProcess => "EN USO",
                    _ => "Detectado"
                };
                string desc = string.IsNullOrWhiteSpace(e.FriendlyName) || e.FriendlyName.Equals(e.PortName, StringComparison.OrdinalIgnoreCase)
                    ? e.PortName
                    : e.FriendlyName;
                _cmbCom.Items.Add(new ComPortOption(e.PortNumber, $"{e.PortName} — {desc} [{tag}]"));
            }

            // Puertos estándar restantes
            for (int n = 1; n <= maxNum; n++)
            {
                if (!presentByNum.ContainsKey(n))
                {
                    string ghost = report.PhantomComDbNumbers.Contains(n) ? " (ComDB en uso sin hardware)" : " (No detectado)";
                    _cmbCom.Items.Add(new ComPortOption(n, $"COM{n}{ghost}"));
                }
            }
            SelectComNumber(targetComNumber);
        }
        finally
        {
            _cmbCom.EndUpdate();
        }
    }

    private void SelectComNumber(int comNumber)
    {
        for (int i = 0; i < _cmbCom.Items.Count; i++)
        {
            if (_cmbCom.Items[i] is ComPortOption opt && opt.PortNumber == comNumber)
            {
                _cmbCom.SelectedIndex = i;
                return;
            }
        }
        if (_cmbCom.Items.Count > 0)
        {
            _cmbCom.SelectedIndex = 0;
        }
    }

    private short GetSelectedComNumber()
    {
        if (_cmbCom.SelectedItem is ComPortOption opt)
        {
            return (short)Math.Clamp(opt.PortNumber, 1, 256);
        }
        return (short)(ComPortDiagnostics.TryParsePortNumber(_cmbCom.Text) ?? 1);
    }

    private void RunDiagnostics()
    {
        short selected = GetSelectedComNumber();
        ComPortReport report = ComPortDiagnostics.InspectAllPorts(_services.Scale.ActivePortName, probeOpen: true);
        PopulateComPorts(selected, probeOpen: false);
        _txtRaw.AppendText("=== DIAGNÓSTICO DE PUERTOS COM ===" + Environment.NewLine + report.SummaryText + Environment.NewLine);
    }

    private ConfiguracionSistema BuildTempConfig()
    {
        ConfiguracionSistema cfg = _services.ConfigActual.Clone();
        cfg.VisorStx = (int)_numStx.Value;
        cfg.VisorPosData = (int)_numPos.Value;
        cfg.VisorLenData = (int)_numLen.Value;
        cfg.VLimit = (int)_numLimit.Value;
        cfg.VDelta = (int)_numDelta.Value;
        return cfg;
    }

    private static void AddPair(GroupBox grp, string label, ComboBox cmb, int y)
    {
        grp.Controls.Add(new Label { Text = label, Location = new Point(12, y + 3), AutoSize = true, Font = AppTheme.FontBody });
        cmb.Location = new Point(118, y);
        cmb.Width = 236;
        grp.Controls.Add(cmb);
    }

    private static void AddPairNum(GroupBox grp, string label, NumericUpDown num, int min, int max, int y)
    {
        grp.Controls.Add(new Label { Text = label, Location = new Point(12, y + 3), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Regular) });
        num.Location = new Point(145, y);
        num.Width = 96;
        num.Minimum = min;
        num.Maximum = max;
        grp.Controls.Add(num);
    }

    private void OnReading(object? sender, ScaleReadingEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            _previewLcd.UpdateReading(e.WeightKg, e.Stable, e.IsZero, e.IsDynamic, e.CommError, e.DataError, _services.Scale.IsSimulationActive);
            _txtParsed.Text = $"Peso: {e.WeightKg:N0} kg ({(e.Stable ? "ESTABLE" : "MOV")})";
            if (!string.IsNullOrEmpty(e.RawData))
            {
                _txtRaw.AppendText(e.RawData + Environment.NewLine);
            }
        });
    }

    private async Task LoadCurrentAsync()
    {
        HardwareSetup hw = await _services.Catalogs.GetHardwareSetupAsync("BASCULA");
        ConfiguracionSistema cfg = await _services.Catalogs.GetConfigAsync();
        PopulateComPorts(hw.ComNumber, probeOpen: false);
        _cmbBaud.SelectedIndex = Math.Clamp(hw.BaudRateIndex, 0, _cmbBaud.Items.Count - 1);
        _cmbDataBits.SelectedIndex = Math.Clamp(hw.DataBitsIndex, 0, _cmbDataBits.Items.Count - 1);
        _cmbParity.SelectedIndex = Math.Clamp(hw.ParityIndex, 0, _cmbParity.Items.Count - 1);
        _numStx.Value = Math.Clamp(cfg.VisorStx, 0, 255);
        _numPos.Value = Math.Clamp(cfg.VisorPosData, 1, 50);
        _numLen.Value = Math.Clamp(cfg.VisorLenData, 1, 15);
        _numLimit.Value = Math.Clamp(cfg.VLimit, 1, 50);
        _numDelta.Value = Math.Clamp(cfg.VDelta, 0, 1000);
    }

    private Task TestOpenSerialAsync()
    {
        var hw = new HardwareSetup
        {
            Device = "BASCULA",
            ComNumber = GetSelectedComNumber(),
            BaudRateIndex = _cmbBaud.SelectedIndex,
            DataBitsIndex = _cmbDataBits.SelectedIndex,
            ParityIndex = _cmbParity.SelectedIndex
        };
        ConfiguracionSistema cfg = BuildTempConfig();
        if (_services.Scale.TryOpenSerial(hw, cfg, out string? err))
        {
            _txtParsed.Text = $"Conectado: {_services.Scale.StatusDescription}";
            _txtRaw.AppendText($"[COM] Abierto COM{hw.ComNumber} correctamente ({hw.BaudRateReal} bps)." + Environment.NewLine);
            PopulateComPorts(hw.ComNumber, probeOpen: false);
        }
        else
        {
            string diag = _services.Scale.LastOpenDiagnostic ?? err ?? "Error desconocido";
            _txtRaw.AppendText($"[ERROR COM{hw.ComNumber}] {diag}" + Environment.NewLine);
            MessageBox.Show(
                this,
                $"No se pudo abrir COM{hw.ComNumber}:\r\n{err}\r\n\r\nDiagnóstico:\r\n{diag}\r\n\r\nSi el Administrador de Dispositivos (devmgmt) indica 'en uso', cierre la aplicación/instancia que retiene el puerto o seleccione otro puerto disponible.",
                "Puerto Serial",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        return Task.CompletedTask;
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ConfigurarVisorBascula))
        {
            MessageBox.Show(this, "No está autorizado para modificar la configuración del visor serial.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _isSaving = true;
        try
        {
            var hw = new HardwareSetup
            {
                Device = "BASCULA",
                ComNumber = GetSelectedComNumber(),
                BaudRateIndex = _cmbBaud.SelectedIndex,
                DataBitsIndex = _cmbDataBits.SelectedIndex,
                ParityIndex = _cmbParity.SelectedIndex
            };
            short actorId = _services.UsuarioActual?.Id ?? 0;
            await _services.Catalogs.SaveHardwareSetupAsync(hw, actorId);

            ConfiguracionSistema cfg = await _services.Catalogs.GetConfigAsync();
            cfg.VisorStx = (int)_numStx.Value;
            cfg.VisorPosData = (int)_numPos.Value;
            cfg.VisorLenData = (int)_numLen.Value;
            cfg.VLimit = (int)_numLimit.Value;
            cfg.VDelta = (int)_numDelta.Value;
            await _services.Catalogs.SaveConfigAsync(cfg, actorId);
            await _services.RefreshMetadataAsync();
            _saved = true;

            if (_services.AllowSerialOpen && !_services.TestMode)
            {
                if (!_services.Scale.TryOpenSerial(hw, _services.ConfigActual, out string? openErr))
                {
                    MessageBox.Show(
                        this,
                        $"Configuración guardada en BD, pero COM{hw.ComNumber} no pudo abrirse ahora:\r\n{openErr}\r\n\r\nEl visor operará en Modo Simulación hasta liberar/conectar el puerto.",
                        "Visor Guardado con Advertencia",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    Close();
                    return;
                }
            }

            MessageBox.Show(this, "Configuración de visor guardada y aplicada correctamente.", "Visor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        finally
        {
            _isSaving = false;
        }
    }
}

/// <summary>Configuración de filtros, límites y calibración por eje del pesaje dinámico MOP.</summary>
public sealed class DinamicoSetupForm : Form
{
    private readonly AppServices _services;
    private readonly NumericUpDown _numCutLeft = new();
    private readonly NumericUpDown _numCutRight = new();
    private readonly NumericUpDown _numFiltros = new();
    private readonly NumericUpDown _numUp = new();
    private readonly NumericUpDown _numDown = new();
    private readonly NumericUpDown _numUnder = new();
    private readonly NumericUpDown _numOver = new();
    private readonly NumericUpDown[] _offsets = new NumericUpDown[7];
    private readonly NumericUpDown[] _calibs = new NumericUpDown[7];
    private bool _isSaving;

    public DinamicoSetupForm(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Text = "Configuración Pesaje Dinámico MOP";
        AppTheme.ConfigureResponsiveDialog(this, 680, 505, 640, 468, resizable: true);
        BuildUi();
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, "Pesaje Dinámico MOP", LoadAsync);
    }

    private void BuildUi()
    {
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(12, 8, 16, 8)
        };
        var btnClose = new Button { Size = new Size(122, 36) };
        AppTheme.StyleSecondaryButton(btnClose, AppIcon.Cancel, "Cerrar", "Cerrar");
        btnClose.Click += (_, _) => Close();

        var btnSave = new Button { Size = new Size(134, 36) };
        AppTheme.StylePrimaryButton(btnSave, AppIcon.Save, "Guardar", "Guardar parámetros dinámicos");
        btnSave.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Guardar Pesaje Dinámico", SaveAsync);

        var btnReset = new Button { Size = new Size(164, 36) };
        AppTheme.StyleSecondaryButton(btnReset, AppIcon.Refresh, "Limpiar Offsets", "Reiniciar calibraciones y offsets a 0");
        btnReset.Click += (_, _) =>
        {
            for (int i = 0; i < 7; i++) { _calibs[i].Value = 0; _offsets[i].Value = 0; }
        };
        footer.Controls.AddRange([btnClose, btnSave, btnReset]);

        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14) };

        var g1 = new GroupBox { Text = "Cortes (%)", Location = new Point(16, 12), Size = new Size(202, 118), Font = AppTheme.FontBodyBold };
        AddN(g1, "Inicial (%)", _numCutLeft, 0, 45, 28);
        AddN(g1, "Final (%)", _numCutRight, 0, 45, 64);

        var g2 = new GroupBox { Text = "Filtros", Location = new Point(232, 12), Size = new Size(212, 118), Font = AppTheme.FontBodyBold };
        AddN(g2, "Nro Filtros", _numFiltros, 1, 500, 24);
        AddN(g2, "Hi Factor", _numUp, 0, 10, 52, decimals: 2);
        AddN(g2, "Low Factor", _numDown, 0, 10, 80, decimals: 2);

        var g3 = new GroupBox { Text = "Límites Disparo (kg)", Location = new Point(458, 12), Size = new Size(202, 118), Font = AppTheme.FontBodyBold };
        AddN(g3, "Inicial (Under)", _numUnder, 10, 5000, 28);
        AddN(g3, "Final (Over)", _numOver, 10, 5000, 64);

        var g4 = new GroupBox { Text = "Calibración y Offsets por Eje (Ejes 1 a 7)", Location = new Point(16, 142), Size = new Size(644, 242), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Font = AppTheme.FontBodyBold };
        for (int i = 0; i < 7; i++)
        {
            int y = 26 + i * 29;
            g4.Controls.Add(new Label { Text = $"Eje {i + 1}", Location = new Point(18, y + 3), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
            g4.Controls.Add(new Label { Text = "Calib:", Location = new Point(98, y + 3), AutoSize = true, Font = AppTheme.FontBody });
            _calibs[i] = new NumericUpDown { Location = new Point(150, y), Width = 130, Minimum = -10000, Maximum = 10000, Font = AppTheme.FontBody };
            g4.Controls.Add(new Label { Text = "Offset:", Location = new Point(320, y + 3), AutoSize = true, Font = AppTheme.FontBody });
            _offsets[i] = new NumericUpDown { Location = new Point(382, y), Width = 130, Minimum = -10000, Maximum = 10000, Font = AppTheme.FontBody };
            g4.Controls.AddRange([_calibs[i], _offsets[i]]);
        }

        body.Controls.AddRange([g1, g2, g3, g4]);
        Controls.AddRange([body, footer]);
    }

    private static void AddN(GroupBox grp, string lbl, NumericUpDown num, int min, int max, int y, int decimals = 0)
    {
        grp.Controls.Add(new Label { Text = lbl, Location = new Point(10, y + 3), AutoSize = true });
        num.Location = new Point(108, y);
        num.Width = 76;
        num.Minimum = min;
        num.Maximum = max;
        num.DecimalPlaces = decimals;
        if (decimals > 0) num.Increment = 0.1m;
        grp.Controls.Add(num);
    }

    private async Task LoadAsync()
    {
        ConfiguracionSistema c = await _services.Catalogs.GetConfigAsync();
        _numCutLeft.Value = Math.Clamp(c.VmopCutLeft, 0, 45);
        _numCutRight.Value = Math.Clamp(c.VmopCutRight, 0, 45);
        _numFiltros.Value = Math.Clamp(c.NroFiltros, 1, 500);
        _numUp.Value = (decimal)Math.Clamp(c.DstUpFactor, 0, 10);
        _numDown.Value = (decimal)Math.Clamp(c.DstDownFactor, 0, 10);
        _numUnder.Value = Math.Clamp(c.VmopUnder, 10, 5000);
        _numOver.Value = Math.Clamp(c.VmopOver, 10, 5000);
        for (int i = 0; i < 7; i++)
        {
            _calibs[i].Value = Math.Clamp(c.Calibraciones[i], -10000, 10000);
            _offsets[i].Value = Math.Clamp(c.Offsets[i], -10000, 10000);
        }
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ConfigurarPesajeDinamico))
        {
            MessageBox.Show(this, "No está autorizado para modificar el pesaje dinámico MOP.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _isSaving = true;
        try
        {
            ConfiguracionSistema c = await _services.Catalogs.GetConfigAsync();
            c.VmopCutLeft = (int)_numCutLeft.Value;
            c.VmopCutRight = (int)_numCutRight.Value;
            c.NroFiltros = (int)_numFiltros.Value;
            c.DstUpFactor = (double)_numUp.Value;
            c.DstDownFactor = (double)_numDown.Value;
            c.VmopUnder = (int)_numUnder.Value;
            c.VmopOver = (int)_numOver.Value;
            for (int i = 0; i < 7; i++)
            {
                c.Calibraciones[i] = (int)_calibs[i].Value;
                c.Offsets[i] = (int)_offsets[i].Value;
            }
            await _services.Catalogs.SaveConfigAsync(c, _services.UsuarioActual?.Id ?? 0);
            await _services.RefreshMetadataAsync();
            MessageBox.Show(this, "Parámetros dinámicos guardados correctamente.", "Pesaje Dinámico", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        finally
        {
            _isSaving = false;
        }
    }
}

/// <summary>Parámetros generales de la instalación, folios, impresora y báscula.</summary>
public sealed class InstalacionForm : Form
{
    private readonly AppServices _services;
    private readonly TextBox _txtEmpresa = new();
    private readonly TextBox _txtRut = new();
    private readonly TextBox _txtDir = new();
    private readonly TextBox _txtDescripBasc = new();
    private readonly TextBox _txtNroInst = new();
    private readonly NumericUpDown _numFolio = new();
    private readonly NumericUpDown _numFolioMop = new();
    private readonly NumericUpDown _numCopias = new();
    private readonly NumericUpDown _numPorcTara = new();
    private readonly NumericUpDown _numCeroKg = new();
    private readonly CheckBox _chkCero = new();
    private readonly CheckBox _chkConfirmPrint = new();
    private readonly ComboBox _cmbPrinter = new();
    private readonly ComboBox _cmbTipoCarga = new();
    private bool _isSaving;

    public InstalacionForm(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Text = "Parámetros de Instalación";
        AppTheme.ConfigureResponsiveDialog(this, 690, 515, 640, 460, resizable: true);
        BuildUi();
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, "Parámetros de Instalación", LoadAsync);
    }

    private void BuildUi()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 42 };
        header.Paint += (_, e) => AppTheme.PaintTealGradient(e.Graphics, header.ClientRectangle);
        header.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 0, 14, 0),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = AppTheme.FontBodyBold,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Parámetros Generales de Instalación, Folios, Báscula e Impresora"
        });

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(12, 8, 16, 8)
        };
        var btnClose = new Button { Size = new Size(122, 36) };
        AppTheme.StyleSecondaryButton(btnClose, AppIcon.Cancel, "Cerrar", "Cerrar");
        btnClose.Click += (_, _) => Close();

        var btnSave = new Button { Size = new Size(128, 36) };
        AppTheme.StylePrimaryButton(btnSave, AppIcon.Save, "Guardar", "Guardar parámetros de instalación");
        btnSave.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Guardar Parámetros de Instalación", SaveAsync);

        var btnTestTicket = new Button { Size = new Size(192, 36) };
        AppTheme.StyleSecondaryButton(btnTestTicket, AppIcon.Print, "Imprimir Test Ticket", "Generar ticket de prueba");
        btnTestTicket.Click += (_, _) =>
        {
            var sample = new Pesaje
            {
                FolioPesaje = 999999,
                Patente = "TEST00",
                NombreCliente = "PRUEBA DE SISTEMA",
                NombreProducto = "TICKET DE VERIFICACION",
                Bruto = 25000,
                Tara = 10000,
                Neto = 15000,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                FechaSalida = DateTime.Today,
                HoraSalida = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            };
            using PrintDocument doc = TicketPrinterService.CreateCommercialTicketDocument(sample, _services.BasculaActual, _services.ConfigActual);
            using var prev = new PrintPreviewDialog { Document = doc, Width = 780, Height = 580 };
            prev.ShowDialog(this);
        };
        footer.Controls.AddRange([btnClose, btnSave, btnTestTicket]);

        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(6) };

        AddT(body, "Razón Social", _txtEmpresa, 14, 440);
        AddT(body, "RUT Empresa", _txtRut, 48, 160);
        AddT(body, "Dirección Planta", _txtDir, 82, 440);
        AddT(body, "Nombre Báscula", _txtDescripBasc, 116, 260);
        AddT(body, "Nro. Instalación", _txtNroInst, 150, 100);

        AddN(body, "Folio Pesaje Sig.", _numFolio, 1, 99_999_999, 184, 160);
        AddN(body, "Folio MOP Sig.", _numFolioMop, 1, 99_999_999, 184, 430);
        AddN(body, "Copias Ticket", _numCopias, 1, 10, 220, 160);
        AddN(body, "Tolerancia Tara %", _numPorcTara, 0, 100, 220, 430);
        AddN(body, "Banda Cero (kg)", _numCeroKg, 0, 1000, 256, 160);

        _chkCero.Text = "Exigir báscula en cero entre pesajes";
        _chkCero.Location = new Point(300, 258);
        _chkCero.AutoSize = true;

        _chkConfirmPrint.Text = "Confirmar antes de imprimir ticket";
        _chkConfirmPrint.Location = new Point(160, 290);
        _chkConfirmPrint.AutoSize = true;

        body.Controls.Add(new Label { Text = "Impresora Tickets", Location = new Point(22, 322), AutoSize = true });
        _cmbPrinter.Location = new Point(160, 320);
        _cmbPrinter.Width = 440;
        _cmbPrinter.DropDownStyle = ComboBoxStyle.DropDownList;
        foreach (string p in PrinterSettings.InstalledPrinters)
        {
            _cmbPrinter.Items.Add(p);
        }

        body.Controls.Add(new Label { Text = "Tipo Carga Defecto", Location = new Point(22, 356), AutoSize = true });
        _cmbTipoCarga.Location = new Point(160, 354);
        _cmbTipoCarga.Width = 300;
        _cmbTipoCarga.DropDownStyle = ComboBoxStyle.DropDownList;

        body.Controls.AddRange([_chkCero, _chkConfirmPrint, _cmbPrinter, _cmbTipoCarga]);
        Controls.AddRange([body, footer, header]);
    }

    private static void AddT(Panel host, string lbl, TextBox tb, int y, int width)
    {
        host.Controls.Add(new Label { Text = lbl, Location = new Point(22, y + 3), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        tb.Location = new Point(160, y);
        tb.Width = width;
        host.Controls.Add(tb);
    }

    private static void AddN(Panel host, string lbl, NumericUpDown n, int min, int max, int y, int x)
    {
        host.Controls.Add(new Label { Text = lbl, Location = new Point(x - 138, y + 3), AutoSize = true });
        n.Location = new Point(x, y);
        n.Width = 110;
        n.Minimum = min;
        n.Maximum = max;
        host.Controls.Add(n);
    }

    private async Task LoadAsync()
    {
        var caps = await _services.SessionFactory.GetCapabilitiesAsync();
        _txtEmpresa.MaxLength = caps.BasculaNombreMaxLength;
        _txtRut.MaxLength = caps.BasculaRutMaxLength;
        _txtDir.MaxLength = caps.BasculaDireccionMaxLength;
        _txtDescripBasc.MaxLength = caps.BasculaDescripMaxLength;
        _txtNroInst.MaxLength = caps.BasculaNroInstMaxLength;

        BasculaInfo b = await _services.Catalogs.GetBasculaAsync(1);
        ConfiguracionSistema c = await _services.Catalogs.GetConfigAsync();
        FoliosSistema f = await _services.Catalogs.GetFoliosAsync();
        List<TipoCarga> tc = await _services.Catalogs.GetTiposCargaAsync();

        _txtEmpresa.Text = b.NombreEmpresa;
        _txtRut.Text = b.Rut;
        _txtDir.Text = b.Direccion;
        _txtDescripBasc.Text = b.Descripcion;
        _txtNroInst.Text = b.NroInstalacion;

        _numFolio.Value = Math.Clamp(f.FolioPesaje, 1, 99_999_999);
        _numFolioMop.Value = Math.Clamp(b.FolioPesajeMop, 1, 99_999_999);
        _numCopias.Value = Math.Clamp(c.NroCopiasTicket, 1, 10);
        _numPorcTara.Value = Math.Clamp(c.PorcentajeTara, 0, 100);
        _numCeroKg.Value = Math.Clamp(c.CeroBasculaKg, 0, 1000);
        _chkCero.Checked = c.BasculaEnCeroActivo;
        _chkConfirmPrint.Checked = c.ConfirmarImpresionTicket;

        if (_cmbPrinter.Items.Count > 0)
        {
            _cmbPrinter.SelectedIndex = Math.Clamp(c.PrintIndexTicket, 0, _cmbPrinter.Items.Count - 1);
        }

        _cmbTipoCarga.DataSource = tc;
        _cmbTipoCarga.DisplayMember = nameof(TipoCarga.Descripcion);
        _cmbTipoCarga.ValueMember = nameof(TipoCarga.Codigo);
        TipoCarga? norm = tc.FirstOrDefault(x => x.Normal == 1);
        if (norm is not null) _cmbTipoCarga.SelectedItem = norm;
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ConfigurarInstalacion))
        {
            MessageBox.Show(this, "No está autorizado para modificar parámetros de instalación.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _isSaving = true;
        try
        {
            short actorId = _services.UsuarioActual?.Id ?? 0;
            BasculaInfo b = await _services.Catalogs.GetBasculaAsync(1);
            b.NombreEmpresa = _txtEmpresa.Text.Trim();
            b.Rut = _txtRut.Text.Trim();
            b.Direccion = _txtDir.Text.Trim();
            b.Descripcion = _txtDescripBasc.Text.Trim();
            b.NroInstalacion = _txtNroInst.Text.Trim();
            b.FolioPesajeMop = (int)_numFolioMop.Value;
            await _services.Catalogs.SaveBasculaAsync(b, actorId);

            ConfiguracionSistema c = await _services.Catalogs.GetConfigAsync();
            c.NroCopiasTicket = (int)_numCopias.Value;
            c.PorcentajeTara = (int)_numPorcTara.Value;
            c.CeroBasculaKg = (int)_numCeroKg.Value;
            c.BasculaEnCeroActivo = _chkCero.Checked;
            c.ConfirmarImpresionTicket = _chkConfirmPrint.Checked;
            if (_cmbPrinter.SelectedIndex >= 0) c.PrintIndexTicket = _cmbPrinter.SelectedIndex;
            await _services.Catalogs.SaveConfigAsync(c, actorId);

            FoliosSistema f = await _services.Catalogs.GetFoliosAsync();
            f.FolioPesaje = (int)_numFolio.Value;
            f.FolioPesajeMop = (int)_numFolioMop.Value;
            await _services.Catalogs.SaveFoliosAsync(f, actorId);

            if (_cmbTipoCarga.SelectedItem is TipoCarga tc)
            {
                await _services.Catalogs.SaveTipoCargaNormalAsync(tc.Codigo);
            }

            await _services.RefreshMetadataAsync();
            MessageBox.Show(this, "Parámetros guardados correctamente.", "Instalación", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        finally
        {
            _isSaving = false;
        }
    }
}

