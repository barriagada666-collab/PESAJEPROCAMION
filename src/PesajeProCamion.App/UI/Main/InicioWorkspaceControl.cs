using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Dialogs;
using PesajeProCamion.App.UI.Management;
using PesajeProCamion.App.UI.Theme;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;
using PesajeProCamion.Domain.Services;

namespace PesajeProCamion.App.UI.Main;

/// <summary>
/// Panel general de Inicio: resumen operativo del día, indicadores KPI en tiempo real,
/// accesos rápidos por rol, vehículos en tránsito y últimas operaciones.
/// </summary>
public sealed class InicioWorkspaceControl : UserControl
{
    private readonly AppServices _services;
    private readonly Action<int> _navigateTab;
    private readonly Func<Task> _openMopAsync;
    private readonly Func<Task> _openNewTicketAsync;
    private readonly Func<Task> _openDbConfigAsync;
    private readonly ToolTip _tt = new();

    private readonly Label _lblBannerSub = new();
    private readonly Label[] _kpiValues = new Label[5];
    private readonly Label[] _kpiSubs = new Label[5];
    private readonly DataGridView _gridTransito = new();
    private readonly DataGridView _gridRecientes = new();

    private readonly Button _btnGoPesaje = new();
    private readonly Button _btnGoMop = new();
    private readonly Button _btnNewTicket = new();
    private readonly Button _btnGoGestion = new();
    private readonly Button _btnGoInformes = new();
    private readonly Button _btnRefresh = new();

    public InicioWorkspaceControl(
        AppServices services,
        Action<int> navigateTab,
        Func<Task> openMopAsync,
        Func<Task> openNewTicketAsync,
        Func<Task> openDbConfigAsync)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(navigateTab);
        ArgumentNullException.ThrowIfNull(openMopAsync);
        ArgumentNullException.ThrowIfNull(openNewTicketAsync);
        ArgumentNullException.ThrowIfNull(openDbConfigAsync);

        _services = services;
        _navigateTab = navigateTab;
        _openMopAsync = openMopAsync;
        _openNewTicketAsync = openNewTicketAsync;
        _openDbConfigAsync = openDbConfigAsync;

        Dock = DockStyle.Fill;
        BackColor = AppTheme.BackgroundLight;
        BuildUi();
        ApplyPermissions();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tt.Dispose();
        }
        base.Dispose(disposing);
    }

    public void ApplyPermissions()
    {
        Usuario? u = _services.UsuarioActual;
        bool canPesaje = PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarPesaje);
        bool canGestion = PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarGestion);
        bool canAdd = PermissionService.EstaAutorizado(u, AccionAutorizacion.AgregarRegistro);

        _btnGoPesaje.Enabled = canPesaje;
        _btnGoMop.Enabled = canPesaje && canAdd;
        _btnNewTicket.Enabled = canGestion && canAdd;
        _btnGoGestion.Enabled = canGestion;
        _btnGoInformes.Enabled = canGestion;

        string empresa = string.IsNullOrWhiteSpace(_services.BasculaActual.NombreEmpresa)
            ? "PesajeProCamion"
            : _services.BasculaActual.NombreEmpresa;
        string userLabel = u is null ? "-" : $"{u.Nombre} ({PermissionService.DescribirPerfil(u.Perfil)})";
        _lblBannerSub.Text =
            $"{empresa}  |  Servidor: {_services.DatabaseSettings.DataSource}:{_services.DatabaseSettings.Port}  |  Usuario: {userLabel}";
    }

    public async Task RefreshAsync()
    {
        ApplyPermissions();

        List<Pesaje> todayTickets = await _services.Weighing.QueryPesajesAsync(
            DateTime.Today,
            DateTime.Today,
            incluirAnulados: false,
            maxRows: 5000);
        List<RegistroTransito> transitos = await _services.Weighing.GetTransitoAsync();
        List<PesajeMop> mopToday = await _services.Mop.GetPesajesMopAsync(DateTime.Today, DateTime.Today);

        AnalyticsResult analytics = AnalyticsCalculator.FilterAndAnalyze(todayTickets);
        ReportKpiSummary kpi = analytics.Kpis;
        int mopExcedidos = mopToday.Count(m => m.Estado == EstadoNormaMop.FueraDeNorma);

        _kpiValues[0].Text = $"{kpi.TotalTickets:N0}";
        _kpiSubs[0].Text = $"{kpi.TotalNetoKg:N0} kg ({kpi.ToneladasNetas:N2} t)";

        _kpiValues[1].Text = $"{transitos.Count:N0}";
        _kpiSubs[1].Text = transitos.Count > 0 ? $"Bruto ingreso: {transitos.Sum(t => (long)t.Bruto):N0} kg" : "Sin camiones pendientes";

        _kpiValues[2].Text = $"{kpi.RecepcionesCount} R / {kpi.DespachosCount} D";
        _kpiSubs[2].Text = $"{kpi.CantidadVehiculosUnicos:N0} patentes distintas";

        _kpiValues[3].Text = $"{mopToday.Count:N0}";
        _kpiSubs[3].Text = mopExcedidos > 0 ? $"{mopExcedidos} con sobrepeso" : "100% dentro de norma";

        _kpiValues[4].Text = $"{kpi.TotalFardos:N0}";
        _kpiSubs[4].Text = kpi.TotalFardos > 0 ? "Fardos registrados hoy" : "Sin fardos registrados";

        _gridTransito.Rows.Clear();
        foreach (RegistroTransito tr in transitos.OrderByDescending(t => t.FolioPesaje))
        {
            int idx = _gridTransito.Rows.Add(
                TicketCustomizationHelper.FormatFolioHeader(tr.FolioPesaje),
                tr.Patente,
                string.IsNullOrWhiteSpace(tr.NombreCliente) ? tr.Cliente : tr.NombreCliente,
                string.IsNullOrWhiteSpace(tr.NombreProducto) ? tr.Producto : tr.NombreProducto,
                $"{Math.Max(tr.Bruto, tr.Tara):N0}",
                tr.HoraIngreso);
            _gridTransito.Rows[idx].Tag = tr;
        }

        _gridRecientes.Rows.Clear();
        foreach (Pesaje p in todayTickets.OrderByDescending(p => p.FolioPesaje).Take(25))
        {
            int idx = _gridRecientes.Rows.Add(
                TicketCustomizationHelper.FormatFolioHeader(p.FolioPesaje),
                string.IsNullOrWhiteSpace(p.HoraSalida) ? p.HoraIngreso : p.HoraSalida,
                TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje),
                p.Patente,
                string.IsNullOrWhiteSpace(p.NombreCliente) ? p.Cliente : p.NombreCliente,
                $"{p.Neto:N0}");
            _gridRecientes.Rows[idx].Tag = p;
        }
    }

    private void BuildUi()
    {
        // 1. Banner de bienvenida corporativo
        var banner = new Panel { Dock = DockStyle.Top, Height = 68, Padding = new Padding(14, 8, 14, 8) };
        banner.Paint += (_, e) => AppTheme.PaintTealGradient(e.Graphics, banner.ClientRectangle);

        var picLogo = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 104,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.White,
            Padding = new Padding(4),
            Image = IconCatalog.GetCorporateLogo() ?? IconCatalog.RenderTruckBadge(96, 48)
        };

        var titleHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(14, 2, 10, 2) };
        var lblWelcome = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = AppTheme.FontTitle,
            Text = $"Resumen Operativo Diario — {DateTime.Today:dd 'de' MMMM yyyy}"
        };
        _lblBannerSub.Dock = DockStyle.Fill;
        _lblBannerSub.ForeColor = AppTheme.GoldAccent;
        _lblBannerSub.BackColor = Color.Transparent;
        _lblBannerSub.Font = AppTheme.FontBodyBold;
        _lblBannerSub.TextAlign = ContentAlignment.MiddleLeft;
        titleHost.Controls.AddRange([_lblBannerSub, lblWelcome]);

        var rightBanner = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 196,
            BackColor = Color.Transparent,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 8, 0, 0)
        };
        var btnDbQuick = new Button { Size = new Size(184, 34) };
        AppTheme.StyleSecondaryButton(btnDbQuick, AppIcon.Database, "Servidor BD...", "Configurar o probar conexión Firebird", AppTheme.GoldAccent, _tt);
        btnDbQuick.BackColor = AppTheme.TealDeep;
        btnDbQuick.ForeColor = Color.White;
        btnDbQuick.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Servidor Firebird", _openDbConfigAsync);
        rightBanner.Controls.Add(btnDbQuick);

        banner.Controls.AddRange([titleHost, rightBanner, picLogo]);

        // 2. Bandas de Tarjetas KPI del Día
        var kpiHost = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 82,
            ColumnCount = 5,
            RowCount = 1,
            Padding = new Padding(10, 8, 10, 4),
            BackColor = AppTheme.BackgroundLight
        };
        for (int i = 0; i < 5; i++)
        {
            kpiHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        }
        kpiHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        (string Title, Color Accent)[] kpiDefs =
        [
            ("PESAJES FINALIZADOS HOY", AppTheme.NavyPrimary),
            ("CAMIONES EN TRÁNSITO", AppTheme.AccentAmber),
            ("RECEPCIÓN / DESPACHO", AppTheme.AccentEmerald),
            ("CONTROL EJES M.O.P. HOY", AppTheme.NavyDark),
            ("FARDOS REGISTRADOS HOY", AppTheme.GoldAccent)
        ];

        for (int i = 0; i < 5; i++)
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                BackColor = AppTheme.SurfaceCard,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10, 6, 8, 4)
            };
            var stripe = new Panel { Dock = DockStyle.Left, Width = 5, BackColor = kpiDefs[i].Accent };
            var lblTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 16,
                Text = kpiDefs[i].Title,
                Font = AppTheme.FontKpiTitle,
                ForeColor = AppTheme.TextMuted
            };
            _kpiValues[i] = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Text = "0",
                Font = AppTheme.FontKpiValue,
                ForeColor = AppTheme.NavyDark
            };
            _kpiSubs[i] = new Label
            {
                Dock = DockStyle.Fill,
                Text = "-",
                Font = AppTheme.FontKpiSub,
                ForeColor = AppTheme.TextMuted
            };
            card.Controls.AddRange([_kpiSubs[i], _kpiValues[i], lblTitle, stripe]);
            kpiHost.Controls.Add(card, i, 0);
        }

        // 3. Barra de Accesos Rápidos
        var actionsBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(12, 8, 12, 8),
            WrapContents = false,
            AutoScroll = true
        };
        AppTheme.StylePrimaryButton(_btnGoPesaje, AppIcon.Scale, "Ir a Romana / Nuevo Pesaje", "Abrir módulo principal de pesaje comercial", _tt);
        _btnGoPesaje.Size = new Size(216, 34);
        _btnGoPesaje.Click += (_, _) => _navigateTab(1);

        AppTheme.StyleSecondaryButton(_btnGoMop, AppIcon.AxleMop, "Pesaje Ejes M.O.P.", "Abrir control de pesaje por ejes D.S. 158/181", AppTheme.NavyPrimary, _tt);
        _btnGoMop.Size = new Size(168, 34);
        _btnGoMop.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Pesaje Ejes MOP", _openMopAsync);

        AppTheme.StyleSecondaryButton(_btnNewTicket, AppIcon.Add, "Nuevo Ticket Manual", "Crear ticket manual o en proceso sin colisión de folio", AppTheme.AccentEmerald, _tt);
        _btnNewTicket.Size = new Size(180, 34);
        _btnNewTicket.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Nuevo Ticket", _openNewTicketAsync);

        AppTheme.StyleSecondaryButton(_btnGoGestion, AppIcon.List, "Administrar Tickets", "Abrir CRUD completo, impresión y división de tickets", AppTheme.NavyDark, _tt);
        _btnGoGestion.Size = new Size(172, 34);
        _btnGoGestion.Click += (_, _) => _navigateTab(2);

        AppTheme.StyleSecondaryButton(_btnGoInformes, AppIcon.Chart, "Centro de Informes BI", "Abrir análisis KPI, gráficos y exportaciones PDF/XLSX", AppTheme.NavyPrimary, _tt);
        _btnGoInformes.Size = new Size(188, 34);
        _btnGoInformes.Click += (_, _) => _navigateTab(3);

        AppTheme.StyleSecondaryButton(_btnRefresh, AppIcon.Refresh, "Actualizar", "Actualizar KPIs y operaciones recientes del día", null, _tt);
        _btnRefresh.Size = new Size(124, 34);
        _btnRefresh.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, "Actualizar Inicio", RefreshAsync);

        actionsBar.Controls.AddRange([_btnGoPesaje, _btnGoMop, _btnNewTicket, _btnGoGestion, _btnGoInformes, _btnRefresh]);

        // 4. Split Inferior: En Tránsito vs Últimas Operaciones Hoy
        var split = new SplitContainer
        {
            Size = new Size(980, 380),
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            Panel1MinSize = 280,
            Panel2MinSize = 320,
            SplitterDistance = 450,
            BackColor = AppTheme.BorderSubtle
        };

        var leftCard = BuildGridCard("Camiones en Tránsito (En Proceso de 2° Pesaje)", _gridTransito);
        _gridTransito.Columns.AddRange([
            new DataGridViewTextBoxColumn { HeaderText = "N° Folio", FillWeight = 85 },
            new DataGridViewTextBoxColumn { HeaderText = "Patente", FillWeight = 72 },
            new DataGridViewTextBoxColumn { HeaderText = "Cliente", FillWeight = 135 },
            new DataGridViewTextBoxColumn { HeaderText = "Producto", FillWeight = 135 },
            new DataGridViewTextBoxColumn { HeaderText = "Ingreso (kg)", FillWeight = 80 },
            new DataGridViewTextBoxColumn { HeaderText = "Hora", FillWeight = 55 }
        ]);
        _gridTransito.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenSelectedTransitViewer(); };
        UniversalContextMenuService.AttachToGrid(
            _gridTransito,
            () => _services.UsuarioActual,
            customActions:
            [
                new ContextActionSpec
                {
                    Text = "Visualizar Ticket en Proceso...",
                    Icon = AppIcon.ViewTicket,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 10,
                    RequiresRow = true,
                    IsVisible = sel => sel is RegistroTransito,
                    ExecuteAsync = _ => { OpenSelectedTransitViewer(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Completar Salida en Romana",
                    Icon = AppIcon.Scale,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 10,
                    RequiresRow = true,
                    RequiredPermission = AccionAutorizacion.IngresarPesaje,
                    IsVisible = sel => sel is RegistroTransito,
                    ExecuteAsync = _ => { _navigateTab(1); return Task.CompletedTask; }
                }
            ],
            exportTitle: "VEHÍCULOS EN TRÁNSITO ACTUALES",
            sheetName: "Transito_Inicio",
            refreshAsync: RefreshAsync);
        split.Panel1.Controls.Add(leftCard);

        var rightCard = BuildGridCard("Últimas Operaciones Finalizadas Hoy", _gridRecientes);
        _gridRecientes.Columns.AddRange([
            new DataGridViewTextBoxColumn { HeaderText = "N° Folio", FillWeight = 85 },
            new DataGridViewTextBoxColumn { HeaderText = "Hora", FillWeight = 55 },
            new DataGridViewTextBoxColumn { HeaderText = "Tipo", FillWeight = 85 },
            new DataGridViewTextBoxColumn { HeaderText = "Patente", FillWeight = 72 },
            new DataGridViewTextBoxColumn { HeaderText = "Cliente", FillWeight = 140 },
            new DataGridViewTextBoxColumn { HeaderText = "Neto (kg)", FillWeight = 80 }
        ]);
        _gridRecientes.CellDoubleClick += async (_, e) => { if (e.RowIndex >= 0) await OpenSelectedRecentViewerAsync(); };
        UniversalContextMenuService.AttachToGrid(
            _gridRecientes,
            () => _services.UsuarioActual,
            customActions:
            [
                new ContextActionSpec
                {
                    Text = "Visualizar Ticket...",
                    Icon = AppIcon.ViewTicket,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 10,
                    RequiresRow = true,
                    IsVisible = sel => sel is Pesaje,
                    ExecuteAsync = _ => OpenSelectedRecentViewerAsync()
                },
                new ContextActionSpec
                {
                    Text = "Ir a Administración de Tickets",
                    Icon = AppIcon.List,
                    IconTint = AppTheme.NavyDark,
                    Group = 20,
                    RequiredPermission = AccionAutorizacion.IngresarGestion,
                    ExecuteAsync = _ => { _navigateTab(2); return Task.CompletedTask; }
                }
            ],
            exportTitle: "ÚLTIMAS OPERACIONES DE PESAJE HOY",
            sheetName: "Recientes_Inicio",
            refreshAsync: RefreshAsync);
        split.Panel2.Controls.Add(rightCard);

        Controls.AddRange([split, actionsBar, kpiHost, banner]);
    }

    private static Panel BuildGridCard(string title, DataGridView grid)
    {
        var card = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.SurfaceCard, Padding = new Padding(8) };
        var lbl = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            Text = title,
            Font = AppTheme.FontBodyBoldLarge,
            ForeColor = AppTheme.NavyDark,
            TextAlign = ContentAlignment.MiddleLeft
        };
        AppTheme.StyleDataGrid(grid);
        grid.Dock = DockStyle.Fill;
        card.Controls.AddRange([grid, lbl]);
        return card;
    }

    private void OpenSelectedTransitViewer()
    {
        if (_gridTransito.CurrentRow?.Tag is not RegistroTransito tr)
        {
            return;
        }
        using var dlg = new TicketViewerDialog(_services, TicketEditorDialog.ToPesajeView(tr), isEnProceso: true);
        dlg.ShowDialog(this);
    }

    private async Task OpenSelectedRecentViewerAsync()
    {
        if (_gridRecientes.CurrentRow?.Tag is not Pesaje p)
        {
            return;
        }
        using var dlg = new TicketViewerDialog(_services, p, isEnProceso: false);
        if (dlg.ShowDialog(this) == DialogResult.OK || dlg.Modified)
        {
            await RefreshAsync();
        }
    }
}
