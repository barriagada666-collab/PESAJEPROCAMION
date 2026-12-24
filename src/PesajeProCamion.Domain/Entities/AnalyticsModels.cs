namespace PesajeProCamion.Domain.Entities;

public enum EstadoTicketFiltro
{
    SoloActivos = 0,
    Todos = 1,
    SoloAnulados = 2,
    EnProceso = 3
}

public sealed class ReportFilterCriteria
{
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public string? Patente { get; set; }
    public string? ProveedorOrigen { get; set; }
    public string? Transportista { get; set; }
    public string? Cliente { get; set; }
    public string? Producto { get; set; }
    public string? Destino { get; set; }
    public string? Chofer { get; set; }
    public string? Operador { get; set; }
    public int? Folio { get; set; }
    public TipoPesaje? TipoPesaje { get; set; }
    public EstadoTicketFiltro Estado { get; set; } = EstadoTicketFiltro.SoloActivos;
    public string? TextoLibre { get; set; }
}

public sealed record ReportKpiSummary(
    int TotalTickets,
    int TicketsActivos,
    int TicketsAnulados,
    int TicketsEnProceso,
    long TotalBrutoKg,
    long TotalTaraKg,
    long TotalNetoKg,
    double ToneladasNetas,
    double PromedioNetoKg,
    int MaximoNetoKg,
    int MinimoNetoKg,
    string TopPatente,
    string TopCliente,
    string TopProducto,
    string TopProveedorOrigen,
    long TotalFardos = 0,
    int CantidadVehiculosUnicos = 0,
    int RecepcionesCount = 0,
    double RecepcionesToneladas = 0.0,
    int DespachosCount = 0,
    double DespachosToneladas = 0.0,
    int MovInternosCount = 0,
    double MovInternosToneladas = 0.0,
    int DivisionesDerivadas = 0);

public sealed record SegmentSummaryRow(
    string Clave,
    string Nombre,
    int Tickets,
    long TotalBrutoKg,
    long TotalTaraKg,
    long TotalNetoKg,
    double ToneladasNetas,
    double PromedioNetoKg,
    double PorcentajeNeto,
    long TotalFardos = 0);

public sealed record DailyTrendPoint(
    DateTime Fecha,
    int Tickets,
    long TotalNetoKg,
    double ToneladasNetas);

public sealed class AnalyticsResult
{
    public required ReportKpiSummary Kpis { get; init; }
    public required IReadOnlyList<Pesaje> Filtrados { get; init; }
    public required IReadOnlyList<SegmentSummaryRow> PorCliente { get; init; }
    public required IReadOnlyList<SegmentSummaryRow> PorProveedorOrigen { get; init; }
    public required IReadOnlyList<SegmentSummaryRow> PorProducto { get; init; }
    public required IReadOnlyList<SegmentSummaryRow> PorPatente { get; init; }
    public required IReadOnlyList<DailyTrendPoint> TendenciaDiaria { get; init; }
    public IReadOnlyList<SegmentSummaryRow> PorDestino { get; init; } = [];
    public IReadOnlyList<SegmentSummaryRow> PorTransportista { get; init; } = [];
    public IReadOnlyList<SegmentSummaryRow> PorChofer { get; init; } = [];
    public IReadOnlyList<SegmentSummaryRow> PorOperador { get; init; } = [];
    public IReadOnlyList<SegmentSummaryRow> PorTipoPesaje { get; init; } = [];
    public IReadOnlyList<DailyTrendPoint> TendenciaMensual { get; init; } = [];
}
