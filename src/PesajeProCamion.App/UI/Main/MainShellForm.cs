using System.Drawing;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Catalogs;
using PesajeProCamion.App.UI.Dialogs;
using PesajeProCamion.App.UI.Management;
using PesajeProCamion.App.UI.Theme;
using PesajeProCamion.App.UI.Weighing;
using PesajeProCamion.Domain.Diagnostics;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;
using PesajeProCamion.Hardware.Scale;

namespace PesajeProCamion.App.UI.Main;

/// <summary>
/// Ventana principal corporativa Petrol Teal + Logo Cambiaso, con acceso directo a
/// Configurar Servidor BD, Visor de Logs de Errores, Pesaje Comercial/MOP, Gestión e Informes.
/// </summary>
public sealed class MainShellForm : Form
{
    private readonly AppServices _services;
    private readonly int _initialModule;
    private readonly MenuStrip _menu = new();
    private readonly TabControl _tabs = new();
    private readonly InicioWorkspaceControl _inicioTab;
    private readonly PesajeWorkspaceControl _pesajeTab;
    private readonly GestionPesajesControl _gestionTab;
    private readonly ReportsWorkspaceControl _reportsTab;
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _lblConn = new();
    private readonly ToolStripStatusLabel _lblUser = new();
    private readonly ToolStripStatusLabel _lblProfile = new();
    private readonly ToolStripStatusLabel _lblCom = new();

    private ToolStripMenuItem? _mPesajeRoot;
    private ToolStripMenuItem? _mInformesRoot;
    private ToolStripMenuItem? _mInformesAudit;
    private ToolStripMenuItem? _mInformesLogsAcceso;
    private ToolStripMenuItem? _mAdminRoot;
    private ToolStripMenuItem? _mAdminUsuarios;
    private ToolStripMenuItem? _mConfigRoot;

    public MainShellForm(AppServices services, int initialModule = 0)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _initialModule = initialModule;

        _pesajeTab = new PesajeWorkspaceControl(services);
        _gestionTab = new GestionPesajesControl(services);
        _reportsTab = new ReportsWorkspaceControl(services);
        _inicioTab = new InicioWorkspaceControl(
            services,
            navigateTab: SelectTab,
            openMopAsync: OpenPesajeMopAsync,
            openNewTicketAsync: CreateManualTicketAsync,
            openDbConfigAsync: OpenDbConfigAsync);

        Text = $"PesajeProCamion {AppVersionInfo.Tag} — Sistema Integral de Pesaje y Gestión";
        WindowState = FormWindowState.Maximized;
        MinimumSize = new Size(1024, 700);
        KeyPreview = true;
        BackColor = AppTheme.BackgroundLight;
        AppTheme.ApplyFormIcon(this);

        BuildMenu();
        BuildTabs();
        BuildStatusBar();
        ApplyRolePermissions();

        _services.Scale.ReadingReceived += OnScaleStatusReceived;
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, "Inicio", InitializeShellAsync);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F1)
        {
            e.Handled = true;
            using var help = new ManualHelpDialog();
            help.ShowDialog(this);
            return;
        }
        if (e.KeyCode == Keys.F2)
        {
            e.Handled = true;
            SelectTab(1);
            return;
        }
        if (e.KeyCode == Keys.F3)
        {
            e.Handled = true;
            SelectTab(2);
            return;
        }
        if (e.KeyCode == Keys.F4)
        {
            e.Handled = true;
            SelectTab(3);
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _services.Scale.AttachWindowHandle(Handle);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _services.Scale.DetachWindowHandle();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (_services.Scale.HandleWindowMessage(m.Msg, m.WParam, m.LParam, out IntPtr result))
        {
            m.Result = result;
            if (!IsDisposed && IsHandleCreated)
            {
                BeginInvoke(UpdateStatusBar);
            }
            return;
        }
        base.WndProc(ref m);
    }

    private void OnScaleStatusReceived(object? sender, ScaleReadingEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }
        if (!e.CommError && string.Equals(_lblCom.Text, _services.Scale.StatusDescription, StringComparison.Ordinal))
        {
            return;
        }
        BeginInvoke(UpdateStatusBar);
    }

    private void BuildMenu()
    {
        _menu.Renderer = AppTheme.CreateMenuRenderer();
        _menu.ForeColor = Color.White;
        _menu.Font = AppTheme.FontBodyBold;
        _menu.Padding = new Padding(8, 5, 8, 5);

        // 1. INICIO
        var mInicio = new ToolStripMenuItem("Inicio");
        mInicio.DropDownItems.Add(MakeMenuItem("Panel General y Resumen del Día", AppIcon.Info, () => SelectTab(0)));
        mInicio.DropDownItems.Add(MakeAsyncMenuItem("Actualizar Resumen Diario", AppIcon.Refresh, () => _inicioTab.RefreshAsync(), "Actualizar Inicio"));
        mInicio.DropDownItems.Add(new ToolStripSeparator());
        mInicio.DropDownItems.Add(MakeAsyncMenuItem("Cambiar Mi Contraseña...", AppIcon.Key, ChangeOwnPasswordAsync, "Cambiar Contraseña"));
        mInicio.DropDownItems.Add(MakeAsyncMenuItem("Cambiar Usuario...", AppIcon.Lock, SwitchUserAsync, "Cambiar Usuario"));
        mInicio.DropDownItems.Add(new ToolStripSeparator());
        mInicio.DropDownItems.Add(MakeMenuItem("Salir", AppIcon.Power, Close));

        // 2. PESAJE
        _mPesajeRoot = new ToolStripMenuItem("Pesaje");
        _mPesajeRoot.DropDownItems.Add(MakeMenuItem("Módulo Báscula / Nuevo Pesaje (F2)", AppIcon.Scale, () => SelectTab(1)));
        _mPesajeRoot.DropDownItems.Add(MakeMenuItem("Camiones en Tránsito", AppIcon.Truck, () => SelectTab(0)));
        _mPesajeRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesaje por Ejes M.O.P.", AppIcon.AxleMop, OpenPesajeMopAsync, "Pesaje M.O.P."));
        _mPesajeRoot.DropDownItems.Add(new ToolStripSeparator());
        _mPesajeRoot.DropDownItems.Add(MakeAsyncMenuItem("Crear Nuevo Ticket Manual...", AppIcon.Add, CreateManualTicketAsync, "Nuevo Ticket"));
        _mPesajeRoot.DropDownItems.Add(MakeMenuItem("Administración de Tickets y Folios (F3)", AppIcon.List, () => SelectTab(2)));
        _mPesajeRoot.DropDownItems.Add(MakeAsyncMenuItem("Buscar Ticket por N° Folio...", AppIcon.Search, OpenSearchByFolioAsync, "Buscar Folio"));

        // 3. INFORMES
        _mInformesRoot = new ToolStripMenuItem("Informes");
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Centro de Informes BI (KPI y Gráficos) (F4)", AppIcon.Chart, () => OpenReportAsync("BI_PANEL"), "Centro de Informes BI"));
        _mInformesRoot.DropDownItems.Add(new ToolStripSeparator());
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Resumen General de Pesajes", AppIcon.List, () => OpenReportAsync("RESUMEN_GEN"), "Informe Resumen"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Detalle de Tickets Filtrados", AppIcon.ViewTicket, () => OpenReportAsync("DETALLE_TICKETS"), "Detalle Tickets"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesajes por Patente", AppIcon.Truck, () => OpenReportAsync("POR_PATENTE"), "Pesajes Patente"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesajes por Cliente", AppIcon.Client, () => OpenReportAsync("POR_CLIENTE"), "Pesajes Cliente"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesajes por Proveedor / Origen", AppIcon.Origin, () => OpenReportAsync("POR_PROVEEDOR"), "Pesajes Proveedor"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesajes por Producto", AppIcon.Product, () => OpenReportAsync("POR_PRODUCTO"), "Pesajes Producto"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Pesajes por Transportista", AppIcon.Carrier, () => OpenReportAsync("POR_TRANSP"), "Pesajes Transportista"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Control de Fardos", AppIcon.List, () => OpenReportAsync("FARDOS"), "Control de Fardos"));
        _mInformesRoot.DropDownItems.Add(MakeAsyncMenuItem("Control de Ejes M.O.P.", AppIcon.AxleMop, () => OpenReportAsync("EJES_MOP"), "Control de Ejes MOP"));
        _mInformesRoot.DropDownItems.Add(new ToolStripSeparator());
        _mInformesAudit = MakeAsyncMenuItem("Histórico de Auditoría y Modificaciones", AppIcon.Audit, () => OpenReportAsync("AUDITORIA"), "Auditoría");
        _mInformesLogsAcceso = MakeAsyncMenuItem("Logs de Ingreso de Usuarios", AppIcon.User, () => OpenReportAsync("LOGS_ACCESO"), "Logs Acceso");
        _mInformesRoot.DropDownItems.AddRange([_mInformesAudit, _mInformesLogsAcceso]);

        // 4. ADMINISTRACIÓN
        _mAdminRoot = new ToolStripMenuItem("Administración");
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Camiones", AppIcon.Truck, () => ShowCatalog(() => new CamionesForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Clientes", AppIcon.Client, () => ShowCatalog(() => new ClientesForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Productos", AppIcon.Product, () => ShowCatalog(() => new ProductosForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Transportistas", AppIcon.Carrier, () => ShowCatalog(() => new TransportistasForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Choferes", AppIcon.Driver, () => ShowCatalog(() => new ChoferesForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Orígenes", AppIcon.Origin, () => ShowCatalog(() => new OrigenesForm(_services))));
        _mAdminRoot.DropDownItems.Add(MakeMenuItem("Destinos", AppIcon.Destination, () => ShowCatalog(() => new DestinosForm(_services))));
        _mAdminRoot.DropDownItems.Add(new ToolStripSeparator());
        _mAdminUsuarios = MakeMenuItem("Usuarios y Permisos RBAC...", AppIcon.User, () => OpenAdminDialog(() => new UsuariosForm(_services), AccionAutorizacion.AdministrarUsuarios));
        _mAdminRoot.DropDownItems.Add(_mAdminUsuarios);

        // 5. CONFIGURACIÓN
        _mConfigRoot = new ToolStripMenuItem("Configuración");
        _mConfigRoot.DropDownItems.Add(MakeAsyncMenuItem("Servidor Firebird (Local / Red) y Migración...", AppIcon.Database, OpenDbConfigAsync, "Configuración Firebird"));
        _mConfigRoot.DropDownItems.Add(MakeMenuItem("Visor Serial RS-232 / Báscula...", AppIcon.SerialPort, () => OpenAdminDialog(() => new VisorSetupForm(_services), AccionAutorizacion.ConfigurarVisorBascula)));
        _mConfigRoot.DropDownItems.Add(MakeMenuItem("Liberar Puerto COM (devmgmt / Otros)", AppIcon.Cancel, () => { _services.Scale.ReleasePortForExternalTool(); UpdateStatusBar(); }));
        _mConfigRoot.DropDownItems.Add(MakeMenuItem("Pesaje Dinámico M.O.P....", AppIcon.Settings, () => OpenAdminDialog(() => new DinamicoSetupForm(_services), AccionAutorizacion.ConfigurarPesajeDinamico)));
        _mConfigRoot.DropDownItems.Add(MakeMenuItem("Parámetros de Instalación y Tickets...", AppIcon.Settings, () => OpenAdminDialog(() => new InstalacionForm(_services), AccionAutorizacion.ConfigurarInstalacion)));
        _mConfigRoot.DropDownItems.Add(new ToolStripSeparator());
        _mConfigRoot.DropDownItems.Add(MakeMenuItem("Visor de Logs y Diagnóstico...", AppIcon.Logs, () => { using var f = new ErrorLogViewerDialog(); f.ShowDialog(this); }));

        // 6. AYUDA
        var mAyuda = new ToolStripMenuItem("Ayuda");
        mAyuda.DropDownItems.Add(MakeMenuItem("Manual del Sistema y Atajos (F1)...", AppIcon.Info, () => { using var f = new ManualHelpDialog(); f.ShowDialog(this); }));
        mAyuda.DropDownItems.Add(MakeMenuItem("Logs de Errores y Diagnóstico...", AppIcon.Logs, () => { using var f = new ErrorLogViewerDialog(); f.ShowDialog(this); }));
        mAyuda.DropDownItems.Add(new ToolStripSeparator());
        mAyuda.DropDownItems.Add(MakeMenuItem("Acerca de PesajeProCamion...", AppIcon.Info, () => { using var f = new AcercaForm(_services); f.ShowDialog(this); }));

        foreach (ToolStripMenuItem top in new[] { mInicio, _mPesajeRoot, _mInformesRoot, _mAdminRoot, _mConfigRoot, mAyuda })
        {
            top.ForeColor = Color.White;
        }
        _menu.Items.AddRange([mInicio, _mPesajeRoot, _mInformesRoot, _mAdminRoot, _mConfigRoot, mAyuda]);
    }

    private ToolStripMenuItem MakeAsyncMenuItem(string text, AppIcon icon, Func<Task> onClickAsync, string contextName)
    {
        var item = new ToolStripMenuItem(text)
        {
            Image = IconCatalog.Get(icon, 16, AppTheme.NavyPrimary),
            ForeColor = AppTheme.TextPrimary
        };
        item.Click += async (_, _) => await AppTheme.SafeLoadAsync(this, contextName, onClickAsync);
        return item;
    }

    private static ToolStripMenuItem MakeMenuItem(string text, AppIcon icon, Action onClick)
    {
        var item = new ToolStripMenuItem(text)
        {
            Image = IconCatalog.Get(icon, 16, AppTheme.NavyPrimary),
            ForeColor = AppTheme.TextPrimary
        };
        item.Click += (_, _) => onClick();
        return item;
    }

    private void BuildTabs()
    {
        _tabs.Dock = DockStyle.Fill;
        _tabs.Font = AppTheme.FontBodyBold;

        var p0 = new TabPage("Inicio") { BackColor = AppTheme.BackgroundLight };
        p0.Controls.Add(_inicioTab);
        var p1 = new TabPage("Pesaje de Camiones") { BackColor = AppTheme.BackgroundLight };
        p1.Controls.Add(_pesajeTab);
        var p2 = new TabPage("Administración de Pesajes") { BackColor = AppTheme.BackgroundLight };
        p2.Controls.Add(_gestionTab);
        var p3 = new TabPage("Informes y Auditoría") { BackColor = AppTheme.BackgroundLight };
        p3.Controls.Add(_reportsTab);

        _tabs.TabPages.AddRange([p0, p1, p2, p3]);
        _tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (IsDisposed || Disposing) return;
            await AppTheme.SafeLoadAsync(this, "Pestaña Activa", async () =>
            {
                if (_tabs.SelectedIndex == 0) await _inicioTab.RefreshAsync();
                else if (_tabs.SelectedIndex == 1) await _pesajeTab.RefreshTransitoAsync();
                else if (_tabs.SelectedIndex == 2) await _gestionTab.RefreshAsync();
                else if (_tabs.SelectedIndex == 3) await _reportsTab.GenerateAsync();
            });
        };

        Controls.AddRange([_tabs, _menu]);
        MainMenuStrip = _menu;
    }

    private void BuildStatusBar()
    {
        _status.BackColor = AppTheme.NavyDark;
        _status.ForeColor = Color.White;
        _lblConn.Spring = false;
        _lblConn.ForeColor = Color.FromArgb(148, 224, 244);
        _lblUser.Spring = false;
        _lblUser.ForeColor = Color.White;
        _lblProfile.Spring = false;
        _lblProfile.ForeColor = AppTheme.GoldAccent;
        _lblCom.Spring = true;
        _lblCom.TextAlign = ContentAlignment.MiddleRight;
        _lblCom.ForeColor = AppTheme.LcdDigitOn;
        _lblCom.DoubleClickEnabled = true;
        _lblCom.ToolTipText = "Doble clic para configurar o liberar el visor RS-232";
        _lblCom.DoubleClick += (_, _) => OpenAdminDialog(() => new VisorSetupForm(_services), AccionAutorizacion.ConfigurarVisorBascula);
        _status.Items.AddRange([_lblConn, new ToolStripSeparator(), _lblUser, new ToolStripSeparator(), _lblProfile, _lblCom]);
        Controls.Add(_status);
    }

    private async Task InitializeShellAsync()
    {
        await _services.RefreshMetadataSafeAsync();
        await _services.InitializeScaleConnectionAsync();

        if (_initialModule == 1 && PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarGestion))
        {
            _tabs.SelectedIndex = 2;
        }
        else if (PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarPesaje))
        {
            _tabs.SelectedIndex = 1;
        }
        else if (PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarGestion))
        {
            _tabs.SelectedIndex = 2;
        }
        else
        {
            _tabs.SelectedIndex = 0;
        }

        await _inicioTab.RefreshAsync();
        await _pesajeTab.RefreshTransitoAsync();
        await _gestionTab.RefreshAsync();
        await _reportsTab.GenerateAsync();
        UpdateStatusBar();
    }

    private async Task OpenPesajeMopAsync()
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarPesaje) ||
            !PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.AgregarRegistro))
        {
            MessageBox.Show(this, "No tiene permisos para registrar pesajes por ejes M.O.P.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using var f = new PesajeMopForm(_services);
        f.ShowDialog(this);
        await _inicioTab.RefreshAsync();
        await _reportsTab.GenerateAsync();
    }

    private async Task CreateManualTicketAsync()
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.AgregarRegistro))
        {
            MessageBox.Show(this, "No tiene permiso para crear tickets.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using var f = new TicketEditorDialog(_services, TicketEditorMode.CreateNew);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            await _inicioTab.RefreshAsync();
            await _pesajeTab.RefreshTransitoAsync();
            await _gestionTab.RefreshAsync();
        }
    }

    private async Task OpenSearchByFolioAsync()
    {
        using var prompt = new FolioTicketDialog();
        if (prompt.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        Pesaje? p = await _services.Weighing.GetPesajePorFolioAsync(prompt.Folio);
        bool enProceso = false;
        if (p is null)
        {
            RegistroTransito? tr = (await _services.Weighing.GetTransitoAsync()).FirstOrDefault(t => t.FolioPesaje == prompt.Folio);
            if (tr is not null)
            {
                p = TicketEditorDialog.ToPesajeView(tr);
                enProceso = true;
            }
        }
        if (p is null)
        {
            MessageBox.Show(this, $"No se encontró el N° Folio: {prompt.Folio:D6}.", "Búsqueda de Folio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var viewer = new TicketViewerDialog(_services, p, enProceso);
        if (viewer.ShowDialog(this) == DialogResult.OK || viewer.Modified)
        {
            await _inicioTab.RefreshAsync();
            await _pesajeTab.RefreshTransitoAsync();
            await _gestionTab.RefreshAsync();
        }
    }

    private async Task OpenReportAsync(string reportKey)
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarGestion))
        {
            MessageBox.Show(this, "No tiene permisos para acceder al Centro de Informes.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SelectTab(3);
        await _reportsTab.SelectReportByKeyAsync(reportKey);
    }

    private async Task OpenDbConfigAsync()
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ConfigurarInstalacion))
        {
            MessageBox.Show(this, "El usuario actual no tiene privilegios de administración para configurar la BD.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using var dlg = new DatabaseConnectionForm(_services);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            await _services.RefreshMetadataSafeAsync();
            _services.Scale.UpdateConfig(_services.ConfigActual);
            await _pesajeTab.RefreshTransitoAsync();
            await _gestionTab.RefreshAsync();
            UpdateStatusBar();
        }
    }

    private async Task ChangeOwnPasswordAsync()
    {
        if (_services.UsuarioActual is not { } u) return;
        if (!PermissionService.EstaAutorizado(u, AccionAutorizacion.CambiarPassword))
        {
            MessageBox.Show(this, "Su perfil no está autorizado para cambiar su contraseña.", "Seguridad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using var dlg = new ChangePasswordForm();
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            await _services.Security.ChangePasswordAsync(u.Id, dlg.NuevaPassword, u.Id);
            MessageBox.Show(this, "Contraseña actualizada correctamente.", "Seguridad", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void ApplyRolePermissions()
    {
        Usuario? u = _services.UsuarioActual;
        bool canPesaje = PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarPesaje);
        bool canGestion = PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarGestion);
        bool canAudit = PermissionService.EstaAutorizado(u, AccionAutorizacion.VerAuditoria);
        bool canUsers = PermissionService.EstaAutorizado(u, AccionAutorizacion.AdministrarUsuarios);

        _pesajeTab.Enabled = canPesaje;
        _gestionTab.Enabled = canGestion;
        _reportsTab.Enabled = canGestion;

        if (_mPesajeRoot is not null) _mPesajeRoot.Enabled = canPesaje || canGestion;
        if (_mInformesRoot is not null) _mInformesRoot.Enabled = canGestion;
        if (_mInformesAudit is not null) _mInformesAudit.Visible = canAudit;
        if (_mInformesLogsAcceso is not null) _mInformesLogsAcceso.Visible = canAudit;
        if (_mAdminRoot is not null) _mAdminRoot.Enabled = canPesaje || canGestion;
        if (_mAdminUsuarios is not null) _mAdminUsuarios.Visible = canUsers;
        if (_mConfigRoot is not null)
        {
            _mConfigRoot.Enabled =
                PermissionService.EstaAutorizado(u, AccionAutorizacion.ConfigurarInstalacion) ||
                PermissionService.EstaAutorizado(u, AccionAutorizacion.ConfigurarVisorBascula) ||
                PermissionService.EstaAutorizado(u, AccionAutorizacion.ConfigurarPesajeDinamico) ||
                canAudit;
        }

        _inicioTab.ApplyPermissions();
        _reportsTab.RebuildReportModesList();
        UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        Usuario? u = _services.UsuarioActual;
        _lblConn.Text = $"BD: {_services.DatabaseSettings.DataSource}:{_services.DatabaseSettings.Port} ({_services.BasculaActual.NombreEmpresa})";
        _lblUser.Text = $"Usuario: {u?.Nombre ?? "-"}";
        _lblProfile.Text = u is null ? "Perfil: -" : $"Perfil: {PermissionService.DescribirPerfil(u.Perfil)}";
        _lblCom.Text = _services.Scale.StatusDescription;
    }

    private void SelectTab(int index)
    {
        if (index < 0 || index >= _tabs.TabPages.Count)
        {
            return;
        }
        if (index == 1 && !PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarPesaje))
        {
            MessageBox.Show(this, "No posee permisos para ingresar al módulo de Pesaje.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (index is 2 or 3 && !PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarGestion))
        {
            MessageBox.Show(this, "No posee permisos para ingresar al módulo de Gestión e Informes.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _tabs.SelectedIndex = index;
    }

    private void ShowCatalog(Func<Form> factory)
    {
        if (_services.UsuarioActual is not { Activo: true } u ||
            (!PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarPesaje) &&
             !PermissionService.EstaAutorizado(u, AccionAutorizacion.IngresarGestion)))
        {
            MessageBox.Show(this, "No posee permisos suficientes para acceder al catálogo.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using Form dlg = factory();
        dlg.ShowDialog(this);
    }

    private void OpenAdminDialog(Func<Form> factory, AccionAutorizacion req)
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, req))
        {
            MessageBox.Show(this, "El usuario actual no tiene privilegios de administración para este módulo.", "Acceso Denegado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using Form dlg = factory();
        dlg.ShowDialog(this);
        UpdateStatusBar();
    }

    private async Task SwitchUserAsync()
    {
        if (_services.UsuarioActual is not null)
        {
            await _services.Security.RegistrarLogIngresoAsync(_services.UsuarioActual.Id, _services.SistemaActivoId, accionId: 2);
        }
        using var login = new LoginForm(_services);
        if (login.ShowDialog(this) == DialogResult.OK)
        {
            ApplyRolePermissions();
            if (login.SelectedModuleId == 1 && PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarGestion))
            {
                _tabs.SelectedIndex = 2;
            }
            else if (PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.IngresarPesaje))
            {
                _tabs.SelectedIndex = 1;
            }
            else
            {
                _tabs.SelectedIndex = 0;
            }
            await _inicioTab.RefreshAsync();
            await _pesajeTab.RefreshTransitoAsync();
            await _gestionTab.RefreshAsync();
            await _reportsTab.GenerateAsync();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _services.Scale.ReadingReceived -= OnScaleStatusReceived;
        _services.Scale.DetachWindowHandle();
        _services.Scale.Close();
        base.OnFormClosing(e);
        if (_services.UsuarioActual is not null)
        {
            _ = _services.Security.RegistrarLogIngresoAsync(_services.UsuarioActual.Id, _services.SistemaActivoId, accionId: 2)
                .ContinueWith(
                    t => { if (t.IsFaulted && t.Exception is not null) AppLogger.Warn("MainShell", $"No se pudo registrar salida: {t.Exception.GetBaseException().Message}"); },
                    TaskScheduler.Default);
        }
    }
}
