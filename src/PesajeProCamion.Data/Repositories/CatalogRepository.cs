using System.Globalization;
using FirebirdSql.Data.FirebirdClient;
using PesajeProCamion.Data.Infrastructure;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;
using PesajeProCamion.Domain.Validation;
using static PesajeProCamion.Data.Infrastructure.DatabaseSessionFactory;

namespace PesajeProCamion.Data.Repositories;

public sealed record CatalogUsageEntry(
    int Folio,
    DateTime Fecha,
    string Patente,
    string TipoOperacion,
    int NetoKg,
    bool Anulado,
    string OrigenTabla);

/// <summary>Repositorio unificado para catálogos maestros, báscula, hardware y configuración general.</summary>
public sealed class CatalogRepository
{
    private readonly DatabaseSessionFactory _db;

    public CatalogRepository(DatabaseSessionFactory db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task<BasculaInfo> GetBasculaAsync(short id = 1, CancellationToken ct = default)
    {
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = _db.CreateCommand("SELECT BASCULA, DESCRIP, FLPESAJEMOP, NROINST, RUT, NOMBRE, DIRECCION, FOLIO, USUAING, USUAMOD FROM DBBASCULAS WHERE BASCULA = @ID", conn);
        AddParam(cmd, "@ID", id);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return new BasculaInfo { Bascula = id };
        }
        return new BasculaInfo
        {
            Bascula = GetShort(r, "BASCULA", id),
            Descripcion = GetStr(r, "DESCRIP"),
            FolioPesajeMop = GetInt(r, "FLPESAJEMOP", 1),
            NroInstalacion = GetStr(r, "NROINST"),
            Rut = GetStr(r, "RUT"),
            NombreEmpresa = GetStr(r, "NOMBRE"),
            Direccion = GetStr(r, "DIRECCION"),
            Folio = r.IsDBNull(r.GetOrdinal("FOLIO")) ? null : GetInt(r, "FOLIO"),
            UsuarioIngreso = GetShort(r, "USUAING"),
            UsuarioModificacion = GetShort(r, "USUAMOD")
        };
    }

    public async Task SaveBasculaAsync(BasculaInfo info, short usuarioId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId, AccionAutorizacion.ConfigurarInstalacion, ct).ConfigureAwait(false);
            await using FbCommand cmd = _db.CreateCommand("""
                UPDATE OR INSERT INTO DBBASCULAS (BASCULA, DESCRIP, FLPESAJEMOP, NROINST, RUT, NOMBRE, DIRECCION, FOLIO, USUAING, USUAMOD)
                VALUES (@B, @D, @FM, @NI, @RUT, @NOM, @DIR, @FOL, @UI, @UM)
                MATCHING (BASCULA)
                """, conn, tx);
            AddParam(cmd, "@B", info.Bascula);
            AddParam(cmd, "@D", FitLength(info.Descripcion, caps.BasculaDescripMaxLength));
            AddParam(cmd, "@FM", info.FolioPesajeMop);
            AddParam(cmd, "@NI", FitLength(info.NroInstalacion, caps.BasculaNroInstMaxLength));
            AddParam(cmd, "@RUT", FitLength(info.Rut, caps.BasculaRutMaxLength));
            AddParam(cmd, "@NOM", FitLength(info.NombreEmpresa, caps.BasculaNombreMaxLength));
            AddParam(cmd, "@DIR", FitLength(info.Direccion, caps.BasculaDireccionMaxLength));
            AddParam(cmd, "@FOL", info.Folio);
            AddParam(cmd, "@UI", info.UsuarioIngreso > 0 ? info.UsuarioIngreso : usuarioId);
            AddParam(cmd, "@UM", usuarioId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<ConfiguracionSistema> GetConfigAsync(CancellationToken ct = default)
    {
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new FbCommand("SELECT FIRST 1 * FROM DBCONFIG", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var cfg = new ConfiguracionSistema();
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return cfg;
        }
        cfg.FechaInstalacion = GetDate(r, "FECHAINST");
        cfg.PorcentajeTara = GetInt(r, "NPORCTARA", 10);
        cfg.NroCopiasTicket = GetInt(r, "NROCOPTCK", 1);
        cfg.BasculaEnCeroActivo = GetFlag(r, "BASCENCERO", true);
        cfg.CeroBasculaKg = GetInt(r, "CEROBASC", 50);
        cfg.DinamicoActivo = GetFlag(r, "DINACTIVO", true);
        cfg.EstableEstatico = GetNullableStr(r, "STABLEESTATICO");
        cfg.ConfirmarImpresionTicket = GetFlag(r, "CONFIMPTICKET", true);
        cfg.SistemaOperativo = GetInt(r, "SISTOP", 1);
        cfg.PrintIndexTicket = GetInt(r, "PRINTINDEX");
        cfg.PrintIndexInforme = GetInt(r, "PRINTINDEX2");
        cfg.Titulo1 = GetNullableStr(r, "TITLE1");
        cfg.Titulo2 = GetNullableStr(r, "TITLE2");
        cfg.Titulo3 = GetNullableStr(r, "TITLE3");
        cfg.SeguridadActiva = GetNullableStr(r, "SEGACTIVA");
        cfg.VmopUnder = GetInt(r, "VMOPUNDER", 350);
        cfg.VmopOver = GetInt(r, "VMOPOVER", 350);
        cfg.VmopPreSample = GetInt(r, "VMOPPRESAMPLE", 800);
        cfg.VmopMinSample = GetInt(r, "VMOPMINSAMPLE", 500);
        cfg.VmopLowSamples = GetInt(r, "VMOPLOWSAMPLES", 5);
        cfg.VmopHiSamples = GetInt(r, "VMOPHISAMPLES", 12);
        cfg.VmopInsideSamples = GetInt(r, "VMOPINSIDESAMPLES");
        cfg.VmopCutLeft = GetInt(r, "VMOPCUTLEFT", 30);
        cfg.VmopCutRight = GetInt(r, "VMOPCUTRIGHT", 30);
        cfg.VmopMaxNodes = GetInt(r, "VMOPMAXNODES");
        cfg.VLimit = GetInt(r, "VLIMIT", 1);
        cfg.VDelta = GetInt(r, "VDELTA", 10);
        cfg.VisorStx = GetInt(r, "VISOR_STX", 2);
        cfg.VisorPosData = GetInt(r, "VISOR_POSDATA", 3);
        cfg.VisorLenData = GetInt(r, "VISOR_LENDATA", 5);
        cfg.NroFiltros = Math.Max(1, GetInt(r, "VNRO_FILTROS", 80));
        cfg.DstUpFactor = GetDouble(r, "DSTDUPFACTOR", 1.0);
        cfg.DstDownFactor = GetDouble(r, "DSTDDOWNFACTOR", 1.0);
        for (int i = 0; i < 7; i++)
        {
            cfg.Offsets[i] = GetInt(r, $"OFFSET{i + 1}");
            cfg.Calibraciones[i] = GetInt(r, $"CALIB{i + 1}");
        }
        return cfg;
    }

    public Task SaveConfigAsync(ConfiguracionSistema cfg, CancellationToken ct = default)
        => SaveConfigInternalAsync(cfg, actorId: null, ct);

    public Task SaveConfigAsync(ConfiguracionSistema cfg, short actorId, CancellationToken ct = default)
        => SaveConfigInternalAsync(cfg, actorId, ct);

    private async Task SaveConfigInternalAsync(ConfiguracionSistema cfg, short? actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            if (actorId.HasValue)
            {
                await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, actorId.Value, AccionAutorizacion.ConfigurarVisorBascula, ct).ConfigureAwait(false);
            }
            else if (_db.CurrentUserProvider?.Invoke() is { } sessionUser && !PermissionService.EstaAutorizado(sessionUser, AccionAutorizacion.ConfigurarVisorBascula))
            {
                throw new UnauthorizedAccessException($"Permiso RBAC requerido: {AccionAutorizacion.ConfigurarVisorBascula}.");
            }

            string sql = caps.HasConfigId
                ? """
                  UPDATE OR INSERT INTO DBCONFIG (
                      ID, FECHAINST, NPORCTARA, NROCOPTCK, BASCENCERO, CEROBASC, DINACTIVO, CONFIMPTICKET,
                      SISTOP, PRINTINDEX, PRINTINDEX2, VMOPUNDER, VMOPOVER, VMOPCUTLEFT, VMOPCUTRIGHT,
                      VLIMIT, VDELTA, VISOR_STX, VISOR_POSDATA, VISOR_LENDATA, VNRO_FILTROS, DSTDUPFACTOR, DSTDDOWNFACTOR,
                      OFFSET1, OFFSET2, OFFSET3, OFFSET4, OFFSET5, OFFSET6, OFFSET7,
                      CALIB1, CALIB2, CALIB3, CALIB4, CALIB5, CALIB6, CALIB7)
                  VALUES (
                      1, @FI, @NPT, @NRC, @BEC, @CB, @DA, @CIT,
                      @SO, @P1, @P2, @VU, @VO, @VCL, @VCR,
                      @VL, @VD, @VSTX, @VPOS, @VLEN, @VNF, @DUF, @DDF,
                      @O1, @O2, @O3, @O4, @O5, @O6, @O7,
                      @C1, @C2, @C3, @C4, @C5, @C6, @C7)
                  MATCHING (ID)
                  """
                : """
                  UPDATE DBCONFIG SET
                      FECHAINST = @FI, NPORCTARA = @NPT, NROCOPTCK = @NRC, BASCENCERO = @BEC, CEROBASC = @CB,
                      DINACTIVO = @DA, CONFIMPTICKET = @CIT, SISTOP = @SO, PRINTINDEX = @P1, PRINTINDEX2 = @P2,
                      VMOPUNDER = @VU, VMOPOVER = @VO, VMOPCUTLEFT = @VCL, VMOPCUTRIGHT = @VCR,
                      VLIMIT = @VL, VDELTA = @VD, VISOR_STX = @VSTX, VISOR_POSDATA = @VPOS, VISOR_LENDATA = @VLEN, VNRO_FILTROS = @VNF,
                      DSTDUPFACTOR = @DUF, DSTDDOWNFACTOR = @DDF,
                      OFFSET1 = @O1, OFFSET2 = @O2, OFFSET3 = @O3, OFFSET4 = @O4, OFFSET5 = @O5, OFFSET6 = @O6, OFFSET7 = @O7,
                      CALIB1 = @C1, CALIB2 = @C2, CALIB3 = @C3, CALIB4 = @C4, CALIB5 = @C5, CALIB6 = @C6, CALIB7 = @C7
                  """;
            await using FbCommand cmd = _db.CreateCommand(sql, conn, tx);
            AddParam(cmd, "@FI", cfg.FechaInstalacion ?? DateTime.Today);
            AddParam(cmd, "@NPT", cfg.PorcentajeTara);
            AddParam(cmd, "@NRC", cfg.NroCopiasTicket);
            AddParam(cmd, "@BEC", cfg.BasculaEnCeroActivo ? "1" : "0");
            AddParam(cmd, "@CB", cfg.CeroBasculaKg);
            AddParam(cmd, "@DA", cfg.DinamicoActivo ? "1" : "0");
            AddParam(cmd, "@CIT", cfg.ConfirmarImpresionTicket ? "1" : "0");
            AddParam(cmd, "@SO", cfg.SistemaOperativo);
            AddParam(cmd, "@P1", cfg.PrintIndexTicket);
            AddParam(cmd, "@P2", cfg.PrintIndexInforme);
            AddParam(cmd, "@VU", cfg.VmopUnder);
            AddParam(cmd, "@VO", cfg.VmopOver);
            AddParam(cmd, "@VCL", cfg.VmopCutLeft);
            AddParam(cmd, "@VCR", cfg.VmopCutRight);
            AddParam(cmd, "@VL", Math.Max(1, cfg.VLimit));
            AddParam(cmd, "@VD", Math.Max(0, cfg.VDelta));
            AddParam(cmd, "@VSTX", cfg.VisorStx);
            AddParam(cmd, "@VPOS", cfg.VisorPosData);
            AddParam(cmd, "@VLEN", cfg.VisorLenData);
            AddParam(cmd, "@VNF", Math.Max(1, cfg.NroFiltros));
            AddParam(cmd, "@DUF", cfg.DstUpFactor);
            AddParam(cmd, "@DDF", cfg.DstDownFactor);
            for (int i = 0; i < 7; i++)
            {
                AddParam(cmd, $"@O{i + 1}", cfg.Offsets[i]);
                AddParam(cmd, $"@C{i + 1}", cfg.Calibraciones[i]);
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<FoliosSistema> GetFoliosAsync(CancellationToken ct = default)
    {
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = _db.CreateCommand("SELECT FIRST 1 * FROM DBFOLIOS", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return new FoliosSistema();
        }
        int gDespOrd = -1;
        for (int i = 0; i < r.FieldCount; i++)
        {
            if (string.Equals(r.GetName(i), "FLGDESPACHO", StringComparison.OrdinalIgnoreCase))
            {
                gDespOrd = i;
                break;
            }
        }
        return new FoliosSistema
        {
            FolioPesaje = GetInt(r, "FLPESAJE", 1),
            FolioPesajeMop = GetInt(r, "FLPESAJEMOP", 1),
            FolioUsuario = GetInt(r, "FLUSUARIO", 1),
            FolioGuiaDespacho = gDespOrd < 0 || r.IsDBNull(gDespOrd) ? null : GetInt(r, "FLGDESPACHO")
        };
    }

    public Task SaveFoliosAsync(FoliosSistema folios, CancellationToken ct = default)
        => SaveFoliosInternalAsync(folios, null, ct);

    public Task SaveFoliosAsync(FoliosSistema folios, short actorId, CancellationToken ct = default)
        => SaveFoliosInternalAsync(folios, actorId, ct);

    private async Task SaveFoliosInternalAsync(FoliosSistema folios, short? actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folios);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            if (actorId.HasValue)
            {
                await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, actorId.Value, AccionAutorizacion.ConfigurarInstalacion, ct).ConfigureAwait(false);
            }
            else if (_db.CurrentUserProvider?.Invoke() is { } sessionUser && !PermissionService.EstaAutorizado(sessionUser, AccionAutorizacion.ConfigurarInstalacion))
            {
                throw new UnauthorizedAccessException($"Permiso RBAC requerido: {AccionAutorizacion.ConfigurarInstalacion}.");
            }
            if (caps.HasFoliosId)
            {
                await using var cmd = new FbCommand("""
                    UPDATE OR INSERT INTO DBFOLIOS (ID, FLPESAJE, FLPESAJEMOP, FLUSUARIO, FLGDESPACHO)
                    VALUES (1, @FP, @FM, @FU, @GD)
                    MATCHING (ID)
                    """, conn, tx);
                AddParam(cmd, "@FP", folios.FolioPesaje);
                AddParam(cmd, "@FM", folios.FolioPesajeMop);
                AddParam(cmd, "@FU", folios.FolioUsuario);
                AddParam(cmd, "@GD", folios.FolioGuiaDespacho ?? 1);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                await using var cmd = new FbCommand("UPDATE DBFOLIOS SET FLPESAJE = @FP, FLPESAJEMOP = @FM, FLUSUARIO = @FU", conn, tx);
                AddParam(cmd, "@FP", folios.FolioPesaje);
                AddParam(cmd, "@FM", folios.FolioPesajeMop);
                AddParam(cmd, "@FU", folios.FolioUsuario);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (caps.HasGenPesaje)
            {
                await Schema.FirebirdSchemaManager.SynchronizeGeneratorAsync(conn, tx, "GEN_FLPESAJE", Math.Max(0, folios.FolioPesaje - 1), ct).ConfigureAwait(false);
            }
            if (caps.HasGenMop)
            {
                await Schema.FirebirdSchemaManager.SynchronizeGeneratorAsync(conn, tx, "GEN_FLPESAJEMOP", Math.Max(0, folios.FolioPesajeMop - 1), ct).ConfigureAwait(false);
            }
            if (caps.HasGenUsuario)
            {
                await Schema.FirebirdSchemaManager.SynchronizeGeneratorAsync(conn, tx, "GEN_FLUSUARIO", Math.Max(0, folios.FolioUsuario - 1), ct).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);
    }

    public async Task<HardwareSetup> GetHardwareSetupAsync(string device = "BASCULA", CancellationToken ct = default)
    {
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new FbCommand("SELECT DEVICE, COMNUMBER, BAUDRATE, PARITY, DATABITS, STOPBITS, PRINTER FROM DBHWSETUP WHERE DEVICE = @D", conn);
        AddParam(cmd, "@D", device);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return new HardwareSetup { Device = device };
        }
        return new HardwareSetup
        {
            Device = GetStr(r, "DEVICE"),
            ComNumber = GetShort(r, "COMNUMBER", 1),
            BaudRateIndex = GetInt(r, "BAUDRATE"),
            ParityIndex = GetInt(r, "PARITY"),
            DataBitsIndex = GetInt(r, "DATABITS", 1),
            StopBitsIndex = r.IsDBNull(r.GetOrdinal("STOPBITS")) ? null : GetInt(r, "STOPBITS"),
            Printer = GetNullableStr(r, "PRINTER")
        };
    }

    public Task SaveHardwareSetupAsync(HardwareSetup hw, CancellationToken ct = default)
        => SaveHardwareSetupInternalAsync(hw, null, ct);

    public Task SaveHardwareSetupAsync(HardwareSetup hw, short actorId, CancellationToken ct = default)
        => SaveHardwareSetupInternalAsync(hw, actorId, ct);

    private async Task SaveHardwareSetupInternalAsync(HardwareSetup hw, short? actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(hw);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            if (actorId.HasValue)
            {
                await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, actorId.Value, AccionAutorizacion.ConfigurarVisorBascula, ct).ConfigureAwait(false);
            }
            else if (_db.CurrentUserProvider?.Invoke() is { } sessionUser && !PermissionService.EstaAutorizado(sessionUser, AccionAutorizacion.ConfigurarVisorBascula))
            {
                throw new UnauthorizedAccessException($"Permiso RBAC requerido: {AccionAutorizacion.ConfigurarVisorBascula}.");
            }
            await using FbCommand cmd = _db.CreateCommand("""
                UPDATE OR INSERT INTO DBHWSETUP (DEVICE, COMNUMBER, BAUDRATE, PARITY, DATABITS, STOPBITS, PRINTER)
                VALUES (@D, @C, @B, @P, @DB, @SB, @PR)
                MATCHING (DEVICE)
                """, conn, tx);
            AddParam(cmd, "@D", FitLength(hw.Device, caps.HwDeviceMaxLength));
            AddParam(cmd, "@C", hw.ComNumber);
            AddParam(cmd, "@B", hw.BaudRateIndex);
            AddParam(cmd, "@P", hw.ParityIndex);
            AddParam(cmd, "@DB", hw.DataBitsIndex);
            AddParam(cmd, "@SB", hw.StopBitsIndex);
            object? printerParam = caps.HwPrinterIsInteger
                ? (short.TryParse(hw.Printer, out short prIdx) ? prIdx : null)
                : (string.IsNullOrWhiteSpace(hw.Printer) ? null : FitLength(hw.Printer, 80));
            AddParam(cmd, "@PR", printerParam);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    // --- Clientes ---
    public Task<List<Cliente>> GetClientesAsync(CancellationToken ct = default)
        => GetClientesAsync(soloActivos: false, ct);

    public async Task<List<Cliente>> GetClientesAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Cliente>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT RUT, DIGITO, NOMBRE, DIRECCION, GIRO, COMUNA, CIUDAD, TELEFONO, FAX, CASILLA, USUAING, USUAMOD{actCol} FROM DBCLIENTES{where} ORDER BY NOMBRE, RUT", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapCliente(r, caps.HasCatalogActivoColumn));
        }
        return list;
    }

    public async Task<Cliente?> GetClienteAsync(string rut, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rut)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 RUT, DIGITO, NOMBRE, DIRECCION, GIRO, COMUNA, CIUDAD, TELEFONO, FAX, CASILLA, USUAING, USUAMOD{actCol} FROM DBCLIENTES WHERE UPPER(TRIM(RUT)) = @R", conn);
        AddParam(cmd, "@R", rut.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? MapCliente(r, caps.HasCatalogActivoColumn) : null;
    }

    public async Task SaveClienteAsync(Cliente c, short usuarioId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(c);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        string rutKey = FitLength(c.Rut.Replace(".", string.Empty, StringComparison.Ordinal).ToUpperInvariant(), 10);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            bool exists = await ExistsByKeyAsync(conn, tx, "DBCLIENTES", "RUT", rutKey, ct).ConfigureAwait(false);
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId,
                exists ? AccionAutorizacion.ModificarRegistro : AccionAutorizacion.AgregarRegistro, ct).ConfigureAwait(false);
            short origIngreso = c.UsuarioIngreso > 0 ? c.UsuarioIngreso : await ResolveExistingIngresoAsync(conn, tx, "DBCLIENTES", "RUT", rutKey, usuarioId, ct).ConfigureAwait(false);

            string actCol = caps.HasCatalogActivoColumn ? ", ACTIVO" : string.Empty;
            string actVal = caps.HasCatalogActivoColumn ? ", @AC" : string.Empty;
            await using var cmd = new FbCommand($"""
                UPDATE OR INSERT INTO DBCLIENTES (RUT, DIGITO, NOMBRE, DIRECCION, GIRO, COMUNA, CIUDAD, TELEFONO, FAX, CASILLA, USUAING, USUAMOD{actCol})
                VALUES (@R, @DV, @N, @D, @G, @CO, @CI, @TE, @FA, @CA, @UI, @UM{actVal})
                MATCHING (RUT)
                """, conn, tx);
            AddParam(cmd, "@R", rutKey);
            AddParam(cmd, "@DV", FitLength(c.Digito.ToUpperInvariant(), 1));
            AddParam(cmd, "@N", FitLength(c.Nombre, 60));
            AddParam(cmd, "@D", FitLength(c.Direccion, 60));
            AddParam(cmd, "@G", FitLength(c.Giro, 40));
            AddParam(cmd, "@CO", FitLength(c.Comuna, 40));
            AddParam(cmd, "@CI", FitLength(c.Ciudad, 30));
            AddParam(cmd, "@TE", FitLength(c.Telefono, 25));
            AddParam(cmd, "@FA", FitLength(c.Fax, 25));
            AddParam(cmd, "@CA", FitLength(c.Casilla, 25));
            AddParam(cmd, "@UI", origIngreso);
            AddParam(cmd, "@UM", usuarioId);
            if (caps.HasCatalogActivoColumn) AddParam(cmd, "@AC", c.Activo ? "1" : "0");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, usuarioId, "CATALOGOS", "DBCLIENTES", rutKey, exists ? "MODIFICAR" : "CREAR", $"Nombre={FitLength(c.Nombre, 60)}, Activo={c.Activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public Task DeleteClienteAsync(string rut, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CLIENTE", "DBCLIENTES", "RUT", rut.Trim(), null, ct);

    public Task DeleteClienteAsync(string rut, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CLIENTE", "DBCLIENTES", "RUT", rut.Trim(), actorId, ct);

    // --- Productos / Origenes / Destinos ---
    public Task<List<Producto>> GetProductosAsync(CancellationToken ct = default)
        => GetProductosAsync(soloActivos: false, ct);

    public async Task<List<Producto>> GetProductosAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Producto>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT PRODUCTO, DESCRIP, USUAING, USUAMOD{actCol} FROM DBPRODUCTOS{where} ORDER BY DESCRIP, PRODUCTO", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Producto
            {
                Codigo = GetStr(r, "PRODUCTO"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task<Producto?> GetProductoAsync(string codigo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(codigo)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 PRODUCTO, DESCRIP, USUAING, USUAMOD{actCol} FROM DBPRODUCTOS WHERE UPPER(TRIM(PRODUCTO)) = @C", conn);
        AddParam(cmd, "@C", codigo.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new Producto
            {
                Codigo = GetStr(r, "PRODUCTO"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            }
            : null;
    }

    public Task SaveProductoAsync(Producto p, short usuarioId, CancellationToken ct = default)
        => SaveCodeDescripAsync("DBPRODUCTOS", "PRODUCTO", FitLength(p.Codigo, 12), FitLength(p.Descripcion, 60), p.Activo, p.UsuarioIngreso, usuarioId, ct);

    public Task DeleteProductoAsync(string codigo, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("PRODUCTO", "DBPRODUCTOS", "PRODUCTO", codigo.Trim(), null, ct);

    public Task DeleteProductoAsync(string codigo, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("PRODUCTO", "DBPRODUCTOS", "PRODUCTO", codigo.Trim(), actorId, ct);

    public Task<List<Origen>> GetOrigenesAsync(CancellationToken ct = default)
        => GetOrigenesAsync(soloActivos: false, ct);

    public async Task<List<Origen>> GetOrigenesAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Origen>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT ORIGEN, DESCRIP, USUAING, USUAMOD{actCol} FROM DBORIGEN{where} ORDER BY DESCRIP, ORIGEN", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Origen
            {
                Codigo = GetStr(r, "ORIGEN"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task<Origen?> GetOrigenAsync(string codigo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(codigo)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 ORIGEN, DESCRIP, USUAING, USUAMOD{actCol} FROM DBORIGEN WHERE UPPER(TRIM(ORIGEN)) = @C", conn);
        AddParam(cmd, "@C", codigo.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new Origen
            {
                Codigo = GetStr(r, "ORIGEN"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            }
            : null;
    }

    public Task SaveOrigenAsync(Origen o, short usuarioId, CancellationToken ct = default)
        => SaveCodeDescripAsync("DBORIGEN", "ORIGEN", FitLength(o.Codigo, 10), FitLength(o.Descripcion, 40), o.Activo, o.UsuarioIngreso, usuarioId, ct);

    public Task DeleteOrigenAsync(string codigo, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("ORIGEN", "DBORIGEN", "ORIGEN", codigo.Trim(), null, ct);

    public Task DeleteOrigenAsync(string codigo, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("ORIGEN", "DBORIGEN", "ORIGEN", codigo.Trim(), actorId, ct);

    public Task<List<Destino>> GetDestinosAsync(CancellationToken ct = default)
        => GetDestinosAsync(soloActivos: false, ct);

    public async Task<List<Destino>> GetDestinosAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Destino>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT DESTINO, DESCRIP, USUAING, USUAMOD{actCol} FROM DBDESTINOS{where} ORDER BY DESCRIP, DESTINO", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Destino
            {
                Codigo = GetStr(r, "DESTINO"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task<Destino?> GetDestinoAsync(string codigo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(codigo)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 DESTINO, DESCRIP, USUAING, USUAMOD{actCol} FROM DBDESTINOS WHERE UPPER(TRIM(DESTINO)) = @C", conn);
        AddParam(cmd, "@C", codigo.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new Destino
            {
                Codigo = GetStr(r, "DESTINO"),
                Descripcion = GetStr(r, "DESCRIP"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            }
            : null;
    }

    public Task SaveDestinoAsync(Destino d, short usuarioId, CancellationToken ct = default)
        => SaveCodeDescripAsync("DBDESTINOS", "DESTINO", FitLength(d.Codigo, 10), FitLength(d.Descripcion, 40), d.Activo, d.UsuarioIngreso, usuarioId, ct);

    public Task DeleteDestinoAsync(string codigo, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("DESTINO", "DBDESTINOS", "DESTINO", codigo.Trim(), null, ct);

    public Task DeleteDestinoAsync(string codigo, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("DESTINO", "DBDESTINOS", "DESTINO", codigo.Trim(), actorId, ct);

    // --- Choferes ---
    public Task<List<Chofer>> GetChoferesAsync(CancellationToken ct = default)
        => GetChoferesAsync(soloActivos: false, ct);

    public async Task<List<Chofer>> GetChoferesAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Chofer>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT CHOFER, DIGITO, NOMBRE, USUAING, USUAMOD{actCol} FROM DBCHOFERES{where} ORDER BY NOMBRE, CHOFER", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Chofer
            {
                Rut = GetStr(r, "CHOFER"),
                Digito = GetStr(r, "DIGITO"),
                Nombre = GetStr(r, "NOMBRE"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task<Chofer?> GetChoferAsync(string rut, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rut)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 CHOFER, DIGITO, NOMBRE, USUAING, USUAMOD{actCol} FROM DBCHOFERES WHERE UPPER(TRIM(CHOFER)) = @C", conn);
        AddParam(cmd, "@C", rut.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new Chofer
            {
                Rut = GetStr(r, "CHOFER"),
                Digito = GetStr(r, "DIGITO"),
                Nombre = GetStr(r, "NOMBRE"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            }
            : null;
    }

    public async Task SaveChoferAsync(Chofer c, short usuarioId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(c);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        string key = FitLength(c.Rut.Replace(".", string.Empty, StringComparison.Ordinal).ToUpperInvariant(), 12);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            bool exists = await ExistsByKeyAsync(conn, tx, "DBCHOFERES", "CHOFER", key, ct).ConfigureAwait(false);
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId,
                exists ? AccionAutorizacion.ModificarRegistro : AccionAutorizacion.AgregarRegistro, ct).ConfigureAwait(false);
            short origIngreso = c.UsuarioIngreso > 0 ? c.UsuarioIngreso : await ResolveExistingIngresoAsync(conn, tx, "DBCHOFERES", "CHOFER", key, usuarioId, ct).ConfigureAwait(false);

            string actCol = caps.HasCatalogActivoColumn ? ", ACTIVO" : string.Empty;
            string actVal = caps.HasCatalogActivoColumn ? ", @AC" : string.Empty;
            await using var cmd = new FbCommand($"""
                UPDATE OR INSERT INTO DBCHOFERES (CHOFER, DIGITO, NOMBRE, USUAING, USUAMOD{actCol})
                VALUES (@C, @DV, @N, @UI, @UM{actVal})
                MATCHING (CHOFER)
                """, conn, tx);
            AddParam(cmd, "@C", key);
            AddParam(cmd, "@DV", FitLength(c.Digito.ToUpperInvariant(), 1));
            AddParam(cmd, "@N", FitLength(c.Nombre, 45));
            AddParam(cmd, "@UI", origIngreso);
            AddParam(cmd, "@UM", usuarioId);
            if (caps.HasCatalogActivoColumn) AddParam(cmd, "@AC", c.Activo ? "1" : "0");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, usuarioId, "CATALOGOS", "DBCHOFERES", key, exists ? "MODIFICAR" : "CREAR", $"Nombre={FitLength(c.Nombre, 45)}, Activo={c.Activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public Task DeleteChoferAsync(string rut, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CHOFER", "DBCHOFERES", "CHOFER", rut.Trim(), null, ct);

    public Task DeleteChoferAsync(string rut, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CHOFER", "DBCHOFERES", "CHOFER", rut.Trim(), actorId, ct);

    // --- Transportistas ---
    public Task<List<Transportista>> GetTransportistasAsync(CancellationToken ct = default)
        => GetTransportistasAsync(soloActivos: false, ct);

    public async Task<List<Transportista>> GetTransportistasAsync(bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Transportista>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        string where = soloActivos && caps.HasCatalogActivoColumn ? " WHERE COALESCE(ACTIVO, '1') = '1'" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT TRANSP, DIGITO, NOMBRE, DIRECCION, CIUDAD, TELEFONO, FAX, USUAING, USUAMOD{actCol} FROM DBTRANSP{where} ORDER BY NOMBRE, TRANSP", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Transportista
            {
                Rut = GetStr(r, "TRANSP"),
                Digito = GetStr(r, "DIGITO"),
                Nombre = GetStr(r, "NOMBRE"),
                Direccion = GetStr(r, "DIRECCION"),
                Ciudad = GetStr(r, "CIUDAD"),
                Telefono = GetStr(r, "TELEFONO"),
                Fax = GetStr(r, "FAX"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task<Transportista?> GetTransportistaAsync(string rut, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rut)) return null;
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = _db.CreateCommand($"SELECT FIRST 1 TRANSP, DIGITO, NOMBRE, DIRECCION, CIUDAD, TELEFONO, FAX, USUAING, USUAMOD{actCol} FROM DBTRANSP WHERE UPPER(TRIM(TRANSP)) = @T", conn);
        AddParam(cmd, "@T", rut.Trim().ToUpperInvariant());
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new Transportista
            {
                Rut = GetStr(r, "TRANSP"),
                Digito = GetStr(r, "DIGITO"),
                Nombre = GetStr(r, "NOMBRE"),
                Direccion = GetStr(r, "DIRECCION"),
                Ciudad = GetStr(r, "CIUDAD"),
                Telefono = GetStr(r, "TELEFONO"),
                Fax = GetStr(r, "FAX"),
                Activo = !caps.HasCatalogActivoColumn || GetFlag(r, "ACTIVO", true),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            }
            : null;
    }

    public async Task SaveTransportistaAsync(Transportista t, short usuarioId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        string key = FitLength(t.Rut.Replace(".", string.Empty, StringComparison.Ordinal).ToUpperInvariant(), 10);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            bool exists = await ExistsByKeyAsync(conn, tx, "DBTRANSP", "TRANSP", key, ct).ConfigureAwait(false);
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId,
                exists ? AccionAutorizacion.ModificarRegistro : AccionAutorizacion.AgregarRegistro, ct).ConfigureAwait(false);
            short origIngreso = t.UsuarioIngreso > 0 ? t.UsuarioIngreso : await ResolveExistingIngresoAsync(conn, tx, "DBTRANSP", "TRANSP", key, usuarioId, ct).ConfigureAwait(false);

            string actCol = caps.HasCatalogActivoColumn ? ", ACTIVO" : string.Empty;
            string actVal = caps.HasCatalogActivoColumn ? ", @AC" : string.Empty;
            await using var cmd = new FbCommand($"""
                UPDATE OR INSERT INTO DBTRANSP (TRANSP, DIGITO, NOMBRE, DIRECCION, CIUDAD, TELEFONO, FAX, USUAING, USUAMOD{actCol})
                VALUES (@T, @DV, @N, @D, @CI, @TE, @FA, @UI, @UM{actVal})
                MATCHING (TRANSP)
                """, conn, tx);
            AddParam(cmd, "@T", key);
            AddParam(cmd, "@DV", FitLength(t.Digito.ToUpperInvariant(), 1));
            AddParam(cmd, "@N", FitLength(t.Nombre, 45));
            AddParam(cmd, "@D", FitLength(t.Direccion, 60));
            AddParam(cmd, "@CI", FitLength(t.Ciudad, 30));
            AddParam(cmd, "@TE", FitLength(t.Telefono, 25));
            AddParam(cmd, "@FA", FitLength(t.Fax, 25));
            AddParam(cmd, "@UI", origIngreso);
            AddParam(cmd, "@UM", usuarioId);
            if (caps.HasCatalogActivoColumn) AddParam(cmd, "@AC", t.Activo ? "1" : "0");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, usuarioId, "CATALOGOS", "DBTRANSP", key, exists ? "MODIFICAR" : "CREAR", $"Nombre={FitLength(t.Nombre, 45)}, Activo={t.Activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public Task DeleteTransportistaAsync(string rut, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("TRANSP", "DBTRANSP", "TRANSP", rut.Trim(), null, ct);

    public Task DeleteTransportistaAsync(string rut, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("TRANSP", "DBTRANSP", "TRANSP", rut.Trim(), actorId, ct);

    // --- Camiones ---
    public Task<List<Camion>> GetCamionesAsync(string? filtroPatente = null, CancellationToken ct = default)
        => GetCamionesAsync(filtroPatente, soloActivos: false, ct);

    public async Task<List<Camion>> GetCamionesAsync(string? filtroPatente, bool soloActivos, CancellationToken ct = default)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var list = new List<Camion>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        var whereParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(filtroPatente)) whereParts.Add("UPPER(TRIM(PATENTE)) CONTAINING @F");
        if (soloActivos && caps.HasCatalogActivoColumn) whereParts.Add("COALESCE(ACTIVO, '1') = '1'");
        string whereClause = whereParts.Count > 0 ? " WHERE " + string.Join(" AND ", whereParts) : string.Empty;
        string sql = $"SELECT PATENTE, ACOPLADO, TRANSP, CHOFER, TMOP, LARGO, TARA, FTARA, HTARA, TARAREG, FTARAREG, NDIAS, USUAING, USUAMOD{actCol} FROM DBCAMIONES{whereClause} ORDER BY PATENTE";
        await using var cmd = new FbCommand(sql, conn);
        if (!string.IsNullOrWhiteSpace(filtroPatente))
        {
            AddParam(cmd, "@F", ChileanValidators.NormalizarPatente(filtroPatente));
        }
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapCamion(r, caps.HasCatalogActivoColumn));
        }
        return list;
    }

    public async Task<Camion?> GetCamionAsync(string patente, CancellationToken ct = default)
    {
        string pat = ChileanValidators.NormalizarPatente(patente);
        if (pat.Length == 0)
        {
            return null;
        }
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        string actCol = caps.HasCatalogActivoColumn ? ", COALESCE(ACTIVO, '1') AS ACTIVO" : string.Empty;
        await using var cmd = new FbCommand($"SELECT FIRST 1 PATENTE, ACOPLADO, TRANSP, CHOFER, TMOP, LARGO, TARA, FTARA, HTARA, TARAREG, FTARAREG, NDIAS, USUAING, USUAMOD{actCol} FROM DBCAMIONES WHERE UPPER(TRIM(PATENTE)) = @P", conn);
        AddParam(cmd, "@P", pat);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? MapCamion(r, caps.HasCatalogActivoColumn) : null;
    }

    public async Task SaveCamionAsync(Camion c, short usuarioId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(c);
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        string pat = ChileanValidators.NormalizarPatente(c.Patente);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            bool exists = await ExistsByKeyAsync(conn, tx, "DBCAMIONES", "PATENTE", pat, ct).ConfigureAwait(false);
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId,
                exists ? AccionAutorizacion.ModificarRegistro : AccionAutorizacion.AgregarRegistro, ct).ConfigureAwait(false);
            short origIngreso = c.UsuarioIngreso > 0 ? c.UsuarioIngreso : await ResolveExistingIngresoAsync(conn, tx, "DBCAMIONES", "PATENTE", pat, usuarioId, ct).ConfigureAwait(false);

            string actCol = caps.HasCatalogActivoColumn ? ", ACTIVO" : string.Empty;
            string actVal = caps.HasCatalogActivoColumn ? ", @AC" : string.Empty;
            await using var cmd = new FbCommand($"""
                UPDATE OR INSERT INTO DBCAMIONES (PATENTE, ACOPLADO, TRANSP, CHOFER, TMOP, LARGO, TARA, FTARA, HTARA, TARAREG, FTARAREG, NDIAS, USUAING, USUAMOD{actCol})
                VALUES (@P, @ACOP, @TR, @CH, @TM, @LA, @TA, @FT, @HT, @TRG, @FTRG, @ND, @UI, @UM{actVal})
                MATCHING (PATENTE)
                """, conn, tx);
            AddParam(cmd, "@P", pat);
            AddParam(cmd, "@ACOP", ChileanValidators.NormalizarPatente(c.Acoplado));
            AddParam(cmd, "@TR", FitLength(c.Transportista, 10));
            AddParam(cmd, "@CH", FitLength(c.Chofer, 35));
            AddParam(cmd, "@TM", c.TipoMop);
            AddParam(cmd, "@LA", c.Largo);
            AddParam(cmd, "@TA", c.Tara);
            AddParam(cmd, "@FT", c.FechaTara);
            AddParam(cmd, "@HT", FitLength(c.HoraTara, 5));
            AddParam(cmd, "@TRG", c.TaraRegistrada ? "1" : "0");
            AddParam(cmd, "@FTRG", c.FechaTaraRegistrada);
            AddParam(cmd, "@ND", c.DiasValidez);
            AddParam(cmd, "@UI", origIngreso);
            AddParam(cmd, "@UM", usuarioId);
            if (caps.HasCatalogActivoColumn) AddParam(cmd, "@AC", c.Activo ? "1" : "0");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, usuarioId, "CATALOGOS", "DBCAMIONES", pat, exists ? "MODIFICAR" : "CREAR", $"Tara={c.Tara}, Activo={c.Activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public Task DeleteCamionAsync(string patente, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CAMION", "DBCAMIONES", "PATENTE", ChileanValidators.NormalizarPatente(patente), null, ct);

    public Task DeleteCamionAsync(string patente, short actorId, CancellationToken ct = default)
        => SafeDeleteCatalogAsync("CAMION", "DBCAMIONES", "PATENTE", ChileanValidators.NormalizarPatente(patente), actorId, ct);

    public async Task SetCatalogActivoAsync(string entityKind, string keyValue, bool activo, short actorId, CancellationToken ct = default)
    {
        (string table, string keyCol) = ResolveCatalogTable(entityKind);
        string cleanKey = entityKind.Equals("CAMION", StringComparison.OrdinalIgnoreCase)
            ? ChileanValidators.NormalizarPatente(keyValue)
            : keyValue.Trim().ToUpperInvariant();
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        if (!caps.HasCatalogActivoColumn)
        {
            throw new InvalidOperationException("La base conectada no dispone de columna ACTIVO en catálogos (esquema remoto legacy sin migrar).");
        }

        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, actorId, AccionAutorizacion.ModificarRegistro, ct).ConfigureAwait(false);
            await using var cmd = new FbCommand($"UPDATE {table} SET ACTIVO = @AC, USUAMOD = @UM WHERE UPPER(TRIM({keyCol})) = @K", conn, tx);
            AddParam(cmd, "@AC", activo ? "1" : "0");
            AddParam(cmd, "@UM", actorId);
            AddParam(cmd, "@K", cleanKey);
            int affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (affected == 0)
            {
                throw new InvalidOperationException($"No existe el registro '{cleanKey}' en {table}.");
            }
            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, actorId, "CATALOGOS", table, cleanKey, activo ? "ACTIVAR" : "DESACTIVAR", $"Activo={activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> GetCatalogUsageCountAsync(string entityKind, string keyValue, CancellationToken ct = default)
    {
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await GetCatalogUsageCountInternalAsync(conn, null, entityKind, keyValue, ct).ConfigureAwait(false);
    }

    public async Task<List<CatalogUsageEntry>> GetCatalogUsageHistoryAsync(string entityKind, string keyValue, int maxRows = 100, CancellationToken ct = default)
    {
        string pesajeCol = entityKind.ToUpperInvariant() switch
        {
            "CLIENTE" => "CLIENTE",
            "PRODUCTO" => "PRODUCTO",
            "ORIGEN" => "ORIGEN",
            "DESTINO" => "DESTINO",
            "CHOFER" => "CHOFER",
            "TRANSP" => "TRANSP",
            "CAMION" => "PATENTE",
            _ => throw new ArgumentException("Tipo de catálogo no reconocido.", nameof(entityKind))
        };
        string cleanKey = entityKind.Equals("CAMION", StringComparison.OrdinalIgnoreCase)
            ? ChileanValidators.NormalizarPatente(keyValue)
            : keyValue.Trim().ToUpperInvariant();
        if (cleanKey.Length == 0) return [];

        var list = new List<CatalogUsageEntry>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = _db.CreateCommand($"""
            SELECT FIRST {Math.Clamp(maxRows, 1, 500)} FLPESAJE, COALESCE(FECHASAL, FECHAING) AS FECHAREF, PATENTE, TPESAJE, NETO, ANULADO
            FROM DBPESAJES
            WHERE UPPER(TRIM({pesajeCol})) = @K
            ORDER BY FLPESAJE DESC
            """, conn);
        AddParam(cmd, "@K", cleanKey);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new CatalogUsageEntry(
                GetInt(r, "FLPESAJE"),
                GetDate(r, "FECHAREF") ?? DateTime.Today,
                GetStr(r, "PATENTE"),
                TicketCustomizationHelper.FormatTipoPesajeNombre((TipoPesaje)GetShort(r, "TPESAJE", 1)),
                GetInt(r, "NETO"),
                GetFlag(r, "ANULADO"),
                "HISTÓRICO"));
        }

        await using var trCmd = _db.CreateCommand($"""
            SELECT FIRST 50 FLPESAJE, FECHAING, PATENTE, TPESAJE
            FROM DBTRANSITO
            WHERE UPPER(TRIM({pesajeCol})) = @K
            ORDER BY FLPESAJE DESC
            """, conn);
        AddParam(trCmd, "@K", cleanKey);
        await using FbDataReader trR = await trCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await trR.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new CatalogUsageEntry(
                GetInt(trR, "FLPESAJE"),
                GetDate(trR, "FECHAING") ?? DateTime.Today,
                GetStr(trR, "PATENTE"),
                TicketCustomizationHelper.FormatTipoPesajeNombre((TipoPesaje)GetShort(trR, "TPESAJE", 1)),
                0,
                false,
                "EN PROCESO"));
        }
        return list;
    }

    public async Task<List<TipoCarga>> GetTiposCargaAsync(CancellationToken ct = default)
    {
        var list = new List<TipoCarga>();
        await using FbConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = _db.CreateCommand("SELECT TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD FROM DBTCARGA ORDER BY TCARGA", conn);
        await using FbDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new TipoCarga
            {
                Codigo = GetShort(r, "TCARGA"),
                Descripcion = GetStr(r, "DESCRIP"),
                Normal = GetShort(r, "TCNORMAL"),
                UsuarioIngreso = GetShort(r, "USUAING"),
                UsuarioModificacion = GetShort(r, "USUAMOD")
            });
        }
        return list;
    }

    public async Task SaveTipoCargaNormalAsync(short tCarga, CancellationToken ct = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd1 = new FbCommand("UPDATE DBTCARGA SET TCNORMAL = 0", conn, tx);
            await cmd1.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await using var cmd2 = new FbCommand("UPDATE DBTCARGA SET TCNORMAL = 1 WHERE TCARGA = @T", conn, tx);
            AddParam(cmd2, "@T", tCarga);
            await cmd2.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private async Task SaveCodeDescripAsync(string table, string keyCol, string key, string descrip, bool activo, short usuaIng, short usuarioId, CancellationToken ct)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            bool exists = await ExistsByKeyAsync(conn, tx, table, keyCol, key, ct).ConfigureAwait(false);
            await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, usuarioId,
                exists ? AccionAutorizacion.ModificarRegistro : AccionAutorizacion.AgregarRegistro, ct).ConfigureAwait(false);
            short origIngreso = usuaIng > 0 ? usuaIng : await ResolveExistingIngresoAsync(conn, tx, table, keyCol, key, usuarioId, ct).ConfigureAwait(false);

            string actCol = caps.HasCatalogActivoColumn ? ", ACTIVO" : string.Empty;
            string actVal = caps.HasCatalogActivoColumn ? ", @AC" : string.Empty;
            await using var cmd = new FbCommand($"""
                UPDATE OR INSERT INTO {table} ({keyCol}, DESCRIP, USUAING, USUAMOD{actCol})
                VALUES (@K, @D, @UI, @UM{actVal})
                MATCHING ({keyCol})
                """, conn, tx);
            AddParam(cmd, "@K", key);
            AddParam(cmd, "@D", descrip);
            AddParam(cmd, "@UI", origIngreso);
            AddParam(cmd, "@UM", usuarioId);
            if (caps.HasCatalogActivoColumn) AddParam(cmd, "@AC", activo ? "1" : "0");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, usuarioId, "CATALOGOS", table, key, exists ? "MODIFICAR" : "CREAR", $"Descrip={descrip}, Activo={activo}", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private async Task SafeDeleteCatalogAsync(string entityKind, string table, string keyCol, string keyValue, short? actorId, CancellationToken ct)
    {
        DatabaseCapabilities caps = await _db.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            if (actorId.HasValue)
            {
                await SecurityRepository.AuthorizeActorInternalAsync(conn, tx, _db.CurrentUserProvider, actorId.Value, AccionAutorizacion.EliminarRegistro, ct).ConfigureAwait(false);
            }
            else if (_db.CurrentUserProvider?.Invoke() is { } sessionUser && !PermissionService.EstaAutorizado(sessionUser, AccionAutorizacion.EliminarRegistro))
            {
                throw new UnauthorizedAccessException($"Permiso RBAC requerido: {AccionAutorizacion.EliminarRegistro}.");
            }

            int usageCount = await GetCatalogUsageCountInternalAsync(conn, tx, entityKind, keyValue, ct).ConfigureAwait(false);
            if (usageCount > 0)
            {
                throw new InvalidOperationException(
                    $"No se puede eliminar '{keyValue}' porque está asociado a {usageCount:N0} registro(s) histórico(s) o en tránsito. " +
                    "Utilice 'Desactivar' para ocultarlo en nuevos pesajes sin perder trazabilidad.");
            }

            await using var cmd = new FbCommand($"DELETE FROM {table} WHERE UPPER(TRIM({keyCol})) = @K", conn, tx);
            AddParam(cmd, "@K", keyValue.ToUpperInvariant());
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            short auditUser = actorId ?? _db.CurrentUserProvider?.Invoke()?.Id ?? 0;
            await SecurityRepository.InsertAuditInternalAsync(conn, tx, caps, auditUser, "CATALOGOS", table, keyValue, "ELIMINAR", "Eliminado físicamente sin referencias históricas", ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private static (string Table, string KeyCol) ResolveCatalogTable(string entityKind) => entityKind.ToUpperInvariant() switch
    {
        "CLIENTE" => ("DBCLIENTES", "RUT"),
        "PRODUCTO" => ("DBPRODUCTOS", "PRODUCTO"),
        "ORIGEN" => ("DBORIGEN", "ORIGEN"),
        "DESTINO" => ("DBDESTINOS", "DESTINO"),
        "CHOFER" => ("DBCHOFERES", "CHOFER"),
        "TRANSP" => ("DBTRANSP", "TRANSP"),
        "CAMION" => ("DBCAMIONES", "PATENTE"),
        _ => throw new ArgumentException("Tipo de catálogo no reconocido.", nameof(entityKind))
    };

    private static async Task<bool> ExistsByKeyAsync(FbConnection conn, FbTransaction tx, string table, string keyCol, string keyValue, CancellationToken ct)
    {
        await using var cmd = new FbCommand($"SELECT COUNT(*) FROM {table} WHERE UPPER(TRIM({keyCol})) = @K", conn, tx);
        AddParam(cmd, "@K", keyValue.ToUpperInvariant());
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<short> ResolveExistingIngresoAsync(FbConnection conn, FbTransaction tx, string table, string keyCol, string keyValue, short fallback, CancellationToken ct)
    {
        await using var cmd = new FbCommand($"SELECT FIRST 1 USUAING FROM {table} WHERE UPPER(TRIM({keyCol})) = @K", conn, tx);
        AddParam(cmd, "@K", keyValue.ToUpperInvariant());
        object? val = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        short existing = val is null or DBNull ? (short)0 : Convert.ToInt16(val, CultureInfo.InvariantCulture);
        return existing > 0 ? existing : fallback;
    }

    private static async Task<int> GetCatalogUsageCountInternalAsync(FbConnection conn, FbTransaction? tx, string entityKind, string keyValue, CancellationToken ct)
    {
        string clean = entityKind.Equals("CAMION", StringComparison.OrdinalIgnoreCase)
            ? ChileanValidators.NormalizarPatente(keyValue)
            : keyValue.Trim().ToUpperInvariant();
        if (clean.Length == 0) return 0;

        async Task<int> CountAsync(string sql)
        {
            await using var cmd = new FbCommand(sql, conn, tx);
            AddParam(cmd, "@K", clean);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        return entityKind.ToUpperInvariant() switch
        {
            "CLIENTE" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(CLIENTE)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(CLIENTE)) = @K) + (SELECT COUNT(*) FROM DBTRAN_ANUL WHERE UPPER(TRIM(CLIENTE)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "PRODUCTO" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(PRODUCTO)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(PRODUCTO)) = @K) + (SELECT COUNT(*) FROM DBTRAN_ANUL WHERE UPPER(TRIM(PRODUCTO)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "ORIGEN" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(ORIGEN)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(ORIGEN)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "DESTINO" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(DESTINO)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(DESTINO)) = @K) + (SELECT COUNT(*) FROM DBTRAN_ANUL WHERE UPPER(TRIM(DESTINO)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "CHOFER" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(CHOFER)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(CHOFER)) = @K) + (SELECT COUNT(*) FROM DBMOPPJES WHERE UPPER(TRIM(CHOFER)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "TRANSP" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(TRANSP)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(TRANSP)) = @K) + (SELECT COUNT(*) FROM DBCAMIONES WHERE UPPER(TRIM(TRANSP)) = @K) + (SELECT COUNT(*) FROM DBMOPPJES WHERE UPPER(TRIM(TRANSP)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            "CAMION" => await CountAsync("SELECT (SELECT COUNT(*) FROM DBPESAJES WHERE UPPER(TRIM(PATENTE)) = @K OR UPPER(TRIM(ACOPLADO)) = @K) + (SELECT COUNT(*) FROM DBTRANSITO WHERE UPPER(TRIM(PATENTE)) = @K OR UPPER(TRIM(ACOPLADO)) = @K) + (SELECT COUNT(*) FROM DBTRAN_ANUL WHERE UPPER(TRIM(PATENTE)) = @K) + (SELECT COUNT(*) FROM DBMOPPJES WHERE UPPER(TRIM(PATENTE)) = @K) FROM RDB$DATABASE").ConfigureAwait(false),
            _ => 0
        };
    }

    private static Cliente MapCliente(FbDataReader r, bool hasActivo) => new()
    {
        Rut = GetStr(r, "RUT"),
        Digito = GetStr(r, "DIGITO"),
        Nombre = GetStr(r, "NOMBRE"),
        Direccion = GetStr(r, "DIRECCION"),
        Giro = GetStr(r, "GIRO"),
        Comuna = GetStr(r, "COMUNA"),
        Ciudad = GetStr(r, "CIUDAD"),
        Telefono = GetStr(r, "TELEFONO"),
        Fax = GetStr(r, "FAX"),
        Casilla = GetStr(r, "CASILLA"),
        Activo = !hasActivo || GetFlag(r, "ACTIVO", true),
        UsuarioIngreso = GetShort(r, "USUAING"),
        UsuarioModificacion = GetShort(r, "USUAMOD")
    };

    private static Camion MapCamion(FbDataReader r, bool hasActivo) => new()
    {
        Patente = GetStr(r, "PATENTE"),
        Acoplado = GetStr(r, "ACOPLADO"),
        Transportista = GetStr(r, "TRANSP"),
        Chofer = GetStr(r, "CHOFER"),
        TipoMop = GetShort(r, "TMOP"),
        Largo = GetShort(r, "LARGO"),
        Tara = GetInt(r, "TARA"),
        FechaTara = GetDate(r, "FTARA"),
        HoraTara = GetStr(r, "HTARA"),
        TaraRegistrada = GetFlag(r, "TARAREG"),
        FechaTaraRegistrada = GetDate(r, "FTARAREG"),
        DiasValidez = GetShort(r, "NDIAS"),
        Activo = !hasActivo || GetFlag(r, "ACTIVO", true),
        UsuarioIngreso = GetShort(r, "USUAING"),
        UsuarioModificacion = GetShort(r, "USUAMOD")
    };
}
