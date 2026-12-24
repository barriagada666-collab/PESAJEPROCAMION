using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Dialogs;
using PesajeProCamion.App.UI.Theme;
using PesajeProCamion.Data.Repositories;
using PesajeProCamion.Domain.Diagnostics;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;
using PesajeProCamion.Domain.Services;
using PesajeProCamion.Hardware.Export;
using PesajeProCamion.Hardware.Printing;

namespace PesajeProCamion.App.UI.Management;

/// <summary>
/// Centro Analítico BI e Informes de Producción, KPIs, Segmentación Multidimensional
/// (Patente, Proveedor/Origen, Cliente, Producto, DatePicker) y Exportación PDF/XLSX/CSV.
/// </summary>
public sealed class ReportsWorkspaceControl : UserControl
{
    private sealed record ReportModeItem(string Key, string Label, bool RequiresAudit = false)
    {
        public override string ToString() => Label;
    }

    private readonly AppServices _services;
    private readonly ToolTip _tt = new();
    private readonly System.Windows.Forms.Timer _searchDebounce = new() { Interval = 260 };
    private readonly ComboBox _cmbReportType = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DateTimePicker _dtDesde = new() { Format = DateTimePickerFormat.Short };
    private readonly DateTimePicker _dtHasta = new() { Format = DateTimePickerFormat.Short };

    // Slicers de segmentación universal multidimensional
    private readonly ComboBox _cmbPatente = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbProveedor = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbCliente = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbProducto = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbDestino = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbTransp = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbChofer = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbOperador = new() { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _cmbTipoOp = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _cmbEstado = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _txtFolio = new() { MaxLength = 10 };
    private readonly TextBox _txtFiltroClave = new();

    // KPI cards
    private readonly Panel _kpiBand = new();
    private readonly Label[] _kpiValues = new Label[5];
    private readonly Label[] _kpiSubs = new Label[5];

    // Vistas BI vs Grilla clásica
    private readonly TabControl _biTabs = new();
    private readonly DataGridView _grid = new();
    private readonly DataGridView _gridCliente = new();
    private readonly DataGridView _gridProveedor = new();
    private readonly DataGridView _gridProducto = new();
    private readonly DataGridView _gridPatente = new();
    private readonly DataGridView _gridDestino = new();
    private readonly DataGridView _gridTransp = new();
    private readonly DataGridView _gridChofer = new();
    private readonly Panel _chartCanvas = new();
    private readonly Label _lblTotals = new();
    private readonly CheckBox _chkVerFardos = new();

    private List<Pesaje> _rawRangeCache = [];
    private List<RegistroTransito> _transitoCache = [];
    private int _transitoCount;
    private AnalyticsResult? _lastAnalytics;
    private List<string> _currentHeaders = [];
    private List<IReadOnlyList<object?>> _currentRows = [];
    private StandardTableReport? _currentReport;
    private string _currentTitle = "Informe de Pesaje";
    private bool _suppressReactive;
    private CancellationTokenSource? _generateCts;

    public ReportsWorkspaceControl(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = AppTheme.BackgroundLight;
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            ApplyReactiveIfReady();
        };
        BuildUi();
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, nameof(ReportsWorkspaceControl), GenerateAsync);
    }

    public async Task SelectReportByKeyAsync(string reportKey)
    {
        for (int i = 0; i < _cmbReportType.Items.Count; i++)
        {
            if (_cmbReportType.Items[i] is ReportModeItem item &&
                string.Equals(item.Key, reportKey, StringComparison.OrdinalIgnoreCase))
            {
                _suppressReactive = true;
                _cmbReportType.SelectedIndex = i;
                _suppressReactive = false;
                await GenerateAsync();
                return;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchDebounce.Stop();
            _searchDebounce.Dispose();
            _generateCts?.Cancel();
            _generateCts?.Dispose();
            _generateCts = null;
            _tt.Dispose();
        }
        base.Dispose(disposing);
    }

    public async Task GenerateAsync()
    {
        _generateCts?.Cancel();
        _generateCts?.Dispose();
        _generateCts = new CancellationTokenSource();
        CancellationToken ct = _generateCts.Token;

        try
        {
            await GenerateCoreAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Consulta reemplazada por una selección más reciente del usuario
        }
    }

    private ReportModeItem SelectedMode =>
        _cmbReportType.SelectedItem as ReportModeItem ?? new ReportModeItem("BI_PANEL", "Panel Analítico BI");

    private async Task GenerateCoreAsync(CancellationToken ct)
    {
        DateTime desde = _dtDesde.Value.Date;
        DateTime hasta = _dtHasta.Value.Date;
        ReportModeItem mode = SelectedMode;

        if (mode.RequiresAudit && !PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.VerAuditoria))
        {
            MessageBox.Show(this, "No posee permiso de Auditoría para consultar este informe.", "Seguridad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool isAnalyticsMode = mode.Key == "BI_PANEL";
        _kpiBand.Visible = isAnalyticsMode;
        _biTabs.Visible = isAnalyticsMode;
        _grid.Visible = !isAnalyticsMode;

        if (isAnalyticsMode)
        {
            List<RegistroTransito> trList = await _services.Weighing.GetTransitoAsync(ct);
            ct.ThrowIfCancellationRequested();
            _transitoCache = trList;
            _transitoCount = trList.Count;

            List<Pesaje> loaded = _cmbEstado.SelectedIndex == 3
                ? trList.Select(TicketEditorDialog.ToPesajeView).ToList()
                : await _services.Weighing.QueryPesajesAsync(
                    desde: desde,
                    hasta: hasta,
                    incluirAnulados: true,
                    maxRows: 50000,
                    ct: ct);
            ct.ThrowIfCancellationRequested();
            _rawRangeCache = loaded;
            PopulateSlicerDropdowns(_rawRangeCache);
            ApplyAnalyticsFilters();
            return;
        }

        _grid.Columns.Clear();
        _grid.Rows.Clear();
        _currentHeaders = [];
        _currentRows = [];

        // Cargar caché analítico común cuando el informe seleccionado opera sobre pesajes comerciales
        bool needsCommercialData = mode.Key is "RESUMEN_GEN" or "DETALLE_TICKETS" or "POR_PATENTE" or "POR_CLIENTE" or "POR_PROVEEDOR"
            or "POR_PRODUCTO" or "POR_DESTINO" or "POR_TRANSP" or "POR_CHOFER" or "POR_OPERADOR" or "FARDOS" or "COMPARATIVO";

        if (needsCommercialData)
        {
            List<RegistroTransito> trList = await _services.Weighing.GetTransitoAsync(ct);
            ct.ThrowIfCancellationRequested();
            _transitoCache = trList;
            _transitoCount = trList.Count;
            _rawRangeCache = _cmbEstado.SelectedIndex == 3
                ? trList.Select(TicketEditorDialog.ToPesajeView).ToList()
                : await _services.Weighing.QueryPesajesAsync(desde: desde, hasta: hasta, incluirAnulados: true, maxRows: 50000, ct: ct);
            ct.ThrowIfCancellationRequested();
            PopulateSlicerDropdowns(_rawRangeCache);
            RenderOperationalReport(mode);
            return;
        }

        switch (mode.Key)
        {
            case "TRANSITO":
            {
                List<RegistroTransito> trs = await _services.Weighing.GetTransitoAsync(ct);
                _transitoCache = trs;
                _transitoCount = trs.Count;
                IReadOnlyList<Pesaje> views = AnalyticsCalculator.FilterAndAnalyze(trs.Select(TicketEditorDialog.ToPesajeView).ToList(), BuildCriteria(), trs.Count).Filtrados;
                bool showFardos = _services.TicketFields.MostrarFardos;
                var hdrs = new List<string> { "N° Folio", "Tipo de Pesaje", "Patente", "Acoplado", "Fecha Ing.", "Hora", "Cliente", "Producto" };
                if (showFardos) hdrs.Add("Fardos");
                hdrs.AddRange(["Bruto (kg)", "Tara (kg)"]);
                List<IReadOnlyList<object?>> rows = views.Select(p =>
                {
                    var r = new List<object?> { p.FolioPesaje, TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje), p.Patente, p.Acoplado, p.FechaIngreso.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), p.HoraIngreso, p.NombreCliente, p.NombreProducto };
                    if (showFardos) r.Add(p.Fardos);
                    r.AddRange([p.Bruto, p.Tara]);
                    return (IReadOnlyList<object?>)r;
                }).ToList();
                var tot = new List<object?> { "TOTAL", $"{views.Count:N0} en proc.", "", "", "", "", "", "" };
                if (showFardos) tot.Add(views.Sum(x => x.Fardos));
                tot.AddRange([views.Sum(x => (long)x.Bruto), views.Sum(x => (long)x.Tara)]);
                SetGrid(hdrs, rows, $"Vehículos en tránsito (En Proceso): {views.Count:N0}", "Vehículos en Tránsito (En Proceso)", rowTags: views, totalsRow: tot);
                break;
            }
            case "TARAS":
            {
                string patFilter = _cmbPatente.Text.Trim();
                List<TaraCamionReporte> taras = await _services.Weighing.GetTarasCamionesReporteAsync(soloTarareg: !string.IsNullOrWhiteSpace(_txtFiltroClave.Text), ct: ct);
                if (!string.IsNullOrWhiteSpace(patFilter) && !patFilter.StartsWith("(Tod", StringComparison.OrdinalIgnoreCase))
                {
                    taras = taras.Where(t => t.Patente.Contains(patFilter, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                SetGrid(
                    ["Patente", "Acoplado", "Transportista", "Chofer", "Tara (kg)", "Fecha Tara", "Hora", "Tara Reg.", "Vencimiento (días)"],
                    taras.Select(t => (IReadOnlyList<object?>)
                    [
                        t.Patente, t.Acoplado, t.NombreTransportista, t.NombreChofer,
                        t.TaraKg, t.FechaTara?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "-",
                        t.HoraTara, t.TaraRegistrada ? "Sí" : "No", t.DiasValidez
                    ]).ToList(),
                    $"Total camiones con tara: {taras.Count:N0}",
                    "Taras Registradas de Camiones");
                break;
            }
            case "TURNOS":
            {
                List<ResumenTurno> turnos = await _services.Weighing.GetTonelajePorTurnoAsync(desde, hasta, ct);
                var rows = turnos.Select(t => (IReadOnlyList<object?>)
                [
                    t.Turno, t.NombreTurno, t.CantidadPesajes, t.TotalBrutoKg, t.TotalTaraKg, t.TotalNetoKg, Math.Round(t.TotalNetoKg / 1000.0, 2)
                ]).ToList();
                var tot = new object?[] { "TOTAL", "", turnos.Sum(t => t.CantidadPesajes), turnos.Sum(t => (long)t.TotalBrutoKg), turnos.Sum(t => (long)t.TotalTaraKg), turnos.Sum(t => (long)t.TotalNetoKg), Math.Round(turnos.Sum(t => (long)t.TotalNetoKg) / 1000.0, 2) };
                SetGrid(
                    ["Turno", "Descripción", "Pesajes", "Total Bruto (kg)", "Total Tara (kg)", "Total Neto (kg)", "Toneladas Netas"],
                    rows,
                    $"Total general: {turnos.Sum(t => t.CantidadPesajes):N0} pesajes | {turnos.Sum(t => (long)t.TotalNetoKg) / 1000.0:N2} toneladas",
                    "Tonelaje por Turno",
                    totalsRow: tot);
                break;
            }
            case "ANULADOS":
            {
                List<Pesaje> histAnul = (await _services.Weighing.QueryPesajesAsync(desde, hasta, incluirAnulados: true, maxRows: 20000, ct: ct))
                    .Where(p => p.Anulado)
                    .ToList();
                List<RegistroTransitoAnulado> tranAnul = await _services.Weighing.GetTransitoAnuladoAsync(desde, hasta, ct);
                bool showFardos = _services.TicketFields.MostrarFardos;
                var hdrs = new List<string> { "N° Folio", "Origen Reg.", "Patente", "Cliente", "Producto" };
                if (showFardos) hdrs.Add("Fardos");
                hdrs.AddRange(["Bruto (kg)", "Tara (kg)", "Fecha Anul.", "Hora", "Usuario", "Observación / Motivo"]);

                var rows = new List<IReadOnlyList<object?>>(histAnul.Count + tranAnul.Count);
                foreach (Pesaje p in histAnul)
                {
                    var r = new List<object?> { p.FolioPesaje, "HISTÓRICO", p.Patente, p.NombreCliente, p.NombreProducto };
                    if (showFardos) r.Add(p.Fardos);
                    r.AddRange([p.Bruto, p.Tara, (p.FechaModificacion ?? p.FechaSalida).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), p.HoraModificacion ?? p.HoraSalida, p.NombreUsuarioEliminacion, $"{p.Observacion1} {p.Observacion2}".Trim()]);
                    rows.Add(r);
                }
                foreach (RegistroTransitoAnulado a in tranAnul)
                {
                    var r = new List<object?> { a.FolioPesaje, "TRÁNSITO", a.Patente, a.Cliente, a.Producto };
                    if (showFardos) r.Add(a.Fardos);
                    r.AddRange([a.Bruto, a.Tara, a.FechaAnulacion.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), a.HoraAnulacion, a.NombreUsuarioAnulacion, string.IsNullOrWhiteSpace(a.Motivo) ? a.Observacion : a.Motivo]);
                    rows.Add(r);
                }
                SetGrid(hdrs, rows, $"Operaciones anuladas: {histAnul.Count} históricas + {tranAnul.Count} en tránsito = {rows.Count:N0}", "Operaciones y Tránsito Anulados");
                break;
            }
            case "EJES_MOP":
            {
                List<PesajeMop> mops = await _services.Mop.GetPesajesMopAsync(desde, hasta, ct);
                string patF = _cmbPatente.Text.Trim();
                if (!string.IsNullOrWhiteSpace(patF) && !patF.StartsWith("(Tod", StringComparison.OrdinalIgnoreCase))
                {
                    mops = mops.Where(m => m.Patente.Contains(patF, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                SetGrid(
                    ["N° Folio MOP", "Fecha", "Hora", "Patente", "Tipo MOP", "Largo (m)", "Bruto (kg)", "Máximo (kg)", "Sobrepeso (kg)", "Estado Norma"],
                    mops.Select(m => (IReadOnlyList<object?>)
                    [
                        m.FolioMop, m.Fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), m.Hora, m.Patente,
                        m.TipoMop, m.Largo, m.Bruto, m.Maximo, m.Sobrepeso, m.Estado == EstadoNormaMop.FueraDeNorma ? "FUERA DE NORMA" : "DENTRO DE NORMA"
                    ]).ToList(),
                    $"Pesajes MOP registrados: {mops.Count:N0} | Con sobrepeso: {mops.Count(x => x.Sobrepeso > 0):N0}",
                    "Control de Ejes M.O.P. (D.S. 158/181)");
                break;
            }
            case "LOGS_ACCESO":
            {
                List<LogIngreso> logs = await _services.Security.GetLogsIngresoAsync(desde, hasta, ct: ct);
                SetGrid(
                    ["ID", "Fecha", "Hora", "Usuario", "Sistema", "Acción", "Turno"],
                    logs.Select(l => (IReadOnlyList<object?>)
                    [
                        l.IdLog, l.Fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), l.Hora,
                        l.NombreUsuario, l.DescripcionSistema, l.DescripcionAccion, l.Turno
                    ]).ToList(),
                    $"Total eventos de acceso: {logs.Count:N0}",
                    "Logs de Ingreso de Usuarios");
                break;
            }
            case "AUDITORIA":
            {
                List<AuditLogEntry> audits = await _services.Security.GetAuditLogsAsync(desde, hasta, ct);
                if (audits.Count == 0)
                {
                    IReadOnlyList<Domain.Diagnostics.AppLogEntry> localEvents = Domain.Diagnostics.AppLogger.GetEntries()
                        .Where(l => string.Equals(l.Source, "AUDIT", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    SetGrid(
                        ["Fecha / Hora", "Nivel", "Módulo", "Evento de Auditoría", "Detalle"],
                        localEvents.Select(l => (IReadOnlyList<object?>)
                        [
                            l.Timestamp.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                            l.Level.ToString(), l.Source, l.Message, l.Detail ?? string.Empty
                        ]).ToList(),
                        $"Auditoría en BD: 0 (o BD remota legacy sin DBAUDITLOG) | Eventos locales: {localEvents.Count:N0}",
                        "Histórico de Auditoría y Modificaciones");
                    break;
                }
                SetGrid(
                    ["ID", "Fecha", "Hora", "Usuario", "Módulo", "Entidad", "Clave", "Acción", "Detalle"],
                    audits.Select(a => (IReadOnlyList<object?>)
                    [
                        a.IdAudit, a.Fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), a.Hora,
                        a.NombreUsuario, a.Modulo, a.Entidad, a.Clave, a.Accion, a.Detalle
                    ]).ToList(),
                    $"Eventos de auditoría registrados: {audits.Count:N0}",
                    "Histórico de Auditoría y Modificaciones");
                break;
            }
            case "LOGS_ERRORES":
            {
                IReadOnlyList<Domain.Diagnostics.AppLogEntry> errLogs = Domain.Diagnostics.AppLogger.GetEntries();
                SetGrid(
                    ["Fecha / Hora", "Nivel", "Origen", "Mensaje", "Detalle"],
                    errLogs.Select(l => (IReadOnlyList<object?>)
                    [
                        l.Timestamp.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                        l.Level.ToString().ToUpperInvariant(), l.Source, l.Message, l.Detail ?? string.Empty
                    ]).ToList(),
                    $"Eventos de diagnóstico / errores registrados: {errLogs.Count:N0}",
                    "Logs de Errores y Diagnóstico del Sistema");
                break;
            }
        }
    }

    private void RenderOperationalReport(ReportModeItem mode)
    {
        AnalyticsResult res = AnalyticsCalculator.FilterAndAnalyze(_rawRangeCache, BuildCriteria(), _transitoCount);
        _lastAnalytics = res;
        ReportKpiSummary k = res.Kpis;

        _grid.Columns.Clear();
        _grid.Rows.Clear();

        switch (mode.Key)
        {
            case "RESUMEN_GEN":
            {
                List<IReadOnlyList<object?>> rows =
                [
                    ["Recepciones de Carga", k.RecepcionesCount, k.RecepcionesToneladas, Math.Round(k.RecepcionesCount > 0 ? (k.RecepcionesToneladas * 1000.0 / k.RecepcionesCount) : 0, 1)],
                    ["Despachos de Carga", k.DespachosCount, k.DespachosToneladas, Math.Round(k.DespachosCount > 0 ? (k.DespachosToneladas * 1000.0 / k.DespachosCount) : 0, 1)],
                    ["Movimientos Internos", k.MovInternosCount, k.MovInternosToneladas, Math.Round(k.MovInternosCount > 0 ? (k.MovInternosToneladas * 1000.0 / k.MovInternosCount) : 0, 1)],
                    ["Vehículos en Tránsito (En Proceso)", k.TicketsEnProceso, 0.0, 0.0],
                    ["Tickets Anulados en Período", k.TicketsAnulados, 0.0, 0.0]
                ];
                var tot = new object?[] { "TOTAL OPERACIONES ACTIVAS", k.TicketsActivos, k.ToneladasNetas, k.PromedioNetoKg };
                SetGrid(["Categoría Operativa", "Tickets / Cant.", "Toneladas Netas", "Promedio Neto (kg)"], rows,
                    $"Resumen General: {k.TicketsActivos:N0} activos ({k.CantidadVehiculosUnicos:N0} patentes) | {k.ToneladasNetas:N2} t | En Proceso: {k.TicketsEnProceso:N0}",
                    "Resumen General y Recepción vs Despacho", totalsRow: tot);
                break;
            }
            case "DETALLE_TICKETS":
                PopulatePesajesReport(res.Filtrados.OrderByDescending(p => p.FolioPesaje).ToList(), "Detalle de Tickets Filtrados");
                break;
            case "POR_PATENTE":
                PopulateSegmentReport("Patente", "Patente", res.PorPatente, "Ranking de Pesajes por Patente");
                break;
            case "POR_CLIENTE":
                PopulateSegmentReport("Código", "Cliente", res.PorCliente, "Ranking de Pesajes por Cliente");
                break;
            case "POR_PROVEEDOR":
                PopulateSegmentReport("Código", "Proveedor / Origen", res.PorProveedorOrigen, "Ranking por Proveedor / Origen");
                break;
            case "POR_PRODUCTO":
                PopulateSegmentReport("Código", "Producto", res.PorProducto, "Ranking de Pesajes por Producto");
                break;
            case "POR_DESTINO":
                PopulateSegmentReport("Código", "Destino", res.PorDestino, "Ranking de Pesajes por Destino");
                break;
            case "POR_TRANSP":
                PopulateSegmentReport("Código", "Transportista", res.PorTransportista, "Ranking por Transportista");
                break;
            case "POR_CHOFER":
                PopulateSegmentReport("RUT / Cód.", "Chofer", res.PorChofer, "Ranking por Chofer");
                break;
            case "POR_OPERADOR":
                PopulateSegmentReport("Usuario", "Operador Báscula", res.PorOperador, "Ranking por Operador");
                break;
            case "FARDOS":
            {
                List<Pesaje> fardosList = res.Filtrados.Where(x => x.Fardos > 0).OrderByDescending(x => x.Fardos).ThenByDescending(x => x.FolioPesaje).ToList();
                var rows = fardosList.Select(p => (IReadOnlyList<object?>)
                [
                    p.FolioPesaje, p.FechaSalida.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), p.Patente,
                    TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje),
                    p.NombreCliente, p.NombreProducto, p.Fardos, p.Neto,
                    p.Fardos > 0 ? Math.Round((double)p.Neto / p.Fardos, 1) : 0.0
                ]).ToList();
                long totFardos = fardosList.Sum(x => (long)x.Fardos);
                long totNetoF = fardosList.Sum(x => (long)x.Neto);
                var tot = new object?[] { "TOTAL", $"{fardosList.Count:N0} tickets", "", "", "", "", totFardos, totNetoF, totFardos > 0 ? Math.Round((double)totNetoF / totFardos, 1) : 0.0 };
                SetGrid(["N° Folio", "Fecha", "Patente", "Tipo de Pesaje", "Cliente", "Producto", "Cant. Fardos", "Neto (kg)", "kg / Fardo"],
                    rows, $"Control de Fardos: {fardosList.Count:N0} tickets | {totFardos:N0} fardos | {totNetoF:N0} kg", "Control de Fardos", rowTags: fardosList, totalsRow: tot);
                break;
            }
            case "COMPARATIVO":
            {
                var rows = res.TendenciaMensual.Select(m => (IReadOnlyList<object?>)
                [
                    m.Fecha.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    m.Fecha.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("es-CL")).ToUpperInvariant(),
                    m.Tickets,
                    m.TotalNetoKg,
                    m.ToneladasNetas,
                    m.Tickets > 0 ? Math.Round((double)m.TotalNetoKg / m.Tickets, 1) : 0.0
                ]).ToList();
                var tot = new object?[] { "TOTAL", $"{rows.Count} meses", res.TendenciaMensual.Sum(x => x.Tickets), k.TotalNetoKg, k.ToneladasNetas, k.PromedioNetoKg };
                SetGrid(["Período", "Mes", "Tickets Activos", "Neto (kg)", "Toneladas", "Promedio Neto (kg)"], rows,
                    $"Comparativo por Períodos: {rows.Count} meses | {k.ToneladasNetas:N2} t acumuladas", "Comparativo por Períodos", totalsRow: tot);
                break;
            }
        }
    }

    private void PopulateSegmentReport(string keyCol, string dimCol, IReadOnlyList<SegmentSummaryRow> segs, string title)
    {
        bool showFardos = _services.TicketFields.MostrarFardos;
        var hdrs = new List<string> { keyCol, dimCol, "Tickets" };
        if (showFardos) hdrs.Add("Fardos");
        hdrs.AddRange(["Bruto (kg)", "Tara (kg)", "Neto (kg)", "Toneladas", "Prom. kg", "% Neto"]);

        var rows = segs.Select(s =>
        {
            var r = new List<object?> { s.Clave, s.Nombre, s.Tickets };
            if (showFardos) r.Add(s.TotalFardos);
            r.AddRange([s.TotalBrutoKg, s.TotalTaraKg, s.TotalNetoKg, s.ToneladasNetas, s.PromedioNetoKg, s.PorcentajeNeto]);
            return (IReadOnlyList<object?>)r;
        }).ToList();

        var tot = new List<object?> { "TOTAL", $"{segs.Count:N0} elem.", segs.Sum(s => s.Tickets) };
        if (showFardos) tot.Add(segs.Sum(s => s.TotalFardos));
        long tn = segs.Sum(s => s.TotalNetoKg);
        int tt = segs.Sum(s => s.Tickets);
        tot.AddRange([segs.Sum(s => s.TotalBrutoKg), segs.Sum(s => s.TotalTaraKg), tn, Math.Round(tn / 1000.0, 2), tt > 0 ? Math.Round((double)tn / tt, 1) : 0.0, 100.0]);
        SetGrid(hdrs, rows, $"{title}: {segs.Count:N0} grupos | Neto Total: {tn:N0} kg ({tn / 1000.0:N2} t)", title, totalsRow: tot);
    }

    private void BuildUi()
    {
        var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = AppTheme.SurfaceCard, Padding = new Padding(8, 4, 8, 4), CanOverflow = true };
        ToolStripButton btnGen = AppTheme.CreateToolButton(AppIcon.Search, "Generar / Analizar", "Consultar rango de fechas y recalcular KPIs y segmentación", AppTheme.NavyPrimary);
        ToolStripButton btnClear = AppTheme.CreateToolButton(AppIcon.Refresh, "Limpiar Filtros", "Restaurar todos los segmentadores y fechas", AppTheme.AccentAmber);
        ToolStripButton btnPrint = AppTheme.CreateToolButton(AppIcon.Print, "Imprimir", "Vista previa e impresión estándar a página completa", AppTheme.NavyDark);
        ToolStripButton btnPdf = AppTheme.CreateToolButton(AppIcon.Pdf, "Exportar PDF", "Exportar análisis / informe actual a PDF profesional", AppTheme.AccentDanger);
        ToolStripButton btnExcel = AppTheme.CreateToolButton(AppIcon.ExportExcel, "Exportar Excel (.xlsx)", "Exportar libro multi-hoja (KPI + Detalle + Segmentación) a Excel", AppTheme.AccentEmerald);
        ToolStripButton btnCsv = AppTheme.CreateToolButton(AppIcon.List, "Exportar CSV", "Exportar tabla actual a .csv");

        _chkVerFardos.Text = "Ver Fardos";
        _chkVerFardos.AutoSize = true;
        _chkVerFardos.Checked = _services.TicketFields.MostrarFardos;
        _chkVerFardos.Font = AppTheme.FontBodyBold;
        _chkVerFardos.BackColor = AppTheme.SurfaceCard;
        _chkVerFardos.Margin = new Padding(6, 3, 4, 2);
        _tt.SetToolTip(_chkVerFardos, "Muestra u oculta Cantidad de Fardos en grillas y exportaciones sin modificar la base de datos.");
        _chkVerFardos.CheckedChanged += async (_, _) =>
        {
            _services.TicketFields.MostrarFardos = _chkVerFardos.Checked;
            AppConfigStore.SaveTicketFields(_services.TicketFields);
            ApplyFardosColumnsVisibility();
            if (SelectedMode.Key == "BI_PANEL" && _rawRangeCache.Count > 0) ApplyAnalyticsFilters();
            else await GenerateAsync();
        };
        var hostFardos = new ToolStripControlHost(_chkVerFardos) { Margin = new Padding(6, 2, 2, 2) };

        btnGen.Click += async (_, _) => await GenerateAsync();
        btnClear.Click += async (_, _) => await ResetFiltersAsync();
        btnPrint.Click += (_, _) => PrintReport();
        btnPdf.Click += async (_, _) => await ExportPdfAsync();
        btnExcel.Click += async (_, _) => await ExportExcelAsync();
        btnCsv.Click += async (_, _) => await ExportCsvAsync();
        toolbar.Items.AddRange([btnGen, btnClear, new ToolStripSeparator(), btnPrint, btnPdf, btnExcel, btnCsv, new ToolStripSeparator(), hostFardos]);

        // Barra responsiva de filtros universales (3 filas compactas compatibles desde 1024x700 hasta 4K)
        var filterPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 110,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(8, 4, 8, 4)
        };
        var filterRows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        filterRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        filterRows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        filterRows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        filterRows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));

        RebuildReportModesList();
        _cmbReportType.SelectedIndexChanged += async (_, _) => { if (!_suppressReactive) await GenerateAsync(); };

        _dtDesde.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _dtHasta.Value = DateTime.Today;
        _dtDesde.ValueChanged += async (_, _) => { if (!_suppressReactive) await GenerateAsync(); };
        _dtHasta.ValueChanged += async (_, _) => { if (!_suppressReactive) await GenerateAsync(); };

        var btnHoy = MakeQuickRangeBtn("Hoy", () => SetDateRange(DateTime.Today, DateTime.Today));
        var btn7D = MakeQuickRangeBtn("7D", () => SetDateRange(DateTime.Today.AddDays(-6), DateTime.Today));
        var btnMes = MakeQuickRangeBtn("Mes", () => SetDateRange(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today));
        DateTime prevMonth = DateTime.Today.AddMonths(-1);
        var btnMesAnt = MakeQuickRangeBtn("Mes Ant.", () => SetDateRange(new DateTime(prevMonth.Year, prevMonth.Month, 1), new DateTime(prevMonth.Year, prevMonth.Month, DateTime.DaysInMonth(prevMonth.Year, prevMonth.Month))));
        var btnAnio = MakeQuickRangeBtn("Año", () => SetDateRange(new DateTime(DateTime.Today.Year, 1, 1), DateTime.Today));
        var btnTodo = MakeQuickRangeBtn("Todo", () => SetDateRange(new DateTime(2015, 1, 1), DateTime.Today));

        var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 12, RowCount = 1, Margin = Padding.Empty };
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98f));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98f));
        for (int bIdx = 0; bIdx < 6; bIdx++) row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _cmbReportType.Dock = DockStyle.Fill; _cmbReportType.Margin = new Padding(2, 3, 6, 0);
        _dtDesde.Dock = DockStyle.Fill; _dtDesde.Margin = new Padding(2, 3, 6, 0);
        _dtHasta.Dock = DockStyle.Fill; _dtHasta.Margin = new Padding(2, 3, 6, 0);
        foreach (Button qb in new[] { btnHoy, btn7D, btnMes, btnMesAnt, btnAnio, btnTodo })
        {
            qb.Dock = DockStyle.None;
            qb.Height = 28;
            qb.Width = qb.Text.Length > 5 ? 74 : 50;
            qb.Margin = new Padding(2, 2, 2, 2);
        }

        row1.Controls.Add(MakeFilterLbl("Informe:"), 0, 0); row1.Controls.Add(_cmbReportType, 1, 0);
        row1.Controls.Add(MakeFilterLbl("Desde:"), 2, 0); row1.Controls.Add(_dtDesde, 3, 0);
        row1.Controls.Add(MakeFilterLbl("Hasta:"), 4, 0); row1.Controls.Add(_dtHasta, 5, 0);
        row1.Controls.Add(btnHoy, 6, 0); row1.Controls.Add(btn7D, 7, 0);
        row1.Controls.Add(btnMes, 8, 0); row1.Controls.Add(btnMesAnt, 9, 0);
        row1.Controls.Add(btnAnio, 10, 0); row1.Controls.Add(btnTodo, 11, 0);

        foreach (ComboBox cb in new[] { _cmbPatente, _cmbProveedor, _cmbCliente, _cmbProducto, _cmbDestino, _cmbTransp, _cmbChofer, _cmbOperador })
        {
            cb.Items.Add("(Todos)");
            cb.SelectedIndex = 0;
            cb.SelectedIndexChanged += (_, _) => ApplyReactiveIfReady();
            cb.TextUpdate += (_, _) =>
            {
                _searchDebounce.Stop();
                _searchDebounce.Start();
            };
            cb.Dock = DockStyle.Fill;
            cb.Margin = new Padding(2, 3, 4, 0);
        }
        _cmbPatente.Items[0] = "(Todas)";

        _cmbTipoOp.Items.AddRange(["Todos", "Recepción", "Despacho", "Mov. Interno"]); _cmbTipoOp.SelectedIndex = 0;
        _cmbEstado.Items.AddRange(["Activos", "Todos", "Anulados", "En Proceso"]); _cmbEstado.SelectedIndex = 0;
        _cmbTipoOp.SelectedIndexChanged += (_, _) => ApplyReactiveIfReady();
        _cmbEstado.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressReactive) return;
            if (_cmbEstado.SelectedIndex == 3 || _rawRangeCache.Count == 0 || SelectedMode.Key == "BI_PANEL")
            {
                await GenerateAsync();
            }
            else
            {
                ApplyReactiveIfReady();
            }
        };
        _cmbTipoOp.Dock = DockStyle.Fill; _cmbTipoOp.Margin = new Padding(2, 3, 4, 0);
        _cmbEstado.Dock = DockStyle.Fill; _cmbEstado.Margin = new Padding(2, 3, 4, 0);

        _txtFolio.PlaceholderText = "Folio #";
        _txtFolio.Dock = DockStyle.Fill; _txtFolio.Margin = new Padding(2, 3, 4, 0);
        _txtFolio.TextChanged += (_, _) => { _searchDebounce.Stop(); _searchDebounce.Start(); };

        _txtFiltroClave.PlaceholderText = "Texto / Guía / Obs...";
        _txtFiltroClave.Dock = DockStyle.Fill; _txtFiltroClave.Margin = new Padding(2, 3, 0, 0);
        _txtFiltroClave.TextChanged += (_, _) => { _searchDebounce.Stop(); _searchDebounce.Start(); };

        var row2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 14, RowCount = 1, Margin = Padding.Empty };
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86f));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90f));
        row2.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        row2.Controls.Add(MakeFilterLbl("Patente:"), 0, 0); row2.Controls.Add(_cmbPatente, 1, 0);
        row2.Controls.Add(MakeFilterLbl("Prov/Orig:"), 2, 0); row2.Controls.Add(_cmbProveedor, 3, 0);
        row2.Controls.Add(MakeFilterLbl("Cliente:"), 4, 0); row2.Controls.Add(_cmbCliente, 5, 0);
        row2.Controls.Add(MakeFilterLbl("Producto:"), 6, 0); row2.Controls.Add(_cmbProducto, 7, 0);
        row2.Controls.Add(MakeFilterLbl("Destino:"), 8, 0); row2.Controls.Add(_cmbDestino, 9, 0);
        row2.Controls.Add(MakeFilterLbl("Tipo:"), 10, 0); row2.Controls.Add(_cmbTipoOp, 11, 0);
        row2.Controls.Add(MakeFilterLbl("Estado:"), 12, 0); row2.Controls.Add(_cmbEstado, 13, 0);

        var row3 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 10, RowCount = 1, Margin = Padding.Empty };
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22f));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22f));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18f));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row3.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84f));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        row3.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        row3.Controls.Add(MakeFilterLbl("Transp.:"), 0, 0); row3.Controls.Add(_cmbTransp, 1, 0);
        row3.Controls.Add(MakeFilterLbl("Chofer:"), 2, 0); row3.Controls.Add(_cmbChofer, 3, 0);
        row3.Controls.Add(MakeFilterLbl("Operador:"), 4, 0); row3.Controls.Add(_cmbOperador, 5, 0);
        row3.Controls.Add(MakeFilterLbl("Folio:"), 6, 0); row3.Controls.Add(_txtFolio, 7, 0);
        row3.Controls.Add(MakeFilterLbl("Buscar:"), 8, 0); row3.Controls.Add(_txtFiltroClave, 9, 0);

        filterRows.Controls.Add(row1, 0, 0);
        filterRows.Controls.Add(row2, 0, 1);
        filterRows.Controls.Add(row3, 0, 2);
        filterPanel.Controls.Add(filterRows);

        // Banda de 5 Tarjetas KPI Responsivas
        _kpiBand.Dock = DockStyle.Top;
        _kpiBand.Height = 84;
        _kpiBand.Padding = new Padding(10, 6, 10, 6);
        var kpiLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1 };
        for (int i = 0; i < 5; i++) kpiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        kpiLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        string[] kpiTitles = ["TICKETS / VEHÍCULOS", "NETO TOTAL (t)", "REC. / DESP. / INT.", "PROMEDIO / EXTREMOS", "LÍDERES SEGMENTO"];
        Color[] kpiAccents = [AppTheme.NavyPrimary, AppTheme.AccentEmerald, AppTheme.NavyDark, AppTheme.AccentAmber, AppTheme.GoldAccent];
        for (int i = 0; i < 5; i++)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.SurfaceCard, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(i == 0 ? 0 : 4, 0, i == 4 ? 0 : 4, 0) };
            var strip = new Panel { Dock = DockStyle.Top, Height = 4, BackColor = kpiAccents[i] };
            var lblT = new Label { Dock = DockStyle.Top, Height = 18, Padding = new Padding(8, 2, 6, 0), Text = kpiTitles[i], ForeColor = AppTheme.TextMuted, Font = AppTheme.FontKpiTitle };
            _kpiValues[i] = new Label { Dock = DockStyle.Top, Height = 26, Padding = new Padding(8, 0, 6, 0), Text = "-", ForeColor = AppTheme.NavyDark, Font = AppTheme.FontKpiValue, AutoEllipsis = true };
            _kpiSubs[i] = new Label { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 6, 2), Text = "-", ForeColor = AppTheme.TextMuted, Font = AppTheme.FontKpiSub, AutoEllipsis = true };
            card.Controls.AddRange([_kpiSubs[i], _kpiValues[i], lblT, strip]);
            kpiLayout.Controls.Add(card, i, 0);
        }
        _kpiBand.Controls.Add(kpiLayout);

        // Grilla clásica para modos 1..20 (oculta en modo 0 BI)
        AppTheme.StyleDataGrid(_grid);
        _grid.Dock = DockStyle.Fill;
        _grid.Visible = false;

        // Contenedor BI con pestañas analíticas + gráficos 2x2
        _biTabs.Dock = DockStyle.Fill;
        _biTabs.Font = AppTheme.FontBodyBold;

        var detalleGrid = new DataGridView();
        var tDetalle = BuildSegmentTab("Detalle Filtrado", detalleGrid,
            ("N° Folio", 72), ("Fecha", 74), ("Patente", 66), ("Tipo de Pesaje", 118), ("Cliente", 128), ("Proveedor/Origen", 116), ("Producto", 120), ("Fardos", 56), ("Bruto (kg)", 72), ("Tara (kg)", 72), ("Neto (kg)", 78), ("Estado", 76));
        detalleGrid.Name = "_detalleBiGrid";
        AttachDetailBiEvents(detalleGrid);

        var tCli = BuildSegmentTab("Por Cliente", _gridCliente, ("Código", 82), ("Cliente", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tProv = BuildSegmentTab("Por Proveedor / Origen", _gridProveedor, ("Código", 82), ("Proveedor / Origen", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tProd = BuildSegmentTab("Por Producto", _gridProducto, ("Código", 82), ("Producto", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tPat = BuildSegmentTab("Por Patente", _gridPatente, ("Patente", 86), ("Vehículo", 160), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tDest = BuildSegmentTab("Por Destino", _gridDestino, ("Código", 82), ("Destino", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tTr = BuildSegmentTab("Por Transportista", _gridTransp, ("Código", 82), ("Transportista", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));
        var tCh = BuildSegmentTab("Por Chofer", _gridChofer, ("RUT", 82), ("Chofer", 215), ("Tickets", 66), ("Fardos", 64), ("Bruto (kg)", 86), ("Tara (kg)", 86), ("Neto (kg)", 92), ("Toneladas", 82), ("Prom. kg", 82), ("% Neto", 66));

        var tCharts = new TabPage("Gráficos KPI") { BackColor = AppTheme.BackgroundLight };
        _chartCanvas.Dock = DockStyle.Fill;
        _chartCanvas.BackColor = AppTheme.SurfaceCard;
        _chartCanvas.Paint += PaintAnalyticsCharts;
        _chartCanvas.Resize += (_, _) => _chartCanvas.Invalidate();
        tCharts.Controls.Add(_chartCanvas);

        _biTabs.TabPages.AddRange([tDetalle, tCli, tProv, tProd, tPat, tDest, tTr, tCh, tCharts]);
        AttachUniversalReportContextMenus();

        _lblTotals.Dock = DockStyle.Bottom;
        _lblTotals.Height = 30;
        _lblTotals.BackColor = AppTheme.NavyDark;
        _lblTotals.ForeColor = Color.White;
        _lblTotals.Font = AppTheme.FontBodyBold;
        _lblTotals.TextAlign = ContentAlignment.MiddleLeft;
        _lblTotals.Padding = new Padding(12, 0, 12, 0);

        Controls.AddRange([_biTabs, _grid, _lblTotals, _kpiBand, filterPanel, toolbar]);
    }

    public void RebuildReportModesList()
    {
        string prevKey = SelectedMode.Key;
        bool canAudit = PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.VerAuditoria);
        ReportModeItem[] items =
        [
            new("BI_PANEL", "0. Panel Analítico BI (KPI, Segmentación y Gráficos)"),
            new("RESUMEN_GEN", "1. Resumen General de Pesajes y Rec. vs Despacho"),
            new("DETALLE_TICKETS", "2. Detalle de Tickets Filtrados"),
            new("POR_PATENTE", "3. Pesajes por Patente"),
            new("POR_CLIENTE", "4. Pesajes por Cliente"),
            new("POR_PROVEEDOR", "5. Pesajes por Proveedor / Origen"),
            new("POR_PRODUCTO", "6. Pesajes por Producto"),
            new("POR_DESTINO", "7. Pesajes por Destino"),
            new("POR_TRANSP", "8. Pesajes por Transportista"),
            new("POR_CHOFER", "9. Pesajes por Chofer"),
            new("POR_OPERADOR", "10. Pesajes por Operador"),
            new("TRANSITO", "11. Vehículos en Tránsito (En Proceso)"),
            new("FARDOS", "12. Control de Fardos por Ticket"),
            new("EJES_MOP", "13. Control de Ejes M.O.P. (D.S. 158/181)"),
            new("COMPARATIVO", "14. Comparativo Mensual / Períodos"),
            new("TURNOS", "15. Tonelaje por Turno"),
            new("TARAS", "16. Taras Registradas de Camiones"),
            new("ANULADOS", "17. Operaciones y Tránsito Anulados"),
            new("AUDITORIA", "18. Histórico de Auditoría y Modificaciones", RequiresAudit: true),
            new("LOGS_ACCESO", "19. Logs de Ingreso de Usuarios", RequiresAudit: true),
            new("LOGS_ERRORES", "20. Logs de Errores y Diagnóstico del Sistema", RequiresAudit: true)
        ];

        _suppressReactive = true;
        try
        {
            _cmbReportType.Items.Clear();
            foreach (ReportModeItem it in items)
            {
                if (!it.RequiresAudit || canAudit)
                {
                    _cmbReportType.Items.Add(it);
                }
            }
            int restoreIdx = 0;
            for (int i = 0; i < _cmbReportType.Items.Count; i++)
            {
                if (_cmbReportType.Items[i] is ReportModeItem rm && rm.Key == prevKey)
                {
                    restoreIdx = i;
                    break;
                }
            }
            if (_cmbReportType.Items.Count > 0) _cmbReportType.SelectedIndex = restoreIdx;
        }
        finally
        {
            _suppressReactive = false;
        }
    }

    private DataGridView? _detalleBiGrid;

    private static Label MakeFilterLbl(string text)
        => new() { Text = text, AutoSize = true, Margin = new Padding(6, 7, 2, 0), Font = AppTheme.FontSmallBold };

    private Button MakeQuickRangeBtn(string text, Action onClick)
    {
        var b = new Button { Size = new Size(56, 28), Margin = new Padding(2, 2, 2, 0) };
        AppTheme.StyleSecondaryButton(b, AppIcon.Filter, text, $"Aplicar rango rápido: {text}", AppTheme.NavyPrimary, _tt);
        b.Click += (_, _) => onClick();
        return b;
    }

    private async void SetDateRange(DateTime d, DateTime h)
    {
        _suppressReactive = true;
        _dtDesde.Value = d;
        _dtHasta.Value = h;
        _suppressReactive = false;
        await GenerateAsync();
    }

    private TabPage BuildSegmentTab(string title, DataGridView g, params (string Header, int Weight)[] cols)
    {
        AppTheme.StyleDataGrid(g);
        g.Dock = DockStyle.Fill;
        foreach ((string h, int w) in cols)
        {
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, FillWeight = w, ReadOnly = true });
        }
        var tab = new TabPage(title) { BackColor = AppTheme.SurfaceCard };
        tab.Controls.Add(g);
        return tab;
    }

    private void AttachDetailBiEvents(DataGridView detalleGrid)
    {
        _detalleBiGrid = detalleGrid;
        detalleGrid.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex >= 0 && detalleGrid.Rows[e.RowIndex].Tag is Pesaje p)
            {
                using var viewer = new TicketViewerDialog(_services, p);
                if (viewer.ShowDialog(this) == DialogResult.OK || viewer.Modified)
                {
                    await GenerateAsync();
                }
            }
        };

        UniversalContextMenuService.AttachToGrid(
            detalleGrid,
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
                    ExecuteAsync = async sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var dlg = new TicketViewerDialog(_services, p);
                            if (dlg.ShowDialog(this) == DialogResult.OK || dlg.Modified) await GenerateAsync();
                        }
                    }
                },
                new ContextActionSpec
                {
                    Text = "Modificar Ticket...",
                    Icon = AppIcon.EditTicket,
                    IconTint = AppTheme.NavyDark,
                    Group = 10,
                    RequiresRow = true,
                    RequiredPermission = AccionAutorizacion.ModificarRegistro,
                    IsVisible = sel => sel is Pesaje,
                    ExecuteAsync = async sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var dlg = new TicketEditorDialog(_services, TicketEditorMode.EditHistorical, p);
                            if (dlg.ShowDialog(this) == DialogResult.OK) await GenerateAsync();
                        }
                    }
                },
                new ContextActionSpec
                {
                    Text = "Dividir Ticket en 2...",
                    Icon = AppIcon.Split,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 10,
                    RequiresRow = true,
                    IsVisible = sel => sel is Pesaje p && !p.Anulado && p.Neto >= 2 &&
                                       PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.AgregarRegistro) &&
                                       PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ModificarRegistro),
                    ExecuteAsync = async sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var dlg = new SplitTicketDialog(_services, p);
                            if (dlg.ShowDialog(this) == DialogResult.OK) await GenerateAsync();
                        }
                    }
                },
                new ContextActionSpec
                {
                    Text = "Imprimir Ticket...",
                    Icon = AppIcon.Print,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 20,
                    RequiresRow = true,
                    RequiredPermission = AccionAutorizacion.ImprimirTicket,
                    IsVisible = sel => sel is Pesaje,
                    ExecuteAsync = sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var doc = TicketPrinterService.CreateCommercialTicketDocument(p, _services.BasculaActual, _services.ConfigActual, 1, IconCatalog.GetCorporateLogo(), _services.TicketFields);
                            using var prev = new PrintPreviewDialog { Document = doc, Width = 840, Height = 640 };
                            prev.ShowDialog(this);
                        }
                        return Task.CompletedTask;
                    }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Ticket a PDF...",
                    Icon = AppIcon.Pdf,
                    IconTint = AppTheme.AccentDanger,
                    Group = 20,
                    RequiresRow = true,
                    IsVisible = sel => sel is Pesaje,
                    ExecuteAsync = sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var sfd = new SaveFileDialog { Filter = "Documento PDF|*.pdf", FileName = $"Ticket_Folio_{p.FolioPesaje:D6}_{p.Patente}.pdf" };
                            if (sfd.ShowDialog(this) == DialogResult.OK)
                            {
                                TicketPrinterService.ExportCommercialTicketToPdf(sfd.FileName, p, _services.BasculaActual, _services.ConfigActual, false, _services.TicketFields);
                                MessageBox.Show(this, $"Ticket exportado a PDF:\r\n{sfd.FileName}", "Exportar PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                        return Task.CompletedTask;
                    }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Ticket a Excel (.xlsx)...",
                    Icon = AppIcon.ExportExcel,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 20,
                    RequiresRow = true,
                    IsVisible = sel => sel is Pesaje,
                    ExecuteAsync = sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var sfd = new SaveFileDialog { Filter = "Excel OpenXML|*.xlsx", FileName = $"Ticket_Folio_{p.FolioPesaje:D6}_{p.Patente}.xlsx" };
                            if (sfd.ShowDialog(this) == DialogResult.OK)
                            {
                                TicketPrinterService.ExportCommercialTicketToXlsx(sfd.FileName, p, _services.BasculaActual, _services.ConfigActual, false, _services.TicketFields);
                                MessageBox.Show(this, $"Ticket exportado a Excel:\r\n{sfd.FileName}", "Exportar Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                        return Task.CompletedTask;
                    }
                },
                new ContextActionSpec
                {
                    Text = "Segmentar por esta Patente",
                    Icon = AppIcon.Filter,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 30,
                    RequiresRow = true,
                    IsVisible = sel => sel is Pesaje p && !string.IsNullOrWhiteSpace(p.Patente),
                    ExecuteAsync = sel => { if (sel is Pesaje p) _cmbPatente.Text = p.Patente; return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Imprimir / Vista Previa Análisis...",
                    Icon = AppIcon.Print,
                    IconTint = AppTheme.NavyDark,
                    Group = 40,
                    RequiredPermission = AccionAutorizacion.ImprimirTicket,
                    IsVisible = _ => _currentReport is not null,
                    ExecuteAsync = _ => { PrintReport(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Análisis a PDF...",
                    Icon = AppIcon.Pdf,
                    IconTint = AppTheme.AccentDanger,
                    Group = 40,
                    IsVisible = _ => _currentReport is not null,
                    ExecuteAsync = async _ => { await ExportPdfAsync(); }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Informe Completo (Todos los Campos) PDF...",
                    Icon = AppIcon.Pdf,
                    IconTint = AppTheme.NavyDark,
                    Group = 40,
                    IsVisible = _ => _lastAnalytics is not null && !_services.TicketFields.MostrarFardos,
                    ExecuteAsync = async _ => { await ExportPdfAsync(includeHiddenFields: true); }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Libro KPI a Excel (.xlsx)...",
                    Icon = AppIcon.ExportExcel,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 40,
                    IsVisible = _ => _lastAnalytics is not null,
                    ExecuteAsync = async _ => { await ExportExcelAsync(); }
                }
            ],
            exportTitle: "PANEL ANALÍTICO KPI Y DETALLE DE PESAJES",
            sheetName: "Detalle_BI",
            refreshAsync: GenerateAsync,
            allowPrint: false,
            allowExports: false);
    }

    private void AttachUniversalReportContextMenus()
    {
        UniversalContextMenuService.AttachToGrid(
            _grid,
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
                    ExecuteAsync = async sel =>
                    {
                        if (sel is Pesaje p)
                        {
                            using var dlg = new TicketViewerDialog(_services, p);
                            if (dlg.ShowDialog(this) == DialogResult.OK || dlg.Modified) await GenerateAsync();
                        }
                    }
                },
                new ContextActionSpec
                {
                    Text = "Imprimir / Vista Previa Informe...",
                    Icon = AppIcon.Print,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 40,
                    RequiredPermission = AccionAutorizacion.ImprimirTicket,
                    IsVisible = _ => _currentHeaders.Count > 0,
                    ExecuteAsync = _ => { PrintReport(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Informe Estándar PDF...",
                    Icon = AppIcon.Pdf,
                    IconTint = AppTheme.AccentDanger,
                    Group = 40,
                    IsVisible = _ => _currentHeaders.Count > 0,
                    ExecuteAsync = async _ => { await ExportPdfAsync(); }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Informe Estándar Excel (.xlsx)...",
                    Icon = AppIcon.ExportExcel,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 40,
                    IsVisible = _ => _currentHeaders.Count > 0,
                    ExecuteAsync = async _ => { await ExportExcelAsync(); }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Informe CSV...",
                    Icon = AppIcon.List,
                    IconTint = AppTheme.TextPrimary,
                    Group = 40,
                    IsVisible = _ => _currentHeaders.Count > 0,
                    ExecuteAsync = async _ => { await ExportCsvAsync(); }
                }
            ],
            exportTitle: "INFORME OPERATIVO DE PESAJES",
            sheetName: "Informe",
            refreshAsync: GenerateAsync,
            allowPrint: false,
            allowExports: false);

        void AttachSegmentMenu(DataGridView segGrid, string title, string sheet, ComboBox slicerCombo)
        {
            UniversalContextMenuService.AttachToGrid(
                segGrid,
                () => _services.UsuarioActual,
                customActions:
                [
                    new ContextActionSpec
                    {
                        Text = "Filtrar BI por este Segmento",
                        Icon = AppIcon.Filter,
                        IconTint = AppTheme.NavyPrimary,
                        Group = 10,
                        RequiresRow = true,
                        IsVisible = _ => segGrid.CurrentRow is not null && !string.IsNullOrWhiteSpace(segGrid.CurrentRow.Cells[1].Value?.ToString()),
                        ExecuteAsync = _ =>
                        {
                            string nombre = segGrid.CurrentRow?.Cells[1].Value?.ToString() ?? string.Empty;
                            string clave = segGrid.CurrentRow?.Cells[0].Value?.ToString() ?? string.Empty;
                            slicerCombo.Text = segGrid == _gridPatente ? clave : nombre;
                            return Task.CompletedTask;
                        }
                    },
                    new ContextActionSpec
                    {
                        Text = "Exportar Libro KPI Completo (6 Hojas .xlsx)...",
                        Icon = AppIcon.ExportExcel,
                        IconTint = AppTheme.AccentEmerald,
                        Group = 85,
                        IsVisible = _ => _lastAnalytics is not null,
                        ExecuteAsync = async _ => { await ExportExcelAsync(); }
                    }
                ],
                exportTitle: title,
                exportSubtitleProvider: () => $"Período: {_dtDesde.Value:dd/MM/yyyy} al {_dtHasta.Value:dd/MM/yyyy}",
                sheetName: sheet,
                refreshAsync: GenerateAsync);
        }

        AttachSegmentMenu(_gridCliente, "SEGMENTACIÓN POR CLIENTE", "Por_Cliente", _cmbCliente);
        AttachSegmentMenu(_gridProveedor, "SEGMENTACIÓN POR PROVEEDOR / ORIGEN", "Por_Proveedor", _cmbProveedor);
        AttachSegmentMenu(_gridProducto, "SEGMENTACIÓN POR PRODUCTO", "Por_Producto", _cmbProducto);
        AttachSegmentMenu(_gridPatente, "SEGMENTACIÓN POR PATENTE", "Por_Patente", _cmbPatente);
        AttachSegmentMenu(_gridDestino, "SEGMENTACIÓN POR DESTINO", "Por_Destino", _cmbDestino);
        AttachSegmentMenu(_gridTransp, "SEGMENTACIÓN POR TRANSPORTISTA", "Por_Transportista", _cmbTransp);
        AttachSegmentMenu(_gridChofer, "SEGMENTACIÓN POR CHOFER", "Por_Chofer", _cmbChofer);

        UniversalContextMenuService.AttachToControl(
            _chartCanvas,
            () => _services.UsuarioActual,
            [
                new ContextActionSpec
                {
                    Text = "Imprimir Análisis / Informe Actual...",
                    Icon = AppIcon.Print,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 10,
                    RequiredPermission = AccionAutorizacion.ImprimirTicket,
                    IsVisible = _ => _lastAnalytics is not null,
                    ExecuteAsync = _ => { PrintReport(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Análisis a PDF...",
                    Icon = AppIcon.Pdf,
                    IconTint = AppTheme.AccentDanger,
                    Group = 10,
                    IsVisible = _ => _lastAnalytics is not null,
                    ExecuteAsync = async _ => { await ExportPdfAsync(); }
                },
                new ContextActionSpec
                {
                    Text = "Exportar Libro KPI a Excel (.xlsx)...",
                    Icon = AppIcon.ExportExcel,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 10,
                    IsVisible = _ => _lastAnalytics is not null,
                    ExecuteAsync = async _ => { await ExportExcelAsync(); }
                },
                new ContextActionSpec
                {
                    Text = "Actualizar Datos y Gráficos",
                    Icon = AppIcon.Refresh,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 20,
                    ExecuteAsync = _ => GenerateAsync()
                }
            ]);

        ApplyFardosColumnsVisibility();
    }

    private void ApplyFardosColumnsVisibility()
    {
        bool show = _services.TicketFields.MostrarFardos;
        if (_chkVerFardos.Checked != show)
        {
            _chkVerFardos.Checked = show;
        }
        if (_detalleBiGrid is not null && _detalleBiGrid.Columns.Count > 7)
        {
            _detalleBiGrid.Columns[7].Visible = show;
        }
        foreach (DataGridView segGrid in new[] { _gridCliente, _gridProveedor, _gridProducto, _gridPatente, _gridDestino, _gridTransp, _gridChofer })
        {
            if (segGrid.Columns.Count > 3)
            {
                segGrid.Columns[3].Visible = show;
            }
        }
    }

    private void PopulateSlicerDropdowns(List<Pesaje> rows)
    {
        _suppressReactive = true;
        try
        {
            FillComboKeepingSelection(_cmbPatente, rows.Select(r => r.Patente).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x), "(Todas)");
            FillComboKeepingSelection(_cmbProveedor,
                rows.Select(r => string.IsNullOrWhiteSpace(r.NombreOrigen) ? r.NombreTransportista : r.NombreOrigen)
                    .Where(x => !string.IsNullOrWhiteSpace(x) && !string.Equals(x.Trim(), "(SIN ORIGEN)", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x));
            FillComboKeepingSelection(_cmbCliente, rows.Select(r => r.NombreCliente).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x));
            FillComboKeepingSelection(_cmbProducto, rows.Select(r => r.NombreProducto).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x));
            FillComboKeepingSelection(_cmbDestino, rows.Select(r => r.NombreDestino).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x));
            FillComboKeepingSelection(_cmbTransp, rows.Select(r => r.NombreTransportista).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x));
            FillComboKeepingSelection(_cmbChofer, rows.Select(r => r.NombreChofer).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x));
            FillComboKeepingSelection(_cmbOperador,
                rows.SelectMany(r => new[] { r.NombreUsuarioSalida, r.NombreUsuarioIngreso })
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x));
        }
        finally
        {
            _suppressReactive = false;
        }
    }

    private static void FillComboKeepingSelection(ComboBox cmb, IEnumerable<string> values, string allLabel = "(Todos)")
    {
        string prev = cmb.Text;
        cmb.Items.Clear();
        cmb.Items.Add(allLabel);
        foreach (string v in values) cmb.Items.Add(v.Trim());
        int idx = cmb.FindStringExact(prev);
        cmb.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void ApplyReactiveIfReady()
    {
        if (_suppressReactive) return;
        ReportModeItem mode = SelectedMode;
        if (mode.Key == "BI_PANEL" && _rawRangeCache.Count > 0)
        {
            ApplyAnalyticsFilters();
        }
        else if (mode.Key is "RESUMEN_GEN" or "DETALLE_TICKETS" or "POR_PATENTE" or "POR_CLIENTE" or "POR_PROVEEDOR"
                 or "POR_PRODUCTO" or "POR_DESTINO" or "POR_TRANSP" or "POR_CHOFER" or "POR_OPERADOR" or "FARDOS" or "COMPARATIVO"
                 && _rawRangeCache.Count > 0)
        {
            RenderOperationalReport(mode);
        }
    }

    private ReportFilterCriteria BuildCriteria() => new()
    {
        Desde = _dtDesde.Value.Date,
        Hasta = _dtHasta.Value.Date,
        Patente = _cmbPatente.Text,
        ProveedorOrigen = _cmbProveedor.Text,
        Cliente = _cmbCliente.Text,
        Producto = _cmbProducto.Text,
        Destino = _cmbDestino.Text,
        Transportista = _cmbTransp.Text,
        Chofer = _cmbChofer.Text,
        Operador = _cmbOperador.Text,
        Folio = int.TryParse(_txtFolio.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int folVal) && folVal > 0 ? folVal : null,
        TipoPesaje = _cmbTipoOp.SelectedIndex switch
        {
            1 => TipoPesaje.Recepcion,
            2 => TipoPesaje.Despacho,
            3 => TipoPesaje.MovimientoInterno,
            _ => null
        },
        Estado = _cmbEstado.SelectedIndex switch
        {
            1 => EstadoTicketFiltro.Todos,
            2 => EstadoTicketFiltro.SoloAnulados,
            3 => EstadoTicketFiltro.EnProceso,
            _ => EstadoTicketFiltro.SoloActivos
        },
        TextoLibre = _txtFiltroClave.Text
    };

    private void ApplyAnalyticsFilters()
    {
        ReportFilterCriteria criteria = BuildCriteria();
        AnalyticsResult res = AnalyticsCalculator.FilterAndAnalyze(_rawRangeCache, criteria, _transitoCount);
        _lastAnalytics = res;

        ReportKpiSummary k = res.Kpis;
        _kpiValues[0].Text = $"{k.TotalTickets:N0}  ({k.CantidadVehiculosUnicos:N0} pat.)";
        _kpiSubs[0].Text = _services.TicketFields.MostrarFardos
            ? $"Act: {k.TicketsActivos:N0} | Proc: {k.TicketsEnProceso:N0} | Fardos: {k.TotalFardos:N0}"
            : $"Act: {k.TicketsActivos:N0} | Proc: {k.TicketsEnProceso:N0} | Anul: {k.TicketsAnulados:N0}";

        _kpiValues[1].Text = $"{k.ToneladasNetas:N2} t";
        _kpiSubs[1].Text = $"{k.TotalNetoKg:N0} kg  |  Br: {k.TotalBrutoKg / 1000.0:N1}t / Ta: {k.TotalTaraKg / 1000.0:N1}t";

        _kpiValues[2].Text = $"{k.RecepcionesToneladas:N1} / {k.DespachosToneladas:N1} / {k.MovInternosToneladas:N1} t";
        _kpiSubs[2].Text = $"{k.RecepcionesCount:N0} Rec  |  {k.DespachosCount:N0} Desp  |  {k.MovInternosCount:N0} Int";

        _kpiValues[3].Text = $"{k.PromedioNetoKg:N0} kg";
        _kpiSubs[3].Text = $"Máx: {k.MaximoNetoKg:N0} | Mín: {k.MinimoNetoKg:N0} | Div: {k.DivisionesDerivadas:N0}";

        _kpiValues[4].Text = k.TopPatente;
        _kpiSubs[4].Text = $"Cli: {k.TopCliente}";

        if (_detalleBiGrid is not null)
        {
            _detalleBiGrid.Rows.Clear();
            foreach (Pesaje p in res.Filtrados.Take(5000))
            {
                int idx = _detalleBiGrid.Rows.Add(
                    p.FolioPesaje.ToString("D6", CultureInfo.InvariantCulture),
                    p.FechaSalida.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    p.Patente,
                    TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje),
                    p.NombreCliente,
                    string.IsNullOrWhiteSpace(p.NombreOrigen) ? p.NombreTransportista : p.NombreOrigen,
                    p.NombreProducto,
                    p.Fardos,
                    $"{p.Bruto:N0}",
                    $"{p.Tara:N0}",
                    $"{p.Neto:N0}",
                    p.Anulado ? "ANULADO" : "ACTIVO");
                DataGridViewRow row = _detalleBiGrid.Rows[idx];
                row.Tag = p;
                row.Cells[0].Style.Font = AppTheme.FontBodyBold;
                row.Cells[8].Style.Font = AppTheme.FontBodyBold;
                row.Cells[9].Style.Font = AppTheme.FontBodyBold;
                row.Cells[10].Style.Font = AppTheme.FontBodyBoldLarge;
                if (p.Anulado) row.DefaultCellStyle.ForeColor = AppTheme.AccentDanger;
                else row.Cells[10].Style.ForeColor = AppTheme.NavyDark;
            }
        }

        FillSegmentGrid(_gridCliente, res.PorCliente, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridProveedor, res.PorProveedorOrigen, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridProducto, res.PorProducto, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridPatente, res.PorPatente, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridDestino, res.PorDestino, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridTransp, res.PorTransportista, AppTheme.FontBodyBoldLarge);
        FillSegmentGrid(_gridChofer, res.PorChofer, AppTheme.FontBodyBoldLarge);
        ApplyFardosColumnsVisibility();
        _chartCanvas.Invalidate();

        _currentTitle = "Panel Analítico KPI y Segmentación de Pesajes";
        _currentReport = BuildAnalyticsStandardReport(includeHiddenFields: false);
        _currentHeaders = _currentReport.Headers.ToList();
        _currentRows = _currentReport.Rows.ToList();

        string fardosTot = _services.TicketFields.MostrarFardos ? $" | Fardos: {k.TotalFardos:N0}" : string.Empty;
        _lblTotals.Text = $"  BI Segmentación: {k.TotalTickets:N0} tickets{fardosTot} | Neto: {k.TotalNetoKg:N0} kg ({k.ToneladasNetas:N2} t) | Top Patente: {k.TopPatente} | Top Producto: {k.TopProducto}";
    }

    private StandardTableReport BuildAnalyticsStandardReport(bool includeHiddenFields)
    {
        AnalyticsResult res = _lastAnalytics ?? AnalyticsCalculator.FilterAndAnalyze([], BuildCriteria());
        ReportKpiSummary k = res.Kpis;
        bool showFardos = _services.TicketFields.MostrarFardos || includeHiddenFields;

        var headers = new List<string> { "N° Folio", "Fecha", "Patente", "Tipo de Pesaje", "Cliente", "Proveedor/Origen", "Producto" };
        if (showFardos) headers.Add("Fardos");
        headers.AddRange(["Bruto (kg)", "Tara (kg)", "Neto (kg)", "Estado"]);

        int off = showFardos ? 1 : 0;
        List<IReadOnlyList<object?>> rows = res.Filtrados.Select(p =>
        {
            var r = new List<object?>(headers.Count)
            {
                p.FolioPesaje, p.FechaSalida.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), p.Patente,
                TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje), p.NombreCliente,
                string.IsNullOrWhiteSpace(p.NombreOrigen) ? p.NombreTransportista : p.NombreOrigen,
                p.NombreProducto
            };
            if (showFardos) r.Add(p.Fardos);
            r.AddRange([p.Bruto, p.Tara, p.Neto, p.Anulado ? "ANULADO" : "ACTIVO"]);
            return (IReadOnlyList<object?>)r;
        }).ToList();

        var totals = new List<object?>(headers.Count)
        {
            "TOTAL", $"{k.TicketsActivos:N0} act.", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty
        };
        if (showFardos) totals.Add(k.TotalFardos);
        totals.AddRange([k.TotalBrutoKg, k.TotalTaraKg, k.TotalNetoKg, string.Empty]);

        var kpis = new List<(string Label, string Value)>
        {
            ("Total Tickets", $"{k.TotalTickets:N0} ({k.TicketsActivos:N0} act.)")
        };
        if (showFardos) kpis.Add(("Fardos Activos", $"{k.TotalFardos:N0}"));
        kpis.Add(("Total Bruto", $"{k.TotalBrutoKg:N0} kg"));
        kpis.Add(("Total Neto", $"{k.ToneladasNetas:N2} t ({k.TotalNetoKg:N0} kg)"));
        kpis.Add(("Top Patente", k.TopPatente));
        kpis.Add(("Top Cliente", k.TopCliente));

        return new StandardTableReport
        {
            Title = "PANEL ANALÍTICO KPI Y SEGMENTACIÓN DE PESAJES",
            Subtitle = $"Período: {_dtDesde.Value:dd/MM/yyyy} al {_dtHasta.Value:dd/MM/yyyy} | Pat: {_cmbPatente.Text} | Cli: {_cmbCliente.Text} | Prod: {_cmbProducto.Text}",
            SheetName = "Detalle_Pesajes",
            Headers = headers,
            Rows = rows,
            TotalsRow = totals,
            Kpis = kpis,
            FolioColumnIndex = 0,
            BoldHighlightColumnIndices = new HashSet<int> { 9 + off },
            Landscape = true
        };
    }

    private static void FillSegmentGrid(DataGridView grid, IReadOnlyList<SegmentSummaryRow> rows, Font netoFont)
    {
        grid.Rows.Clear();
        foreach (SegmentSummaryRow r in rows)
        {
            int idx = grid.Rows.Add(
                r.Clave,
                r.Nombre,
                r.Tickets.ToString("N0", CultureInfo.InvariantCulture),
                r.TotalFardos.ToString("N0", CultureInfo.InvariantCulture),
                r.TotalBrutoKg.ToString("N0", CultureInfo.InvariantCulture),
                r.TotalTaraKg.ToString("N0", CultureInfo.InvariantCulture),
                r.TotalNetoKg.ToString("N0", CultureInfo.InvariantCulture),
                r.ToneladasNetas.ToString("N2", CultureInfo.InvariantCulture),
                r.PromedioNetoKg.ToString("N0", CultureInfo.InvariantCulture),
                $"{r.PorcentajeNeto:N1}%");
            grid.Rows[idx].Cells[4].Style.Font = AppTheme.FontBodyBold;
            grid.Rows[idx].Cells[5].Style.Font = AppTheme.FontBodyBold;
            grid.Rows[idx].Cells[6].Style.Font = netoFont;
            grid.Rows[idx].Cells[6].Style.ForeColor = AppTheme.NavyDark;
        }
    }

    private void PaintAnalyticsCharts(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(AppTheme.SurfaceCard);

        if (_lastAnalytics is null)
        {
            g.DrawString("Presione 'Generar / Analizar' para visualizar gráficos KPI.", AppTheme.FontBodyBold, Brushes.Gray, 24, 24);
            return;
        }

        int w = _chartCanvas.ClientSize.Width;
        int h = _chartCanvas.ClientSize.Height;
        if (w < 240 || h < 160) return;

        int midX = w / 2;
        int midY = h / 2;
        bool useMonthly = _lastAnalytics.TendenciaDiaria.Count > 35 && _lastAnalytics.TendenciaMensual.Count > 1;
        IReadOnlyList<DailyTrendPoint> trend = useMonthly ? _lastAnalytics.TendenciaMensual : _lastAnalytics.TendenciaDiaria;
        DrawTrendSeries(g, new Rectangle(12, 10, midX - 18, midY - 14),
            useMonthly ? "Evolución Mensual de Tonelaje (t)" : "Evolución Diaria de Tonelaje (t)",
            trend, useMonthly ? "MMM yy" : "dd/MM");
        DrawHorizontalBars(g, new Rectangle(midX + 6, 10, w - midX - 18, midY - 14), "Distribución por Tipo de Pesaje (t)", _lastAnalytics.PorTipoPesaje.Take(5).ToList(), AppTheme.AccentEmerald);
        DrawHorizontalBars(g, new Rectangle(12, midY + 4, midX - 18, h - midY - 16), "Top Productos por Tonelaje Neto (t)", _lastAnalytics.PorProducto.Take(6).ToList(), AppTheme.GoldAccent);
        DrawHorizontalBars(g, new Rectangle(midX + 6, midY + 4, w - midX - 18, h - midY - 16), "Top Clientes por Tonelaje Neto (t)", _lastAnalytics.PorCliente.Take(6).ToList(), AppTheme.NavyPrimary);
    }

    private static void DrawTrendSeries(Graphics g, Rectangle bounds, string title, IReadOnlyList<DailyTrendPoint> points, string dateFmt)
    {
        using var borderPen = new Pen(AppTheme.BorderSubtle);
        g.DrawRectangle(borderPen, bounds);
        using var titleBrush = new SolidBrush(AppTheme.NavyDark);
        using var linePen = new Pen(AppTheme.NavyPrimary, 2.2f);
        using var ptBrush = new SolidBrush(AppTheme.GoldAccent);
        g.DrawString(title, AppTheme.FontChartTitle, titleBrush, bounds.X + 12, bounds.Y + 8);
        if (points.Count == 0)
        {
            g.DrawString("Sin serie temporal en el filtro actual.", AppTheme.FontBody, Brushes.Gray, bounds.X + 12, bounds.Y + 38);
            return;
        }

        IReadOnlyList<DailyTrendPoint> slice = points.Count > 18 ? points.TakeLast(18).ToList() : points;
        double maxT = Math.Max(0.1, slice.Max(p => p.ToneladasNetas));
        int left = bounds.X + 46;
        int top = bounds.Y + 36;
        int plotW = Math.Max(40, bounds.Width - 64);
        int plotH = Math.Max(36, bounds.Height - 62);
        using var axisPen = new Pen(AppTheme.BorderSubtle, 1f);
        g.DrawLine(axisPen, left, top, left, top + plotH);
        g.DrawLine(axisPen, left, top + plotH, left + plotW, top + plotH);
        g.DrawString($"{maxT:N1}t", AppTheme.FontSmallBold, Brushes.Gray, bounds.X + 6, top - 4);
        g.DrawString("0t", AppTheme.FontSmallBold, Brushes.Gray, bounds.X + 18, top + plotH - 10);

        var coords = new PointF[slice.Count];
        for (int i = 0; i < slice.Count; i++)
        {
            float px = slice.Count == 1 ? left + plotW / 2f : left + (plotW * i / (float)(slice.Count - 1));
            float py = top + plotH - (float)(plotH * (slice[i].ToneladasNetas / maxT));
            coords[i] = new PointF(px, py);
        }
        if (coords.Length >= 2) g.DrawLines(linePen, coords);
        for (int i = 0; i < coords.Length; i++)
        {
            g.FillEllipse(ptBrush, coords[i].X - 3.5f, coords[i].Y - 3.5f, 7f, 7f);
            if (i == 0 || i == coords.Length - 1 || i % Math.Max(1, coords.Length / 4) == 0)
            {
                g.DrawString(slice[i].Fecha.ToString(dateFmt, CultureInfo.InvariantCulture), AppTheme.FontSmall, Brushes.DimGray, coords[i].X - 16, top + plotH + 4);
            }
        }
    }

    private static void DrawHorizontalBars(Graphics g, Rectangle bounds, string title, IReadOnlyList<SegmentSummaryRow> items, Color barColor)
    {
        using var borderPen = new Pen(AppTheme.BorderSubtle);
        g.DrawRectangle(borderPen, bounds);
        using var titleBrush = new SolidBrush(AppTheme.NavyDark);
        using var barBrush = new SolidBrush(barColor);
        using var txtBrush = new SolidBrush(AppTheme.TextPrimary);

        g.DrawString(title, AppTheme.FontChartTitle, titleBrush, bounds.X + 12, bounds.Y + 8);
        if (items.Count == 0)
        {
            g.DrawString("Sin datos para el segmento actual.", AppTheme.FontBody, Brushes.Gray, bounds.X + 12, bounds.Y + 38);
            return;
        }

        double maxVal = Math.Max(0.01, items.Max(x => x.ToneladasNetas));
        int topY = bounds.Y + 36;
        int rowH = Math.Min(32, Math.Max(20, (bounds.Height - 46) / items.Count));
        int labelW = Math.Min(175, (int)(bounds.Width * 0.36));
        int chartW = Math.Max(50, bounds.Width - labelW - 98);

        for (int i = 0; i < items.Count; i++)
        {
            SegmentSummaryRow item = items[i];
            int y = topY + i * rowH;
            string name = item.Nombre.Length > 21 ? item.Nombre[..19] + ".." : item.Nombre;
            g.DrawString(name, AppTheme.FontSmallBold, txtBrush, bounds.X + 10, y + 3);

            int bw = (int)Math.Max(4, chartW * (item.ToneladasNetas / maxVal));
            g.FillRectangle(barBrush, bounds.X + labelW, y + 3, bw, Math.Max(11, rowH - 8));
            g.DrawString($"{item.ToneladasNetas:N1} t ({item.PorcentajeNeto:N0}%)", AppTheme.FontSmallBold, titleBrush, bounds.X + labelW + bw + 6, y + 3);
        }
    }

    private async Task ResetFiltersAsync()
    {
        _suppressReactive = true;
        _dtDesde.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _dtHasta.Value = DateTime.Today;
        _cmbPatente.SelectedIndex = 0; _cmbPatente.Text = "(Todas)";
        _cmbProveedor.SelectedIndex = 0; _cmbProveedor.Text = "(Todos)";
        _cmbCliente.SelectedIndex = 0; _cmbCliente.Text = "(Todos)";
        _cmbProducto.SelectedIndex = 0; _cmbProducto.Text = "(Todos)";
        _cmbDestino.SelectedIndex = 0; _cmbDestino.Text = "(Todos)";
        _cmbTransp.SelectedIndex = 0; _cmbTransp.Text = "(Todos)";
        _cmbChofer.SelectedIndex = 0; _cmbChofer.Text = "(Todos)";
        _cmbOperador.SelectedIndex = 0; _cmbOperador.Text = "(Todos)";
        _cmbTipoOp.SelectedIndex = 0;
        _cmbEstado.SelectedIndex = 0;
        _txtFolio.Text = string.Empty;
        _txtFiltroClave.Text = string.Empty;
        _suppressReactive = false;
        await GenerateAsync();
    }

    private void PopulatePesajesReport(List<Pesaje> items, string title)
    {
        bool showFardos = _services.TicketFields.MostrarFardos;
        long totalBruto = items.Sum(x => (long)x.Bruto);
        long totalTara = items.Sum(x => (long)x.Tara);
        long totalNeto = items.Sum(x => (long)x.Neto);
        long totalFardos = items.Sum(x => (long)x.Fardos);

        var headers = new List<string> { "N° Folio", "Fecha", "Hora", "Patente", "Tipo de Pesaje", "Cliente", "Producto", "Transportista" };
        if (showFardos) headers.Add("Fardos");
        headers.AddRange(["Bruto (kg)", "Tara (kg)", "Neto (kg)"]);

        int off = showFardos ? 1 : 0;
        List<IReadOnlyList<object?>> rows = items.Select(p =>
        {
            var r = new List<object?>(headers.Count)
            {
                p.FolioPesaje, p.FechaSalida.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), p.HoraSalida,
                p.Patente, TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje),
                p.NombreCliente, p.NombreProducto, p.NombreTransportista
            };
            if (showFardos) r.Add(p.Fardos);
            r.AddRange([p.Bruto, p.Tara, p.Neto]);
            return (IReadOnlyList<object?>)r;
        }).ToList();

        var totals = new List<object?>(headers.Count)
        {
            "TOTAL", $"{items.Count:N0} reg.", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty
        };
        if (showFardos) totals.Add(totalFardos);
        totals.AddRange([totalBruto, totalTara, totalNeto]);

        string fardosTxt = showFardos ? $" | Fardos: {totalFardos:N0}" : string.Empty;
        string summary = $"{title}: {items.Count:N0} pesajes{fardosTxt} | Bruto: {totalBruto:N0} kg | Tara: {totalTara:N0} kg | Neto: {totalNeto:N0} kg ({totalNeto / 1000.0:N2} t)";
        SetGrid(headers, rows, summary, title, rowTags: items, totalsRow: totals);
        if (_currentReport is not null)
        {
            _currentReport = new StandardTableReport
            {
                Title = _currentReport.Title,
                Subtitle = _currentReport.Subtitle,
                SheetName = "Informe",
                Headers = _currentReport.Headers,
                Rows = _currentReport.Rows,
                TotalsRow = totals,
                Kpis = [("Pesajes", $"{items.Count:N0}"), ("Bruto", $"{totalBruto:N0} kg"), ("Tara", $"{totalTara:N0} kg"), ("Neto", $"{totalNeto:N0} kg ({totalNeto / 1000.0:N2} t)")],
                FolioColumnIndex = 0,
                BoldHighlightColumnIndices = new HashSet<int> { 10 + off },
                Landscape = true
            };
        }
    }

    private void SetGrid(IReadOnlyList<string> headers, List<IReadOnlyList<object?>> rows, string summary, string title, IReadOnlyList<object>? rowTags = null, IReadOnlyList<object?>? totalsRow = null)
    {
        _currentTitle = title;
        _currentHeaders = headers.ToList();
        _currentRows = rows;
        int? folioCol = null;
        var boldCols = new List<int>();
        var largerCols = new HashSet<int>();
        var rightCols = new List<int>();

        for (int c = 0; c < headers.Count; c++)
        {
            string h = headers[c];
            if (h.Contains("Folio", StringComparison.OrdinalIgnoreCase)) folioCol ??= c;
            if (h.Contains("Bruto", StringComparison.OrdinalIgnoreCase) || h.Contains("Tara", StringComparison.OrdinalIgnoreCase))
            {
                boldCols.Add(c);
                rightCols.Add(c);
            }
            if (h.Contains("Neto", StringComparison.OrdinalIgnoreCase))
            {
                largerCols.Add(c);
                rightCols.Add(c);
            }
            if (h.Contains("Fardos", StringComparison.OrdinalIgnoreCase) || h.Contains("Pesajes", StringComparison.OrdinalIgnoreCase))
            {
                rightCols.Add(c);
            }
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, ReadOnly = true });
        }

        for (int rIdx = 0; rIdx < rows.Count; rIdx++)
        {
            IReadOnlyList<object?> r = rows[rIdx];
            object[] formatted = new object[r.Count];
            for (int c = 0; c < r.Count; c++)
            {
                if (folioCol == c && r[c] is int fInt)
                {
                    formatted[c] = fInt.ToString("D6", CultureInfo.InvariantCulture);
                }
                else
                {
                    formatted[c] = r[c] is int iv ? iv.ToString("N0", CultureInfo.InvariantCulture) : r[c] ?? string.Empty;
                }
            }
            int added = _grid.Rows.Add(formatted);
            DataGridViewRow gridRow = _grid.Rows[added];
            if (rowTags is not null && rIdx < rowTags.Count) gridRow.Tag = rowTags[rIdx];
            if (folioCol.HasValue) gridRow.Cells[folioCol.Value].Style.Font = AppTheme.FontBodyBold;
            foreach (int bc in boldCols) gridRow.Cells[bc].Style.Font = AppTheme.FontBodyBold;
            foreach (int lc in largerCols)
            {
                gridRow.Cells[lc].Style.Font = AppTheme.FontBodyBoldLarge;
                gridRow.Cells[lc].Style.ForeColor = AppTheme.NavyDark;
            }
        }
        _lblTotals.Text = "  " + summary;
        _currentReport = new StandardTableReport
        {
            Title = title.ToUpperInvariant(),
            Subtitle = $"Período: {_dtDesde.Value:dd/MM/yyyy} al {_dtHasta.Value:dd/MM/yyyy} | {summary}",
            SheetName = "Informe",
            Headers = _currentHeaders,
            Rows = _currentRows,
            TotalsRow = totalsRow,
            Kpis = [("Resumen", summary)],
            FolioColumnIndex = folioCol,
            BoldHighlightColumnIndices = largerCols,
            Landscape = _currentHeaders.Count >= 6
        };
    }

    private void PrintReport()
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ImprimirTicket))
        {
            MessageBox.Show(this, "No está autorizado para imprimir informes.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        StandardTableReport? rep = SelectedMode.Key == "BI_PANEL" ? BuildAnalyticsStandardReport(includeHiddenFields: false) : _currentReport;
        if (rep is null || rep.Headers.Count == 0) return;
        UniversalContextMenuService.PrintStandardReportInteractive(this, rep);
    }

    private Task ExportPdfAsync(bool includeHiddenFields = false)
    {
        StandardTableReport? rep = SelectedMode.Key == "BI_PANEL" ? BuildAnalyticsStandardReport(includeHiddenFields) : _currentReport;
        if (rep is null || rep.Headers.Count == 0) return Task.CompletedTask;
        return UniversalContextMenuService.ExportReportToPdfInteractiveAsync(this, rep, $"Informe_PesajeProCamion_{DateTime.Today:yyyyMMdd}.pdf");
    }

    private async Task ExportExcelAsync()
    {
        if (SelectedMode.Key == "BI_PANEL" && _lastAnalytics is not null)
        {
            try
            {
                using var sfd = new SaveFileDialog { Filter = "Excel OpenXML|*.xlsx", FileName = $"Analisis_KPI_Pesajes_{DateTime.Today:yyyyMMdd}.xlsx" };
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                string path = sfd.FileName;
                ReportFilterCriteria crit = BuildCriteria();
                AnalyticsResult analytics = _lastAnalytics;
                bool includeFardos = _services.TicketFields.MostrarFardos;
                UseWaitCursor = true;
                await Task.Run(() => DataExporter.ExportAnalyticsWorkbookToXlsx(path, crit, analytics, analytics.Filtrados, includeFardos)).ConfigureAwait(true);
                MessageBox.Show(this, $"Libro Excel analítico (KPI + Detalle + Segmentación) exportado:\r\n{path}", "Exportar Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Reports.ExportAnalyticsXlsx", "Error exportando libro analítico Excel", ex);
                MessageBox.Show(this, $"Error exportando a Excel:\r\n{ex.Message}", "Error Excel", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed) UseWaitCursor = false;
            }
            return;
        }

        if (_currentReport is null || _currentReport.Headers.Count == 0) return;
        await UniversalContextMenuService.ExportReportToXlsxInteractiveAsync(this, _currentReport, $"Informe_{DateTime.Today:yyyyMMdd}.xlsx");
    }

    private Task ExportCsvAsync()
    {
        StandardTableReport? rep = SelectedMode.Key == "BI_PANEL" ? BuildAnalyticsStandardReport(includeHiddenFields: false) : _currentReport;
        if (rep is null || rep.Headers.Count == 0) return Task.CompletedTask;
        return UniversalContextMenuService.ExportReportToCsvInteractiveAsync(this, rep, $"Informe_{DateTime.Today:yyyyMMdd}.csv");
    }
}
