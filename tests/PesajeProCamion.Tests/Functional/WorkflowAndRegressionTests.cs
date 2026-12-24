using PesajeProCamion.Data.Configuration;
using PesajeProCamion.Data.Infrastructure;
using PesajeProCamion.Data.Repositories;
using PesajeProCamion.Data.Schema;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Hardware.Scale;
using Xunit;

namespace PesajeProCamion.Tests.Functional;

public sealed class WorkflowAndRegressionTests
{
    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task EndToEnd_CommercialAndMopWeighing_And_RegressionBugs_WorkCleanly()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_func_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            var db = new DatabaseSessionFactory(settings);
            var catalogs = new CatalogRepository(db);
            var security = new SecurityRepository(db);
            var weighing = new WeighingRepository(db);
            var mopRepo = new MopRepository(db);

            // Seed catalogs + norms
            await catalogs.SaveClienteAsync(new Cliente { Rut = "76543210", Digito = "K", Nombre = "CLIENTE PRUEBA" }, 1);
            await catalogs.SaveProductoAsync(new Producto { Codigo = "P001", Descripcion = "CARGA GENERAL" }, 1);

            // 1. Primer Pesaje -> Tránsito (Despacho donde entrada < salida)
            int folio = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = " ab cd 12 ",
                Cliente = "76543210",
                Producto = "P001",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                Bruto = 14000,
                Tara = 0,
                TipoPesaje = TipoPesaje.Despacho,
                UsuarioIngreso = 1
            });
            Assert.True(folio >= 1);
            List<RegistroTransito> transito = await weighing.GetTransitoAsync();
            Assert.Single(transito);
            Assert.Equal("ABCD12", transito[0].Patente);

            // 2. Segundo Pesaje -> DBPESAJES + DBCAMIONES
            await weighing.CompletarPesajeAsync(new Pesaje
            {
                FolioPesaje = folio,
                Patente = "ABCD12",
                Cliente = "76543210",
                Producto = "P001",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "08:30",
                Bruto = 14000,
                Tara = 29500,
                TipoPesaje = TipoPesaje.Despacho,
                UsuarioIngreso = 1,
                UsuarioSalida = 1
            });

            Assert.Empty(await weighing.GetTransitoAsync());
            Pesaje? p1 = await weighing.GetPesajePorFolioAsync(folio);
            Assert.NotNull(p1);
            Assert.Equal(15500, p1.Neto);

            // 3. Second pesaje to verify ToggleAnularPesaje DOES NOT touch other folios (regression for legacy PA_DEL_PESAJES bug!)
            int folio2 = await weighing.CompletarPesajeAsync(new Pesaje
            {
                Patente = "EFGH34",
                Cliente = "76543210",
                Producto = "P001",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "09:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "09:20",
                Bruto = 25000,
                Tara = 10000,
                TipoPesaje = TipoPesaje.Recepcion,
                UsuarioIngreso = 1,
                UsuarioSalida = 1
            });

            await weighing.ToggleAnularPesajeAsync(folio, 1);
            Pesaje? p1Anul = await weighing.GetPesajePorFolioAsync(folio);
            Pesaje? p2Untouched = await weighing.GetPesajePorFolioAsync(folio2);
            Assert.True(p1Anul!.Anulado);
            Assert.Equal(0, p1Anul.Neto);
            Assert.False(p2Untouched!.Anulado);
            Assert.Equal(15000, p2Untouched.Neto);

            // Reactivate p1: verifies ABS(BRUTO - TARA) = +15500 (not -15500!)
            await weighing.ToggleAnularPesajeAsync(folio, 1);
            Pesaje? p1React = await weighing.GetPesajePorFolioAsync(folio);
            Assert.False(p1React!.Anulado);
            Assert.Equal(15500, p1React.Neto);

            // 4. Eliminar Tránsito archives into DBTRAN_ANUL
            int folioTrAnul = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "ANUL99",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:00",
                Bruto = 10000,
                UsuarioIngreso = 1
            });
            await weighing.EliminarTransitoAsync(folioTrAnul, 1, "Camión retirado sin descarga");
            Assert.Empty(await weighing.GetTransitoAsync());
            Assert.Single(await weighing.GetTransitoAnuladoAsync(DateTime.Today, DateTime.Today));

            // 5. Tonelaje por turno & Audit Log populated cleanly
            List<ResumenTurno> turnos = await weighing.GetTonelajePorTurnoAsync(DateTime.Today, DateTime.Today);
            Assert.Equal(2, turnos.Sum(t => t.CantidadPesajes));
            Assert.NotEmpty(await security.GetAuditLogsAsync(DateTime.Today, DateTime.Today));

            // 6. ScaleReader simulation check
            using var scale = new ScaleReaderService();
            int seen = -1;
            scale.ReadingReceived += (_, e) => seen = e.WeightKg;
            scale.EnableSimulation(await catalogs.GetConfigAsync(), 22340);
            Assert.Equal(22340, seen);
            Assert.Empty(await mopRepo.GetPesajesMopAsync(DateTime.Today, DateTime.Today));
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task AdminBarriagada_UserCrud_And_TicketFolioConflictProtection_WorkCleanly()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_crud_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            var db = new DatabaseSessionFactory(settings);
            var security = new SecurityRepository(db);
            var weighing = new WeighingRepository(db);

            // 1. Verificar cuenta administradora barriagada / Cambias0
            Usuario? admin = await security.AuthenticateByLoginAsync(null, "barriagada", "Cambias0", 2);
            Assert.NotNull(admin);
            Assert.Equal("BARRIAGADA", admin.Nombre);
            Assert.Equal(PerfilOperacion.Administracion, admin.Perfil);

            // 2. CRUD Usuarios + Reset Password + Protección último administrador
            await Assert.ThrowsAsync<InvalidOperationException>(() => security.DeleteUsuarioAsync(admin.Id, admin.Id));

            short opId = await security.SaveUsuarioAsync(new Usuario
            {
                Nombre = "OPERADOR UNO",
                Cargo = "BASCULA",
                Perfil = PerfilOperacion.OperacionPesaje,
                Activo = true,
                PuedeAgregar = true,
                PuedeImprimir = true,
                IngresoPesaje = true
            }, "ClaveInicial1", admin.Id);
            Assert.True(opId > 0);
            Assert.NotNull(await security.AuthenticateByLoginAsync(null, "OPERADOR UNO", "ClaveInicial1", 2));

            await security.ResetPasswordAsync(opId, "Nueva999", admin.Id);
            Assert.Null(await security.AuthenticateByLoginAsync(null, "OPERADOR UNO", "ClaveInicial1", 2));
            Assert.NotNull(await security.AuthenticateByLoginAsync(null, "OPERADOR UNO", "Nueva999", 2));

            await security.SetUsuarioActivoAsync(opId, false, admin.Id);
            Assert.Null(await security.AuthenticateByLoginAsync(null, "OPERADOR UNO", "Nueva999", 2));

            await security.DeleteUsuarioAsync(opId, admin.Id);

            // 3. Crear y Modificar Tickets respetando En Proceso sin conflicto de folio
            int inProcessFolio = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "PROC11",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:00",
                Bruto = 14000,
                UsuarioIngreso = admin.Id
            });

            FolioAvailabilityResult chkInProcess = await weighing.CheckFolioAvailabilityAsync(inProcessFolio);
            Assert.False(chkInProcess.Disponible);
            Assert.Equal(FolioEstadoCheck.EnProcesoTransito, chkInProcess.Estado);

            // Intentar crear ticket manual usando el folio EN PROCESO debe ser rechazado
            await Assert.ThrowsAsync<InvalidOperationException>(() => weighing.CreateManualTicketAsync(new Pesaje
            {
                FolioPesaje = inProcessFolio,
                Patente = "CHOC99",
                Bruto = 20000,
                Tara = 10000,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:15",
                FechaSalida = DateTime.Today,
                HoraSalida = "10:25"
            }, crearEnProceso: false, admin.Id));

            // Modificar vehículo En Proceso manteniendo exactamente su folio sin colisión
            RegistroTransito? trLoaded = await weighing.GetTransitoPorPatenteAsync("PROC11");
            Assert.NotNull(trLoaded);
            trLoaded.Observacion1 = "EDITADO EN PROCESO";
            await weighing.ModificarTransitoAsync(trLoaded, admin.Id);
            Assert.Equal("EDITADO EN PROCESO", (await weighing.GetTransitoPorPatenteAsync("PROC11"))!.Observacion1);

            // Crear ticket manual automático obtiene folio siguiente libre (> inProcessFolio)
            int manualFolio = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "MANU22",
                Bruto = 32000,
                Tara = 12000,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "11:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "11:20"
            }, crearEnProceso: false, admin.Id);
            Assert.True(manualFolio > inProcessFolio);

            Pesaje? manualLoaded = await weighing.GetPesajePorFolioAsync(manualFolio);
            Assert.NotNull(manualLoaded);
            Assert.Equal(20000, manualLoaded.Neto);
            manualLoaded.Tara = 14000;
            await weighing.ModificarPesajeAsync(manualLoaded, admin.Id);
            Assert.Equal(18000, (await weighing.GetPesajePorFolioAsync(manualFolio))!.Neto);

            // 4. Ingreso manual independiente Bruto/Tara/Neto + División en 2 respetando En Proceso
            int splitSourceFolio = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "DIV100",
                Cliente = "C1",
                Producto = "P1",
                Bruto = 25000,
                Tara = 10000,
                Neto = 10, // manual override (Neto = 10)
                FechaIngreso = DateTime.Today,
                HoraIngreso = "12:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "12:15",
                TipoPesaje = TipoPesaje.Despacho
            }, crearEnProceso: false, admin.Id, preserveManualNeto: true);

            Pesaje? preSplit = await weighing.GetPesajePorFolioAsync(splitSourceFolio);
            Assert.NotNull(preSplit);
            Assert.Equal(10, preSplit.Neto);

            // Insertar un registro en tránsito justo después para confirmar que SplitTicketAsync salta el folio En Proceso
            int blockingTransitoFolio = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "BLOK88",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "12:20",
                Bruto = 18000,
                UsuarioIngreso = admin.Id
            });

            (int b1, int t1, int n1, int b2, int t2, int n2) = TicketCustomizationHelper.ComputeSplitWeights(20, 10, 10, 6);
            TicketSplitResult splitRes = await weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = splitSourceFolio,
                NetoParte1 = n1,
                NetoParte2 = n2,
                BrutoParte1 = b1,
                TaraParte1 = t1,
                BrutoParte2 = b2,
                TaraParte2 = t2
            }, admin.Id);

            Assert.Equal(splitSourceFolio, splitRes.OriginalFolio);
            Assert.True(splitRes.NewFolio > blockingTransitoFolio);
            Assert.NotNull(await weighing.GetTransitoPorPatenteAsync("BLOK88")); // folio en proceso intacto

            Pesaje? pOrigAfter = await weighing.GetPesajePorFolioAsync(splitRes.OriginalFolio);
            Pesaje? pNewAfter = await weighing.GetPesajePorFolioAsync(splitRes.NewFolio);
            Assert.NotNull(pOrigAfter);
            Assert.NotNull(pNewAfter);
            Assert.Equal(6, pOrigAfter.Neto);
            Assert.Equal(4, pNewAfter.Neto);
            Assert.Equal("DIV100", pNewAfter.Patente);
            Assert.Equal(TipoPesaje.Despacho, pNewAfter.TipoPesaje);
            Assert.Equal(0, pOrigAfter.FolioOrigen);
            Assert.Equal(splitRes.OriginalFolio, pNewAfter.FolioOrigen);
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task RemoteLegacySchema_Login_Logs_TransitoAnul_Split_WorkWithoutColumnErrors()
    {
        // Replica exactamente las restricciones del servidor remoto ODS 9:
        // Sin ID_LOG en DBLOGSINGRESO, sin columnas de auditoría en DBTRAN_ANUL (+ GDESPACHO INTEGER),
        // sin DBAUDITLOG, sin GEN_*, PASS_WORD VARCHAR(10), NOMBRE VARCHAR(20), OBSERVA VARCHAR(50), CHOFER VARCHAR(12).
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_legacy_shape_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath, Dialect = 3, Charset = "UTF8" };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            await using (var rawConn = new FirebirdSql.Data.FirebirdClient.FbConnection(settings.BuildConnectionString()))
            {
                await rawConn.OpenAsync();
                string[] ddl =
                [
                    "DROP TABLE DBAUDITLOG",
                    "DROP TABLE DBLOGSINGRESO",
                    "CREATE TABLE DBLOGSINGRESO (USUARIO INTEGER, SISTEMA INTEGER, FECHA DATE, HORA VARCHAR(5), TURNO INTEGER, ACCION INTEGER)",
                    "DROP TABLE DBTRAN_ANUL",
                    "CREATE TABLE DBTRAN_ANUL (FLPESAJE INTEGER, PATENTE VARCHAR(8), ACOPLADO VARCHAR(8), PRODUCTO VARCHAR(10), CLIENTE VARCHAR(10), DESTINO VARCHAR(10), GDESPACHO INTEGER, NETOINF INTEGER, FECHAING DATE, HORAING VARCHAR(5), BRUTO INTEGER, TARA INTEGER, TMOP INTEGER, LARGO INTEGER, MAXBRUTO INTEGER, OBSERVA VARCHAR(50), CHOFER VARCHAR(35), TRANSP VARCHAR(10), USUAING SMALLINT)",
                    "DROP INDEX IDX_DBUSUARIOS_NOMBRE",
                    "ALTER TABLE DBUSUARIOS DROP PASS_WORD",
                    "ALTER TABLE DBUSUARIOS ADD PASS_WORD VARCHAR(10)",
                    "ALTER TABLE DBUSUARIOS DROP NOMBRE",
                    "ALTER TABLE DBUSUARIOS ADD NOMBRE VARCHAR(20)",
                    "ALTER TABLE DBPESAJES DROP OBSERVA1",
                    "ALTER TABLE DBPESAJES ADD OBSERVA1 VARCHAR(50)",
                    "ALTER TABLE DBPESAJES DROP OBSERVA2",
                    "ALTER TABLE DBPESAJES ADD OBSERVA2 VARCHAR(50)",
                    "ALTER TABLE DBPESAJES DROP CHOFER",
                    "ALTER TABLE DBPESAJES ADD CHOFER VARCHAR(12)",
                    "ALTER TABLE DBTRANSITO DROP OBSERVA1",
                    "ALTER TABLE DBTRANSITO ADD OBSERVA1 VARCHAR(50)",
                    "ALTER TABLE DBTRANSITO DROP CHOFER",
                    "ALTER TABLE DBTRANSITO ADD CHOFER VARCHAR(12)",
                    "DELETE FROM DBUSUARIOS"
                ];
                foreach (string sql in ddl)
                {
                    await using var cmd = new FirebirdSql.Data.FirebirdClient.FbCommand(sql, rawConn);
                    await cmd.ExecuteNonQueryAsync();
                }
            }
            DatabaseSessionFactory.InvalidateCapabilitiesCache();

            // 1. EnsureBarriagadaAdminAsync en BD con PASS_WORD VARCHAR(10) no debe truncar
            await FirebirdSchemaManager.EnsureBarriagadaAdminAsync(settings);

            var db = new DatabaseSessionFactory(settings);
            var security = new SecurityRepository(db);
            var weighing = new WeighingRepository(db);

            // 2. Autenticar barriagada y BORIS-style plain password + insertar DBLOGSINGRESO SIN ID_LOG
            Usuario? logged = await security.AuthenticateByLoginAsync(null, "barriagada", "Cambias0", 2);
            Assert.NotNull(logged);
            List<LogIngreso> logs = await security.GetLogsIngresoAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
            Assert.NotEmpty(logs);

            // 3. Crear tránsito con strings largos -> FitLength sin truncation + Eliminar hacia DBTRAN_ANUL legacy sin USUAANUL/FECHAANUL
            int fTr = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "LEG123",
                GuiaDespacho = "GD-NO-INT",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "13:10",
                Bruto = 20000,
                Chofer = "NOMBRE CHOFER DEMASIADO LARGO",
                Observacion1 = new string('X', 90),
                UsuarioIngreso = logged.Id
            });
            await weighing.EliminarTransitoAsync(fTr, logged.Id, "Prueba anulación legacy");
            List<RegistroTransitoAnulado> anulados = await weighing.GetTransitoAnuladoAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
            Assert.Contains(anulados, a => a.FolioPesaje == fTr);

            // 4. Crear y dividir ticket en DB legacy respetando longitudes de OBSERVA1/OBSERVA2 (50) + Fardos
            int f1 = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "LEG456",
                Bruto = 20,
                Tara = 10,
                Neto = 10,
                Fardos = 51,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "13:15",
                FechaSalida = DateTime.Today,
                HoraSalida = "13:20",
                Observacion1 = new string('O', 90)
            }, crearEnProceso: false, logged.Id, preserveManualNeto: true);

            Pesaje? legacyCreated = await weighing.GetPesajePorFolioAsync(f1);
            Assert.NotNull(legacyCreated);
            Assert.Equal(51, legacyCreated.Fardos);

            TicketSplitResult split = await weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = f1,
                NetoParte1 = 6,
                NetoParte2 = 4,
                BrutoParte1 = 16,
                TaraParte1 = 10,
                BrutoParte2 = 14,
                TaraParte2 = 10,
                FardosParte1 = 31,
                FardosParte2 = 20
            }, logged.Id);
            Assert.Equal(6, (await weighing.GetPesajePorFolioAsync(split.OriginalFolio))!.Neto);
            Assert.Equal(4, (await weighing.GetPesajePorFolioAsync(split.NewFolio))!.Neto);
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task Migration_PreservesLegacyTickets_SupportsFardosDistribution_AndNeverWipesHiddenData()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_mig_fardos_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            // 1. Inicializar BD y simular versión pre-v2.3.0 (sin columna FARDOS) con tickets históricos existentes
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            await using (var rawConn = new FirebirdSql.Data.FirebirdClient.FbConnection(settings.BuildConnectionString()))
            {
                await rawConn.OpenAsync();
                string[] preUpgradeSql =
                [
                    "INSERT INTO DBPESAJES (FLPESAJE, PATENTE, BRUTO, TARA, NETO, TPESAJE, FECHAING, HORAING, FECHASAL, HORASAL, OBSERVA1, ANULADO, USUAING) VALUES (55, 'OLD123', 30000, 12000, 18000, 1, CURRENT_DATE, '08:00', CURRENT_DATE, '08:30', 'GUIA 1 / 51 FARDOS', '0', 1)",
                    "INSERT INTO DBTRANSITO (FLPESAJE, PATENTE, BRUTO, TARA, TPESAJE, FECHAING, HORAING, USUAING) VALUES (56, 'OLDTRN', 15000, 0, 1, CURRENT_DATE, '09:00', 1)",
                    "ALTER TABLE DBPESAJES DROP FARDOS",
                    "ALTER TABLE DBTRANSITO DROP FARDOS",
                    "ALTER TABLE DBTRAN_ANUL DROP FARDOS"
                ];
                foreach (string sql in preUpgradeSql)
                {
                    await using var cmd = new FirebirdSql.Data.FirebirdClient.FbCommand(sql, rawConn);
                    await cmd.ExecuteNonQueryAsync();
                }
            }
            DatabaseSessionFactory.InvalidateCapabilitiesCache();

            // 2. Ejecutar migración idempotente v2.3.0
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            DatabaseSessionFactory.InvalidateCapabilitiesCache();

            var db = new DatabaseSessionFactory(settings);
            var weighing = new WeighingRepository(db);

            // 3. Tickets previos preservados íntegramente
            Pesaje? legacyHist = await weighing.GetPesajePorFolioAsync(55);
            Assert.NotNull(legacyHist);
            Assert.Equal("OLD123", legacyHist.Patente);
            Assert.Equal(18000, legacyHist.Neto);
            Assert.Equal(51, legacyHist.Fardos); // extraído de observación legada sin alterar el registro

            List<RegistroTransito> transitos = await weighing.GetTransitoAsync();
            Assert.Contains(transitos, t => t.FolioPesaje == 56 && t.Patente == "OLDTRN");

            // 4. Alta de ticket con Fardos persistido y validación explícita al dividir (evitar duplicación silenciosa)
            int fSrc = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "FAR230",
                Bruto = 20,
                Tara = 10,
                Neto = 10,
                Fardos = 51,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "10:15"
            }, crearEnProceso: false, 1, preserveManualNeto: true);

            // Sin confirmación explícita, suma distinta (51 + 51) debe ser rechazada
            await Assert.ThrowsAsync<InvalidOperationException>(() => weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = fSrc,
                NetoParte1 = 6,
                NetoParte2 = 4,
                BrutoParte1 = 16,
                TaraParte1 = 10,
                BrutoParte2 = 14,
                TaraParte2 = 10,
                FardosParte1 = 51,
                FardosParte2 = 51,
                ConfirmarFardosPersonalizados = false
            }, usuarioId: 1));

            // Con reparto proporcional (31 + 20 = 51) respeta fardos sin duplicación
            TicketSplitResult splitOk = await weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = fSrc,
                NetoParte1 = 6,
                NetoParte2 = 4,
                BrutoParte1 = 16,
                TaraParte1 = 10,
                BrutoParte2 = 14,
                TaraParte2 = 10,
                FardosParte1 = 31,
                FardosParte2 = 20
            }, usuarioId: 1);

            Pesaje? pPart1 = await weighing.GetPesajePorFolioAsync(splitOk.OriginalFolio);
            Pesaje? pPart2 = await weighing.GetPesajePorFolioAsync(splitOk.NewFolio);
            Assert.Equal(31, pPart1!.Fardos);
            Assert.Equal(20, pPart2!.Fardos);
            Assert.Equal(51, pPart1.Fardos + pPart2.Fardos);
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task WeighingRepository_PreventsDuplicateCompletion_PreservesProduct12Chars_AndPointLookupsWork()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_v25_reg_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            var db = new DatabaseSessionFactory(settings);
            var catalogs = new CatalogRepository(db);
            var weighing = new WeighingRepository(db);

            await catalogs.SaveClienteAsync(new Cliente { Rut = "76543210", Digito = "K", Nombre = "CLIENTE DOCE" }, 1);
            await catalogs.SaveProductoAsync(new Producto { Codigo = "530000000912", Descripcion = "SCRAP 12 CARACTERES" }, 1);
            await catalogs.SaveOrigenAsync(new Origen { Codigo = "OR01", Descripcion = "BODEGA NORTE" }, 1);
            await catalogs.SaveDestinoAsync(new Destino { Codigo = "DE01", Descripcion = "PLANTA RECICLAJE" }, 1);
            await catalogs.SaveChoferAsync(new Chofer { Rut = "16428039", Digito = "K", Nombre = "CARLOS VALDIVIA" }, 1);
            await catalogs.SaveTransportistaAsync(new Transportista { Rut = "17050099", Digito = "7", Nombre = "TRANS PACIFICO" }, 1);

            Assert.Equal("SCRAP 12 CARACTERES", (await catalogs.GetProductoAsync("530000000912"))?.Descripcion);
            Assert.Equal("BODEGA NORTE", (await catalogs.GetOrigenAsync("OR01"))?.Descripcion);
            Assert.Equal("PLANTA RECICLAJE", (await catalogs.GetDestinoAsync("DE01"))?.Descripcion);
            Assert.Equal("CARLOS VALDIVIA", (await catalogs.GetChoferAsync("16428039"))?.Nombre);
            Assert.Equal("TRANS PACIFICO", (await catalogs.GetTransportistaAsync("17050099"))?.Nombre);
            Assert.Equal("CLIENTE DOCE", (await catalogs.GetClienteAsync("76543210"))?.Nombre);

            DateTime ahora = DateTime.Now;
            int folio = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "ABCD12",
                Producto = "530000000912",
                Cliente = "76543210",
                Origen = "OR01",
                Destino = "DE01",
                Chofer = "16428039",
                Transportista = "17050099",
                Bruto = 30440,
                Tara = 0,
                TipoPesaje = TipoPesaje.Recepcion,
                FechaIngreso = ahora.Date,
                HoraIngreso = "08:15",
                UsuarioIngreso = 1
            });

            RegistroTransito? transit = await weighing.GetTransitoPorPatenteAsync("abcd12");
            Assert.NotNull(transit);
            Assert.Equal(folio, transit.FolioPesaje);
            Assert.Equal("530000000912", transit.Producto);
            Assert.Equal("SCRAP 12 CARACTERES", transit.NombreProducto);
            Assert.Equal("CLIENTE DOCE", transit.NombreCliente);
            Assert.Equal("OR01", transit.Origen);
            Assert.Equal("DE01", transit.Destino);

            var cierre = new Pesaje
            {
                FolioPesaje = folio,
                Patente = "ABCD12",
                Producto = "530000000912",
                Cliente = "76543210",
                Origen = "OR01",
                Destino = "DE01",
                Chofer = "16428039",
                Transportista = "17050099",
                Bruto = 30440,
                Tara = 14990,
                Neto = 15450,
                TipoPesaje = TipoPesaje.Recepcion,
                FechaIngreso = ahora.Date,
                HoraIngreso = "08:15",
                FechaSalida = ahora.Date,
                HoraSalida = "09:00",
                UsuarioIngreso = 1,
                UsuarioSalida = 1
            };

            int completedFolio = await weighing.CompletarPesajeAsync(cierre);
            Assert.Equal(folio, completedFolio);
            await Assert.ThrowsAsync<InvalidOperationException>(() => weighing.CompletarPesajeAsync(cierre));

            List<Pesaje> rows = await weighing.QueryPesajesAsync(patente: "ABCD12", incluirAnulados: true);
            Pesaje? saved = rows.SingleOrDefault(x => x.FolioPesaje == folio);
            Assert.NotNull(saved);
            Assert.Equal("530000000912", saved.Producto);
            Assert.Equal("SCRAP 12 CARACTERES", saved.NombreProducto);
            Assert.Equal("CLIENTE DOCE", saved.NombreCliente);
            Assert.Equal("BODEGA NORTE", saved.NombreOrigen);
            Assert.Equal("PLANTA RECICLAJE", saved.NombreDestino);
            Assert.Equal("TRANS PACIFICO", saved.NombreTransportista);
            Assert.Equal("CARLOS VALDIVIA", saved.NombreChofer);
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task CatalogRepository_SaveBasculaAndHardwareSetup_NeverTruncateOnLegacySchema()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_basc_leg_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            await using (var rawConn = new FirebirdSql.Data.FirebirdClient.FbConnection(settings.BuildConnectionString()))
            {
                await rawConn.OpenAsync();
                string[] alterSql =
                [
                    "ALTER TABLE DBBASCULAS DROP DESCRIP",
                    "ALTER TABLE DBBASCULAS ADD DESCRIP VARCHAR(25)",
                    "ALTER TABLE DBBASCULAS DROP NOMBRE",
                    "ALTER TABLE DBBASCULAS ADD NOMBRE VARCHAR(30)",
                    "ALTER TABLE DBBASCULAS DROP DIRECCION",
                    "ALTER TABLE DBBASCULAS ADD DIRECCION VARCHAR(30)",
                    "ALTER TABLE DBHWSETUP DROP PRINTER",
                    "ALTER TABLE DBHWSETUP ADD PRINTER SMALLINT"
                ];
                foreach (string sql in alterSql)
                {
                    await using var cmd = new FirebirdSql.Data.FirebirdClient.FbCommand(sql, rawConn);
                    await cmd.ExecuteNonQueryAsync();
                }
            }

            DatabaseSessionFactory.InvalidateCapabilitiesCache();
            var db = new DatabaseSessionFactory(settings);
            DatabaseCapabilities caps = await db.GetCapabilitiesAsync();
            Assert.Equal(25, caps.BasculaDescripMaxLength);
            Assert.Equal(30, caps.BasculaNombreMaxLength);
            Assert.Equal(30, caps.BasculaDireccionMaxLength);
            Assert.True(caps.HwPrinterIsInteger);

            var catalogs = new CatalogRepository(db);
            await catalogs.SaveBasculaAsync(new BasculaInfo
            {
                Bascula = 1,
                Descripcion = "VIRGINIA BRAVO 655 BODEGA VICKY PLANTA 1 EXTENDIDA",
                NombreEmpresa = "CAMBIASO HERMANOS SOCIEDAD ANONIMA COMERCIAL CHILE",
                Direccion = "VIRGINIA BRAVO 655 BODEGA VICKY PLACILLA VALPARAISO",
                Rut = "80500400-1",
                NroInstalacion = "INST-000123456",
                FolioPesajeMop = 5
            }, usuarioId: 1);

            BasculaInfo saved = await catalogs.GetBasculaAsync(1);
            Assert.Equal(25, saved.Descripcion.Length);
            Assert.Equal(30, saved.NombreEmpresa.Length);
            Assert.Equal(30, saved.Direccion.Length);
            Assert.Equal(10, saved.NroInstalacion.Length);

            await catalogs.SaveHardwareSetupAsync(new HardwareSetup
            {
                Device = "BASCULA_EXTENDIDA",
                ComNumber = 3,
                BaudRateIndex = 0,
                ParityIndex = 0,
                DataBitsIndex = 1,
                Printer = "Microsoft Print to PDF"
            });
            HardwareSetup savedHw = await catalogs.GetHardwareSetupAsync("BASCULA_EXTENDIDA"[..caps.HwDeviceMaxLength]);
            Assert.Equal(3, savedHw.ComNumber);
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task P1_MopSeeds_ConcurrentFolios_SplitValidation_And_ToggleAnular_WorkCleanly()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_p1_audit_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            var db = new DatabaseSessionFactory(settings);
            var catalogs = new CatalogRepository(db);
            var security = new SecurityRepository(db);
            var weighing = new WeighingRepository(db);
            var mopRepo = new MopRepository(db);

            Usuario? admin = await security.AuthenticateByLoginAsync(null, "barriagada", "Cambias0", 2);
            Assert.NotNull(admin);

            // 1. Verificar siembra normativa MOP y DBTCARGA en BD nueva
            var (camiones, tandems, ejes, largos) = await mopRepo.GetNormativaCompletaAsync();
            Assert.Equal(64, camiones.Count);
            Assert.Equal(13, tandems.Count); // 1..12 D.S. 158 + 13 RS>=315mm D.S. 181
            Assert.Equal(29, ejes.Count);
            Assert.Equal(3, largos.Count);
            Assert.Equal(11, (await catalogs.GetTiposCargaAsync()).Count);

            // 2. Guardia contra patente duplicada en tránsito
            int tr1 = await weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "TRDU99",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                Bruto = 15000,
                UsuarioIngreso = admin.Id
            });
            Assert.True(tr1 > 0);
            await Assert.ThrowsAsync<InvalidOperationException>(() => weighing.RegistrarIngresoTransitoAsync(new RegistroTransito
            {
                Patente = "TRDU99",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:05",
                Bruto = 16000,
                UsuarioIngreso = admin.Id
            }));

            // 3. Asignación concurrente de folios sin colisiones ni errores
            Task<int>[] concurrentTasks = Enumerable.Range(0, 6)
                .Select(i => weighing.CreateManualTicketAsync(new Pesaje
                {
                    Patente = $"CC100{i}",
                    Bruto = 28000,
                    Tara = 12000,
                    FechaIngreso = DateTime.Today,
                    HoraIngreso = "09:00",
                    FechaSalida = DateTime.Today,
                    HoraSalida = "09:15"
                }, crearEnProceso: false, admin.Id))
                .ToArray();
            int[] concurrentFolios = await Task.WhenAll(concurrentTasks);
            Assert.Equal(6, concurrentFolios.Distinct().Count());

            // 4. Validación |Bruto - Tara| != Neto en división + conservación total de Fardos sin duplicación
            int fSrc = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "FAR77",
                Bruto = 30000,
                Tara = 15000,
                Fardos = 50,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "10:20"
            }, crearEnProceso: false, admin.Id);

            await Assert.ThrowsAsync<InvalidOperationException>(() => weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = fSrc,
                BrutoParte1 = 29000,
                TaraParte1 = 15000,
                NetoParte1 = 9000, // inconsistente: |29000 - 15000| = 14000 != 9000
                BrutoParte2 = 21000,
                TaraParte2 = 15000,
                NetoParte2 = 6000
            }, admin.Id));

            TicketSplitResult splitOk = await weighing.SplitTicketAsync(new TicketSplitRequest
            {
                OriginalFolio = fSrc,
                BrutoParte1 = 24000,
                TaraParte1 = 15000,
                NetoParte1 = 9000,
                BrutoParte2 = 21000,
                TaraParte2 = 15000,
                NetoParte2 = 6000,
                FardosParte1 = 30,
                FardosParte2 = 20
            }, admin.Id);
            Pesaje? s1 = await weighing.GetPesajePorFolioAsync(splitOk.OriginalFolio);
            Pesaje? s2 = await weighing.GetPesajePorFolioAsync(splitOk.NewFolio);
            Assert.NotNull(s1);
            Assert.NotNull(s2);
            Assert.Equal(30, s1.Fardos);
            Assert.Equal(20, s2.Fardos);
            Assert.Equal(fSrc, s2.FolioOrigen);

            // 5. ToggleAnularPesajeAsync actualiza USUAMOD correctamente también al reactivar
            await weighing.ToggleAnularPesajeAsync(fSrc, admin.Id);
            Pesaje? anulado = await weighing.GetPesajePorFolioAsync(fSrc);
            Assert.NotNull(anulado);
            Assert.True(anulado.Anulado);
            Assert.Equal(admin.Id, anulado.UsuarioModificacion);
            Assert.Equal(admin.Id, anulado.UsuarioEliminacion);

            await weighing.ToggleAnularPesajeAsync(fSrc, admin.Id);
            Pesaje? reactivado = await weighing.GetPesajePorFolioAsync(fSrc);
            Assert.NotNull(reactivado);
            Assert.False(reactivado.Anulado);
            Assert.Equal(admin.Id, reactivado.UsuarioModificacion);
            Assert.Equal((short)0, reactivado.UsuarioEliminacion);

            // 6. CompletarPesajeAsync con FolioPesajeMop vincula DBMOPPJES.FLPESAJE
            int flMop = await mopRepo.SavePesajeMopAsync(new PesajeMop
            {
                Patente = "TRDU99",
                Fecha = DateTime.Today,
                Hora = "08:02",
                TipoMop = 510,
                Largo = 18,
                Bruto = 42000,
                Maximo = 45000,
                Sobrepeso = 0,
                Estado = EstadoNormaMop.DentroDeNorma,
                UsuarioId = admin.Id
            });
            int completed = await weighing.CompletarPesajeAsync(new Pesaje
            {
                FolioPesaje = tr1,
                Patente = "TRDU99",
                FolioPesajeMop = flMop,
                Bruto = 42000,
                Tara = 15000,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "08:20",
                UsuarioIngreso = admin.Id,
                UsuarioSalida = admin.Id
            });
            List<PesajeMop> mops = await mopRepo.GetPesajesMopAsync(DateTime.Today, DateTime.Today);
            PesajeMop? mopSaved = mops.FirstOrDefault(m => m.FolioMop == flMop);
            Assert.NotNull(mopSaved);
            Assert.Equal(completed, mopSaved.FolioPesaje);

            // 7. P2 Consistencia SQL turnos y CountTransitoAsync vs AnalyticsCalculator
            Assert.Equal(0, await weighing.CountTransitoAsync());
            List<ResumenTurno> turnos = await weighing.GetTonelajePorTurnoAsync(DateTime.Today, DateTime.Today);
            List<Pesaje> allToday = await weighing.QueryPesajesAsync(DateTime.Today, DateTime.Today, incluirAnulados: false);
            var biToday = Domain.Services.AnalyticsCalculator.FilterAndAnalyze(allToday);
            Assert.Equal(biToday.Kpis.TotalNetoKg, turnos.Sum(t => (long)t.TotalNetoKg));
            Assert.Equal(biToday.Kpis.TotalTaraKg, turnos.Sum(t => (long)t.TotalTaraKg));
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }

    [Fact]
    [Trait("Requires", "LocalFixture")]
    public async Task P3_P4_CatalogLifecycle_ConfigLimits_DirectRbac_And_PasswordSecurity_WorkCleanly()
    {
        string fdbPath = Path.Combine(Path.GetTempPath(), $"wm_p3_p4_audit_{Guid.NewGuid():N}.fdb");
        var settings = new DatabaseSettings { DataSource = "localhost", Port = 3050, DatabasePath = fdbPath };
        try
        {
            await FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings);
            var db = new DatabaseSessionFactory(settings);
            var catalogs = new CatalogRepository(db);
            var security = new SecurityRepository(db);
            var weighing = new WeighingRepository(db);

            Usuario? admin = await security.AuthenticateByLoginAsync(null, "barriagada", "Cambias0", 2);
            Assert.NotNull(admin);

            // 1. SaveConfigAsync persiste VLimit y VDelta correctamente
            ConfiguracionSistema cfg = await catalogs.GetConfigAsync();
            cfg.VLimit = 7;
            cfg.VDelta = 25;
            await catalogs.SaveConfigAsync(cfg, admin.Id);
            ConfiguracionSistema reloadedCfg = await catalogs.GetConfigAsync();
            Assert.Equal(7, reloadedCfg.VLimit);
            Assert.Equal(25, reloadedCfg.VDelta);

            // 2. Ciclo de vida de catálogos: ACTIVO, historial de uso, bloqueo de borrado con tickets y soloActivos
            await catalogs.SaveClienteAsync(new Cliente { Rut = "77111222", Digito = "7", Nombre = "CLIENTE P3 HISTORIA" }, admin.Id);
            await catalogs.SaveClienteAsync(new Cliente { Rut = "77333444", Digito = "K", Nombre = "CLIENTE P3 SIN USO" }, admin.Id);
            Assert.Contains(await catalogs.GetClientesAsync(soloActivos: true), c => c.Rut == "77111222");

            int folioHist = await weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "P3HV99",
                Cliente = "77111222",
                Bruto = 25000,
                Tara = 10000,
                FechaIngreso = DateTime.Today,
                HoraIngreso = "10:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "10:15"
            }, crearEnProceso: false, admin.Id);

            Assert.True(await catalogs.GetCatalogUsageCountAsync("CLIENTE", "77111222") >= 1);
            List<CatalogUsageEntry> history = await catalogs.GetCatalogUsageHistoryAsync("CLIENTE", "77111222", 20);
            Assert.Contains(history, h => h.Folio == folioHist && h.Patente == "P3HV99");

            // Borrado físico bloqueado cuando existen pesajes históricos
            await Assert.ThrowsAsync<InvalidOperationException>(() => catalogs.DeleteClienteAsync("77111222", admin.Id));

            // Desactivar preserva historial y consulta de ticket, pero oculta en soloActivos: true
            await catalogs.SetCatalogActivoAsync("CLIENTE", "77111222", false, admin.Id);
            Assert.DoesNotContain(await catalogs.GetClientesAsync(soloActivos: true), c => c.Rut == "77111222");
            Assert.Contains(await catalogs.GetClientesAsync(soloActivos: false), c => c.Rut == "77111222" && !c.Activo);
            Pesaje? ticketConInactivo = await weighing.GetPesajePorFolioAsync(folioHist);
            Assert.NotNull(ticketConInactivo);
            Assert.Equal("CLIENTE P3 HISTORIA", ticketConInactivo.NombreCliente);

            // Registro sin historial sí permite eliminación física
            await catalogs.DeleteClienteAsync("77333444", admin.Id);
            Assert.DoesNotContain(await catalogs.GetClientesAsync(soloActivos: false), c => c.Rut == "77333444");

            // 3. P4 Política de contraseñas: no se permite usuario nuevo vacío ni < 6 caracteres
            await Assert.ThrowsAsync<InvalidOperationException>(() => security.SaveUsuarioAsync(new Usuario
            {
                Nombre = "WEAK_EMPTY",
                Perfil = PerfilOperacion.OperacionPesaje,
                Activo = true
            }, null, admin.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => security.SaveUsuarioAsync(new Usuario
            {
                Nombre = "WEAK_SHORT",
                Perfil = PerfilOperacion.OperacionPesaje,
                Activo = true
            }, "123", admin.Id));

            // 4. P4 RBAC en capa de datos: usuario Consulta no puede escribir ni administrar llamando directamente repositorios
            short consultaId = await security.SaveUsuarioAsync(new Usuario
            {
                Nombre = "CONSULTOR_RBAC",
                Cargo = "AUDITOR EXTERNO",
                Perfil = PerfilOperacion.Consulta,
                PuedeAgregar = false,
                PuedeModificar = false,
                PuedeEliminar = false,
                PuedeImprimir = true,
                SupervisorSistema = false,
                IngresoPesaje = false,
                IngresoGestion = true,
                Activo = true
            }, "ClaveSegura2026!", admin.Id);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => weighing.CreateManualTicketAsync(new Pesaje
            {
                Patente = "NOAUTH",
                Bruto = 20000,
                Tara = 10000
            }, crearEnProceso: false, consultaId));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => catalogs.SaveClienteAsync(new Cliente
            {
                Rut = "77999888",
                Digito = "5",
                Nombre = "NO PERMITIDO"
            }, consultaId));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => catalogs.SaveConfigAsync(reloadedCfg, consultaId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => security.DeleteUsuarioAsync(admin.Id, consultaId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => security.SaveUsuarioAsync(new Usuario
            {
                Nombre = "ESCALADO",
                Perfil = PerfilOperacion.Administracion,
                Activo = true
            }, "ClaveSegura2026!", consultaId));
        }
        finally
        {
            FirebirdSql.Data.FirebirdClient.FbConnection.ClearAllPools();
            if (File.Exists(fdbPath)) File.Delete(fdbPath);
        }
    }
}
