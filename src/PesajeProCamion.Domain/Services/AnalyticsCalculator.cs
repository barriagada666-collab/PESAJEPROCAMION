using System.Globalization;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Validation;

namespace PesajeProCamion.Domain.Services;

/// <summary>Motor determinístico de segmentación multidimensional y cálculo de KPIs operativos de pesaje.</summary>
public static class AnalyticsCalculator
{
    public static AnalyticsResult FilterAndAnalyze(
        IReadOnlyList<Pesaje> source,
        ReportFilterCriteria? criteria = null,
        int ticketsEnProcesoCount = 0)
    {
        ArgumentNullException.ThrowIfNull(source);
        ReportFilterCriteria f = criteria ?? new ReportFilterCriteria();

        DateTime? desde = f.Desde?.Date;
        DateTime? hasta = f.Hasta?.Date;
        string? patRaw = NormalizeFilter(f.Patente);
        string? patNorm = patRaw is null ? null : ChileanValidators.NormalizarPatente(patRaw);
        string? provFilter = NormalizeFilter(f.ProveedorOrigen);
        string? transpFilter = NormalizeFilter(f.Transportista);
        string? cliFilter = NormalizeFilter(f.Cliente);
        string? prodFilter = NormalizeFilter(f.Producto);
        string? destFilter = NormalizeFilter(f.Destino);
        string? choferFilter = NormalizeFilter(f.Chofer);
        string? operFilter = NormalizeFilter(f.Operador);
        string? freeText = NormalizeFilter(f.TextoLibre);
        int? freeFolio = f.Folio;
        if (!freeFolio.HasValue && freeText is not null && int.TryParse(freeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedFol) && parsedFol > 0 && freeText.Length <= 8)
        {
            // Mantener búsqueda flexible si coincide con folio o guía
        }

        var filtered = new List<Pesaje>();
        foreach (Pesaje p in source)
        {
            DateTime fechaRef = (p.FechaSalida > DateTime.MinValue ? p.FechaSalida : p.FechaIngreso).Date;
            if (desde.HasValue && fechaRef < desde.Value) continue;
            if (hasta.HasValue && fechaRef > hasta.Value) continue;
            if (freeFolio.HasValue && p.FolioPesaje != freeFolio.Value) continue;
            if (f.TipoPesaje.HasValue && p.TipoPesaje != f.TipoPesaje.Value) continue;

            if (f.Estado == EstadoTicketFiltro.SoloActivos && p.Anulado) continue;
            if (f.Estado == EstadoTicketFiltro.SoloAnulados && !p.Anulado) continue;

            if (patNorm is not null && !p.Patente.Contains(patNorm, StringComparison.OrdinalIgnoreCase)) continue;
            if (cliFilter is not null && !MatchesAny(cliFilter, p.Cliente, p.NombreCliente)) continue;
            if (prodFilter is not null && !MatchesAny(prodFilter, p.Producto, p.NombreProducto)) continue;
            if (destFilter is not null && !MatchesAny(destFilter, p.Destino, p.NombreDestino)) continue;
            if (transpFilter is not null && !MatchesAny(transpFilter, p.Transportista, p.NombreTransportista)) continue;
            if (choferFilter is not null && !MatchesAny(choferFilter, p.Chofer, p.NombreChofer)) continue;
            if (operFilter is not null && !MatchesAny(operFilter, p.NombreUsuarioIngreso, p.NombreUsuarioSalida)) continue;
            if (provFilter is not null &&
                !MatchesProveedor(provFilter, p) &&
                !(p.TipoPesaje == TipoPesaje.Recepcion && MatchesAny(provFilter, p.Cliente, p.NombreCliente)))
            {
                continue;
            }
            if (freeText is not null && !MatchesAny(
                    freeText,
                    p.FolioPesaje.ToString(CultureInfo.InvariantCulture),
                    p.FolioPesaje.ToString("D6", CultureInfo.InvariantCulture),
                    p.Patente, p.Acoplado, p.Cliente, p.NombreCliente,
                    p.Producto, p.NombreProducto, p.Origen, p.NombreOrigen,
                    p.Destino, p.NombreDestino, p.Transportista, p.NombreTransportista,
                    p.Chofer, p.NombreChofer, p.GuiaDespacho, p.Observacion1, p.Observacion2))
            {
                continue;
            }

            filtered.Add(p);
        }

        List<Pesaje> activos = filtered.Where(x => !x.Anulado).ToList();
        var activeFolioSet = new HashSet<int>(activos.Select(x => x.FolioPesaje));

        long sumBruto = 0;
        long sumTara = 0;
        long sumNeto = 0;
        long sumFardos = 0;
        int divisionesDerivadas = 0;
        int maxNeto = 0;
        int minNeto = activos.Count > 0 ? int.MaxValue : 0;
        int recCount = 0;
        long recNeto = 0;
        int despCount = 0;
        long despNeto = 0;
        int movCount = 0;
        long movNeto = 0;
        var vehiculosUnicos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Pesaje a in activos)
        {
            bool isSplitChildWithParent = IsSplitChild(a) && (a.FolioOrigen <= 0 || activeFolioSet.Contains(a.FolioOrigen));
            if (isSplitChildWithParent)
            {
                divisionesDerivadas++;
                // Evita duplicar Tara/Bruto cuando padre e hijo dividido están en el mismo conjunto filtrado
                sumBruto += a.Neto;
            }
            else
            {
                sumBruto += a.Bruto;
                sumTara += a.Tara;
            }

            sumNeto += a.Neto;
            sumFardos += Math.Max(0, a.Fardos);
            if (a.Neto > maxNeto) maxNeto = a.Neto;
            if (a.Neto < minNeto) minNeto = a.Neto;

            if (!string.IsNullOrWhiteSpace(a.Patente))
            {
                vehiculosUnicos.Add(ChileanValidators.NormalizarPatente(a.Patente));
            }

            switch (a.TipoPesaje)
            {
                case TipoPesaje.Recepcion:
                    recCount++;
                    recNeto += a.Neto;
                    break;
                case TipoPesaje.Despacho:
                    despCount++;
                    despNeto += a.Neto;
                    break;
                case TipoPesaje.MovimientoInterno:
                    movCount++;
                    movNeto += a.Neto;
                    break;
            }
        }
        if (activos.Count == 0) minNeto = 0;

        int operacionesFisicas = Math.Max(activos.Count > 0 ? 1 : 0, activos.Count - divisionesDerivadas);
        double avgNeto = operacionesFisicas > 0 ? (double)sumNeto / operacionesFisicas : 0.0;

        IReadOnlyList<SegmentSummaryRow> porCliente = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Cliente) ? "(SIN CLIENTE)" : p.Cliente.Trim(),
            p => string.IsNullOrWhiteSpace(p.NombreCliente) ? "(SIN CLIENTE)" : p.NombreCliente.Trim());

        IReadOnlyList<SegmentSummaryRow> porProveedor = BuildSegments(
            activos, activeFolioSet, sumNeto,
            ResolveProveedorKey,
            ResolveProveedorLabel);

        IReadOnlyList<SegmentSummaryRow> porProducto = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Producto) ? "(SIN PRODUCTO)" : p.Producto.Trim(),
            p => string.IsNullOrWhiteSpace(p.NombreProducto) ? "(SIN PRODUCTO)" : p.NombreProducto.Trim());

        IReadOnlyList<SegmentSummaryRow> porPatente = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Patente) ? "(SIN PATENTE)" : p.Patente.Trim(),
            p => string.IsNullOrWhiteSpace(p.Patente) ? "(SIN PATENTE)" : p.Patente.Trim());

        IReadOnlyList<SegmentSummaryRow> porDestino = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Destino) ? "(SIN DESTINO)" : p.Destino.Trim(),
            p => string.IsNullOrWhiteSpace(p.NombreDestino) ? (string.IsNullOrWhiteSpace(p.Destino) ? "(SIN DESTINO)" : p.Destino.Trim()) : p.NombreDestino.Trim());

        IReadOnlyList<SegmentSummaryRow> porTransportista = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Transportista) ? "(SIN TRANSP.)" : p.Transportista.Trim(),
            p => string.IsNullOrWhiteSpace(p.NombreTransportista) ? (string.IsNullOrWhiteSpace(p.Transportista) ? "(SIN TRANSPORTISTA)" : p.Transportista.Trim()) : p.NombreTransportista.Trim());

        IReadOnlyList<SegmentSummaryRow> porChofer = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => string.IsNullOrWhiteSpace(p.Chofer) ? "(SIN CHOFER)" : p.Chofer.Trim(),
            p => string.IsNullOrWhiteSpace(p.NombreChofer) ? (string.IsNullOrWhiteSpace(p.Chofer) ? "(SIN CHOFER)" : p.Chofer.Trim()) : p.NombreChofer.Trim());

        IReadOnlyList<SegmentSummaryRow> porOperador = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => ResolveOperadorName(p),
            p => ResolveOperadorName(p));

        IReadOnlyList<SegmentSummaryRow> porTipo = BuildSegments(
            activos, activeFolioSet, sumNeto,
            p => ((short)p.TipoPesaje).ToString(CultureInfo.InvariantCulture),
            p => TicketCustomizationHelper.FormatTipoPesajeNombre(p.TipoPesaje));

        IReadOnlyList<DailyTrendPoint> tendencia = activos
            .GroupBy(p => (p.FechaSalida > DateTime.MinValue ? p.FechaSalida : p.FechaIngreso).Date)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                long neto = g.Sum(x => (long)x.Neto);
                return new DailyTrendPoint(g.Key, g.Count(), neto, Math.Round(neto / 1000.0, 2));
            })
            .ToList();

        IReadOnlyList<DailyTrendPoint> tendenciaMensual = activos
            .GroupBy(p =>
            {
                DateTime dt = p.FechaSalida > DateTime.MinValue ? p.FechaSalida : p.FechaIngreso;
                return new DateTime(dt.Year, dt.Month, 1);
            })
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                long neto = g.Sum(x => (long)x.Neto);
                return new DailyTrendPoint(g.Key, g.Count(), neto, Math.Round(neto / 1000.0, 2));
            })
            .ToList();

        var kpis = new ReportKpiSummary(
            TotalTickets: filtered.Count,
            TicketsActivos: activos.Count,
            TicketsAnulados: filtered.Count - activos.Count,
            TicketsEnProceso: Math.Max(0, ticketsEnProcesoCount),
            TotalBrutoKg: sumBruto,
            TotalTaraKg: sumTara,
            TotalNetoKg: sumNeto,
            ToneladasNetas: Math.Round(sumNeto / 1000.0, 2),
            PromedioNetoKg: Math.Round(avgNeto, 1),
            MaximoNetoKg: maxNeto,
            MinimoNetoKg: minNeto,
            TopPatente: porPatente.FirstOrDefault() is { } tp ? $"{tp.Nombre} ({tp.ToneladasNetas:N1} t)" : "-",
            TopCliente: porCliente.FirstOrDefault() is { } tc ? $"{Truncate(tc.Nombre, 26)} ({tc.ToneladasNetas:N1} t)" : "-",
            TopProducto: porProducto.FirstOrDefault() is { } tpr ? $"{Truncate(tpr.Nombre, 26)} ({tpr.ToneladasNetas:N1} t)" : "-",
            TopProveedorOrigen: porProveedor.FirstOrDefault() is { } tpv ? $"{Truncate(tpv.Nombre, 26)} ({tpv.ToneladasNetas:N1} t)" : "-",
            TotalFardos: sumFardos,
            CantidadVehiculosUnicos: vehiculosUnicos.Count,
            RecepcionesCount: recCount,
            RecepcionesToneladas: Math.Round(recNeto / 1000.0, 2),
            DespachosCount: despCount,
            DespachosToneladas: Math.Round(despNeto / 1000.0, 2),
            MovInternosCount: movCount,
            MovInternosToneladas: Math.Round(movNeto / 1000.0, 2),
            DivisionesDerivadas: divisionesDerivadas);

        return new AnalyticsResult
        {
            Kpis = kpis,
            Filtrados = filtered,
            PorCliente = porCliente,
            PorProveedorOrigen = porProveedor,
            PorProducto = porProducto,
            PorPatente = porPatente,
            TendenciaDiaria = tendencia,
            PorDestino = porDestino,
            PorTransportista = porTransportista,
            PorChofer = porChofer,
            PorOperador = porOperador,
            PorTipoPesaje = porTipo,
            TendenciaMensual = tendenciaMensual
        };
    }

    private static bool IsSplitChild(Pesaje p) =>
        p.FolioOrigen > 0 ||
        p.Observacion2.Contains("División desde Folio #", StringComparison.OrdinalIgnoreCase) ||
        p.Observacion2.Contains("Div de #", StringComparison.OrdinalIgnoreCase);

    private static string ResolveOperadorName(Pesaje p)
    {
        if (!string.IsNullOrWhiteSpace(p.NombreUsuarioSalida)) return p.NombreUsuarioSalida.Trim();
        if (!string.IsNullOrWhiteSpace(p.NombreUsuarioIngreso)) return p.NombreUsuarioIngreso.Trim();
        return "(SIN OPERADOR)";
    }

    private static bool MatchesProveedor(string provFilter, Pesaje p)
    {
        if (MatchesAny(provFilter, p.Origen, p.NombreOrigen, p.Transportista, p.NombreTransportista))
        {
            return true;
        }
        return ResolveProveedorLabel(p).Contains(provFilter, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveProveedorKey(Pesaje p)
    {
        if (!string.IsNullOrWhiteSpace(p.NombreOrigen) && !string.Equals(p.NombreOrigen.Trim(), "(SIN ORIGEN)", StringComparison.OrdinalIgnoreCase))
        {
            return p.Origen.Trim();
        }
        if (!string.IsNullOrWhiteSpace(p.Transportista))
        {
            return p.Transportista.Trim();
        }
        return "(SIN PROVEEDOR/ORIGEN)";
    }

    private static string ResolveProveedorLabel(Pesaje p)
    {
        string origen = !string.IsNullOrWhiteSpace(p.NombreOrigen) && !string.Equals(p.NombreOrigen.Trim(), "(SIN ORIGEN)", StringComparison.OrdinalIgnoreCase)
            ? p.NombreOrigen.Trim()
            : p.Origen.Trim();
        string transp = !string.IsNullOrWhiteSpace(p.NombreTransportista) ? p.NombreTransportista.Trim() : p.Transportista.Trim();
        if (!string.IsNullOrEmpty(origen)) return origen;
        if (!string.IsNullOrEmpty(transp)) return transp;
        return "(SIN PROVEEDOR/ORIGEN)";
    }

    private static IReadOnlyList<SegmentSummaryRow> BuildSegments(
        List<Pesaje> activos,
        HashSet<int> activeFolioSet,
        long grandTotalNeto,
        Func<Pesaje, string> keySelector,
        Func<Pesaje, string> labelSelector)
    {
        return activos
            .GroupBy(p => (Key: keySelector(p), Label: labelSelector(p)))
            .Select(g =>
            {
                long neto = 0;
                long bruto = 0;
                long tara = 0;
                long fardos = 0;
                int count = 0;
                foreach (Pesaje x in g)
                {
                    count++;
                    bool isSplitChild = IsSplitChild(x) && (x.FolioOrigen <= 0 || activeFolioSet.Contains(x.FolioOrigen));
                    bruto += isSplitChild ? x.Neto : x.Bruto;
                    tara += isSplitChild ? 0 : x.Tara;
                    neto += x.Neto;
                    fardos += Math.Max(0, x.Fardos);
                }
                double pct = grandTotalNeto > 0 ? Math.Round(neto * 100.0 / grandTotalNeto, 2) : 0.0;
                return new SegmentSummaryRow(
                    g.Key.Key,
                    g.Key.Label,
                    count,
                    bruto,
                    tara,
                    neto,
                    Math.Round(neto / 1000.0, 2),
                    count > 0 ? Math.Round((double)neto / count, 1) : 0.0,
                    pct,
                    fardos);
            })
            .OrderByDescending(r => r.TotalNetoKg)
            .ThenByDescending(r => r.Tickets)
            .ToList();
    }

    private static string? NormalizeFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        return trimmed.StartsWith("(Todos", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("(Todas", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    private static bool MatchesAny(string filter, params string?[] fields)
    {
        foreach (string? val in fields)
        {
            if (!string.IsNullOrWhiteSpace(val) && val.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
