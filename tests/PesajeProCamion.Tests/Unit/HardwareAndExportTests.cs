using System.Buffers.Binary;
using System.Drawing.Printing;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using PesajeProCamion.Data.Configuration;
using PesajeProCamion.Data.Migration;
using PesajeProCamion.Domain.Diagnostics;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Services;
using PesajeProCamion.Hardware.Export;
using PesajeProCamion.Hardware.Printing;
using PesajeProCamion.Hardware.Scale;
using Xunit;

namespace PesajeProCamion.Tests.Unit;

[Collection("SequentialUiAndLogger")]
public sealed class HardwareAndExportTests
{
    [Fact]
    public void SerialFrameParser_ParsesFragmentedFramesAndStability()
    {
        var cfg = new ConfiguracionSistema { VisorStx = 2, VisorPosData = 3, VisorLenData = 5, VLimit = 3, VDelta = 10 };
        var parser = new SerialFrameParser();

        byte[] chunk1 = [0x99, 0x02, (byte)' ', (byte)'2', (byte)'4'];
        byte[] chunk2 = [(byte)'5', (byte)'8', (byte)'0', (byte)' ', (byte)'k', (byte)'g', (byte)'\r', (byte)'\n'];

        Assert.Null(parser.TryFeedBytes(chunk1, cfg));
        ParsedWeightFrame? frame = parser.TryFeedBytes(chunk2, cfg);
        Assert.NotNull(frame);
        Assert.True(frame.Valid);
        Assert.Equal(24580, frame.PesoKg);

        Assert.False(parser.UpdateStability(24580, cfg));
        Assert.False(parser.UpdateStability(24585, cfg));
        Assert.True(parser.UpdateStability(24580, cfg));
    }

    [Fact]
    public void DynamicAxleProcessor_AppliesTrimmedMeanAndCalibration()
    {
        var cfg = new ConfiguracionSistema { VmopUnder = 350, VmopOver = 350, VmopCutLeft = 20, VmopCutRight = 20 };
        cfg.Calibraciones[0] = 100;
        cfg.Offsets[0] = -50;
        var proc = new DynamicAxleProcessor();

        double[] samples = [100, 6200, 6500, 6520, 6480, 6500, 6510, 6490, 6500, 6500, 9999, 200];
        int? captured = null;
        foreach (double s in samples)
        {
            int? res = proc.FeedSample(s, cfg);
            if (res.HasValue) captured = res.Value;
        }

        Assert.NotNull(captured);
        Assert.InRange(captured.Value, 6500, 6650); // ~6500 + 100 - 50 = 6550
    }

    [Fact]
    public void TicketPrinter_FixesTyposAndFormatsCommercialAndMopTickets()
    {
        var basc = new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS S.A.C", Descripcion = "BASCULA 1", Direccion = "PLACILLA" };
        var p = new Pesaje { FolioPesaje = 123, Patente = "ABCD12", Bruto = 30000, Tara = 12000, Neto = 18000, NombreCliente = "ACME", NombreProducto = "RESINA" };
        string txt = TicketPrinterService.BuildRawTicketText(p, basc);
        Assert.Contains("000123", txt, StringComparison.Ordinal);
        Assert.Contains("18,000", txt.Replace(".", ",", StringComparison.Ordinal), StringComparison.Ordinal);

        var mop = new PesajeMop { FolioMop = 5, Patente = "ABCD12", TipoMop = 510, Largo = 18, Bruto = 42000, Maximo = 45000, Estado = EstadoNormaMop.DentroDeNorma };
        string mopTxt = TicketPrinterService.BuildRawMopBoletoText(mop, basc, "TRANS", "CHOFER");
        Assert.Contains("CONTROL CAMINERO M.O.P.", mopTxt, StringComparison.Ordinal);
        Assert.DoesNotContain("CAMIMERO", mopTxt, StringComparison.Ordinal);

        // Verificar que CreateStandardReportDocument reinicia contadores en BeginPrint (preview -> imprimir real no imprime en blanco)
        var rep = new StandardTableReport
        {
            Title = "INFORME PRUEBA",
            Subtitle = "Subtitulo",
            SheetName = "Prueba",
            Kpis = [("Total", "2")],
            Headers = ["Folio", "Patente", "Neto"],
            Rows = [[1, "ABCD12", 15000], [2, "EFGH34", 18000]],
            TotalsRow = ["TOTAL", "", 33000],
            FolioColumnIndex = 0,
            Landscape = true
        };
        using PrintDocument doc = TicketPrinterService.CreateStandardReportDocument(rep);
        var ctrl1 = new PreviewPrintController();
        doc.PrintController = ctrl1;
        doc.Print();
        PreviewPageInfo[] previewPages = ctrl1.GetPreviewPageInfo();
        Assert.NotEmpty(previewPages);

        var ctrl2 = new PreviewPrintController();
        doc.PrintController = ctrl2;
        doc.Print();
        PreviewPageInfo[] printPages = ctrl2.GetPreviewPageInfo();
        Assert.Equal(previewPages.Length, printPages.Length);

        using PrintDocument mopDoc = TicketPrinterService.CreateMopBoletoDocument(mop, basc, "TRANS", "CHOFER");
        var mopCtrl = new PreviewPrintController();
        mopDoc.PrintController = mopCtrl;
        mopDoc.Print();
        Assert.Single(mopCtrl.GetPreviewPageInfo());
    }

    [Fact]
    public void DataExporter_ProducesValidXlsxCsvAndDbfFiles()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"pesaje_export_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string xlsx = Path.Combine(tmpDir, "test.xlsx");
            DataExporter.ExportToXlsx(xlsx, "Pesajes", ["Folio", "Cliente & Co"], [[1, "ACME <Test>"]]);
            using (ZipArchive zip = ZipFile.OpenRead(xlsx))
            {
                Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
                using var sr = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
                string xml = sr.ReadToEnd();
                Assert.Contains("ACME &lt;Test&gt;", xml, StringComparison.Ordinal);
            }

            string dbf = Path.Combine(tmpDir, "test.dbf");
            DataExporter.ExportToDbf(dbf, [("FLPESAJE", 10), ("PATENTE", 8)], [["101", "ABCD12"]]);
            byte[] bytes = File.ReadAllBytes(dbf);
            Assert.Equal(0x03, bytes[0]);
            Assert.True(bytes.Length > 80);

            string csv = Path.Combine(tmpDir, "test.csv");
            DataExporter.ExportToCsv(csv, ["Col1", "Col2"], [["A;B", "C"]]);
            string csvText = File.ReadAllText(csv, Encoding.UTF8);
            Assert.Contains("\"A;B\";C", csvText, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void LineDelimitedSerialParser_And_RemoteUncPathResolver_And_AppLogger_WorkCorrectly()
    {
        // 1. Parser RS-232 sin STX (modo línea CR/LF) y FeedRawAsciiTestFrame
        var cfgNoStx = new ConfiguracionSistema { VisorStx = 0, VisorPosData = 1, VisorLenData = 8, VLimit = 1, VDelta = 10 };
        using var scale = new ScaleReaderService();
        scale.UpdateConfig(cfgNoStx);
        int seenKg = 0;
        scale.ReadingReceived += (_, e) => seenKg = e.WeightKg;
        scale.FeedRawAsciiTestFrame("ST,GS,+ 18450 kg\r\n");
        Assert.Equal(18450, seenKg);

        // 2. Resolución automática de ruta compartida de red UNC -> Host + candidatos Firebird
        (string? host, IReadOnlyList<string> candidates) = RemoteDatabaseResolver.BuildCandidates("localhost", @"\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB");
        Assert.Equal("192.168.2.56", host);
        Assert.Contains("/bdwm/placilla2/WMDBSPC.GDB", candidates, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(@"C:\bdwm\placilla2\WMDBSPC.GDB", candidates, StringComparer.OrdinalIgnoreCase);

        // 3. AppLogger registra y exporta errores
        AppLogger.Info("UnitTest", "Evento de prueba");
        AppLogger.ErrorDetail("UnitTest", "Error de prueba controlado", "Detalle de pila");
        Assert.Contains(AppLogger.GetEntries(), e => e.Message == "Error de prueba controlado");
    }

    [Fact]
    public void DataExporter_ProducesValidPdf_MultiSheetAnalyticsXlsx_AndTicketPdf()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"pesaje_bi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            List<Pesaje> rows = Enumerable.Range(1, 45).Select(i => new Pesaje
            {
                FolioPesaje = 1000 + i,
                Patente = i % 2 == 0 ? "CHHW80" : "HKWK38",
                Cliente = "C01",
                NombreCliente = "CAMBIASO CLIENTE",
                Origen = "O01",
                NombreOrigen = "PLACILLA",
                Producto = "PR1",
                NombreProducto = "SCRAP HDPE",
                FechaIngreso = DateTime.Today,
                HoraIngreso = "08:00",
                FechaSalida = DateTime.Today,
                HoraSalida = "08:40",
                Bruto = 28000,
                Tara = 12000,
                Neto = 16000
            }).ToList();

            var filter = new ReportFilterCriteria { Desde = DateTime.Today.AddDays(-7), Hasta = DateTime.Today };
            AnalyticsResult analytics = AnalyticsCalculator.FilterAndAnalyze(rows, filter);

            string pdfReport = Path.Combine(tmpDir, "informe.pdf");
            DataExporter.ExportToPdf(
                pdfReport,
                "INFORME ANALITICO KPI",
                "Prueba multipágina",
                [("Total Tickets", "45"), ("Toneladas", "720.00 t")],
                ["Folio", "Patente", "Cliente", "Producto", "Neto"],
                rows.Select(r => (IReadOnlyList<object?>)[r.FolioPesaje, r.Patente, r.NombreCliente, r.NombreProducto, r.Neto]).ToList());

            string pdfContent = File.ReadAllText(pdfReport, Encoding.ASCII);
            Assert.StartsWith("%PDF-1.4", pdfContent, StringComparison.Ordinal);
            Assert.Contains("%%EOF", pdfContent, StringComparison.Ordinal);
            Assert.Contains("/Count 2", pdfContent, StringComparison.Ordinal); // 45 rows span 2 landscape pages cleanly

            string multiXlsx = Path.Combine(tmpDir, "analytics.xlsx");
            DataExporter.ExportAnalyticsWorkbookToXlsx(multiXlsx, filter, analytics, rows);
            using (ZipArchive zip = ZipFile.OpenRead(multiXlsx))
            {
                for (int s = 1; s <= 9; s++)
                {
                    Assert.NotNull(zip.GetEntry($"xl/worksheets/sheet{s}.xml"));
                }
            }

            // Verificar orientación Portrait en PDF estándar cuando Landscape = false
            string portraitPdf = Path.Combine(tmpDir, "informe_portrait.pdf");
            DataExporter.ExportStandardReportToPdf(portraitPdf, new StandardTableReport
            {
                Title = "PORTRAIT CHECK",
                Headers = ["Folio", "Patente", "Neto"],
                Rows = [[1, "ABCD12", 12000]],
                TotalsRow = ["TOTAL", "", 12000],
                FolioColumnIndex = 0,
                Landscape = false
            });
            string portPdfBytes = File.ReadAllText(portraitPdf, Encoding.ASCII);
            Assert.Contains("/MediaBox [0 0 595 842]", portPdfBytes, StringComparison.Ordinal);

            string ticketPdf = Path.Combine(tmpDir, "ticket_1001.pdf");
            var vis = new TicketFieldVisibility
            {
                MostrarPatente = true,
                MostrarCliente = true,
                MostrarProducto = true,
                MostrarOrigen = false,
                MostrarDestino = false,
                MostrarTransportista = false,
                MostrarChofer = false,
                MostrarGuiaDespacho = true
            };
            Pesaje sampleCustom = rows[0];
            sampleCustom.Fardos = 51;
            sampleCustom.TipoPesaje = TipoPesaje.Despacho;
            TicketPrinterService.ExportCommercialTicketToPdf(
                ticketPdf,
                sampleCustom,
                new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS", Direccion = "PLACILLA", Rut = "1-9" },
                visibility: vis);
            string ticketBytes = File.ReadAllText(ticketPdf, Encoding.ASCII);
            Assert.StartsWith("%PDF-1.4", ticketBytes, StringComparison.Ordinal);
            Assert.Contains("TICKET DE PESAJE COMERCIAL", ticketBytes, StringComparison.Ordinal);
            Assert.Contains("DESPACHO DE CARGA", ticketBytes, StringComparison.Ordinal);
            Assert.Contains("Folio: 001001", ticketBytes, StringComparison.Ordinal);
            Assert.DoesNotContain("ORIGEN / PROVEEDOR:", ticketBytes, StringComparison.Ordinal);
            Assert.DoesNotContain("TRANSPORTISTA:", ticketBytes, StringComparison.Ordinal);
            Assert.Contains("%%EOF", ticketBytes, StringComparison.Ordinal);

            // Visibility toggles for Estado & Fardos across PDF, Text & XLSX
            var hiddenEstadoFardos = new TicketFieldVisibility
            {
                MostrarEstado = false,
                MostrarFardos = false,
                MostrarPatente = true,
                MostrarCliente = true,
                MostrarProducto = true
            };
            string rawNoEstNoFardos = TicketPrinterService.BuildRawTicketText(
                sampleCustom,
                new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS" },
                visibility: hiddenEstadoFardos);
            Assert.Contains("N° Folio: 001001", rawNoEstNoFardos, StringComparison.Ordinal);
            Assert.DoesNotContain("ESTADO:", rawNoEstNoFardos, StringComparison.Ordinal);
            Assert.DoesNotContain("CANTIDAD DE FARDOS:", rawNoEstNoFardos, StringComparison.Ordinal);

            string rawWithAll = TicketPrinterService.BuildRawTicketText(
                sampleCustom,
                new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS" },
                visibility: new TicketFieldVisibility { MostrarEstado = true, MostrarFardos = true });
            Assert.Contains("ESTADO:", rawWithAll, StringComparison.Ordinal);
            Assert.Contains("CANTIDAD DE FARDOS  : 51", rawWithAll, StringComparison.Ordinal);

            string ticketXlsx = Path.Combine(tmpDir, "ticket_1001.xlsx");
            TicketPrinterService.ExportCommercialTicketToXlsx(
                ticketXlsx,
                sampleCustom,
                new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS", Direccion = "PLACILLA", Rut = "1-9" },
                visibility: new TicketFieldVisibility { MostrarEstado = true, MostrarFardos = true });
            using (ZipArchive tZip = ZipFile.OpenRead(ticketXlsx))
            {
                ZipArchiveEntry? sh = tZip.GetEntry("xl/worksheets/sheet1.xml");
                Assert.NotNull(sh);
                using var sr = new StreamReader(sh.Open());
                string sheetXml = sr.ReadToEnd();
                Assert.Contains("001001", sheetXml, StringComparison.Ordinal);
                Assert.Contains("DESPACHO DE CARGA", sheetXml, StringComparison.Ordinal);
                Assert.Contains("CANTIDAD DE FARDOS", sheetXml, StringComparison.Ordinal);
                Assert.Contains("PESO NETO", sheetXml, StringComparison.Ordinal);
            }

            string stdRepXlsx = Path.Combine(tmpDir, "std_report.xlsx");
            var stdRep = new StandardTableReport
            {
                Title = "REPORTE ESTANDAR V23",
                Subtitle = "Filtro prueba",
                SheetName = "Pesajes",
                Headers = ["N° Folio", "Patente", "Fardos", "Bruto (kg)", "Tara (kg)", "Neto (kg)"],
                Rows = [[1001, "CHHW80", 51, 28000, 12000, 16000]],
                TotalsRow = ["TOTAL", string.Empty, 51, 28000, 12000, 16000],
                FolioColumnIndex = 0,
                BoldHighlightColumnIndices = new HashSet<int> { 5 }
            };
            DataExporter.ExportStandardReportToXlsx(stdRepXlsx, stdRep);
            using (ZipArchive rZip = ZipFile.OpenRead(stdRepXlsx))
            {
                using var wbSr = new StreamReader(rZip.GetEntry("xl/workbook.xml")!.Open());
                Assert.Contains("_xlnm.Print_Titles", wbSr.ReadToEnd(), StringComparison.Ordinal);
                using var stSr = new StreamReader(rZip.GetEntry("xl/styles.xml")!.Open());
                Assert.Contains("000000", stSr.ReadToEnd(), StringComparison.Ordinal);
            }
            using var printDoc = TicketPrinterService.CreateStandardReportDocument(stdRep);
            Assert.NotNull(printDoc);

            string rawHidden = TicketPrinterService.BuildRawTicketText(
                sampleCustom,
                new BasculaInfo { NombreEmpresa = "CAMBIASO HNOS" },
                visibility: vis);
            Assert.Contains("DESPACHO DE CARGA", rawHidden, StringComparison.Ordinal);
            Assert.DoesNotContain("ORIGEN / PROVEEDOR", rawHidden, StringComparison.Ordinal);
            Assert.DoesNotContain("TRANSPORTISTA", rawHidden, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void AppLogger_RedactsSecrets_DeduplicatesRepeats_RotatesBySize_AndPrunesExpiredLogs()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"pesaje_log_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        long prevMaxSize = AppLogger.MaxFileSizeBytes;
        int prevRetention = AppLogger.RetentionDays;
        try
        {
            AppLogger.ClearMemory();
            AppLogger.ConfigureDirectory(tmpDir);
            AppLogger.RetentionDays = 30;
            AppLogger.MaxFileSizeBytes = 512;

            // 1. Secret redaction + CorrelationId
            string corr = AppLogger.Critical(
                "AuthTest",
                "Fallo conectando con PWD=supersecret;Password=Cambias0;Token=Bearer tok_abc.123",
                new InvalidOperationException("PAT ghp_1234567890abcdef no autorizado"));
            Assert.StartsWith("OP-", corr, StringComparison.Ordinal);

            AppLogEntry? top = AppLogger.GetEntries().FirstOrDefault(e => e.CorrelationId == corr);
            Assert.NotNull(top);
            Assert.Equal(AppLogLevel.Critical, top.Level);
            Assert.Equal(corr, top.CorrelationId);
            Assert.DoesNotContain("supersecret", top.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Cambias0", top.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tok_abc.123", top.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ghp_1234567890abcdef", top.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("***REDACTED***", top.Message, StringComparison.Ordinal);

            // 2. Repeated error deduplication window
            for (int i = 0; i < 4; i++)
            {
                AppLogger.ErrorDetail("LoopTest", "Timeout repetido", "Socket error 10060");
            }
            AppLogEntry? dedup = AppLogger.GetEntries().FirstOrDefault(e => e.Source == "LoopTest");
            Assert.NotNull(dedup);
            Assert.Equal("Timeout repetido", dedup.Message);
            Assert.Equal(4, dedup.RepeatCount);

            // 3. Size-based log rotation
            for (int i = 0; i < 16; i++)
            {
                AppLogger.Debug("RotationTest", $"Mensaje de relleno #{i:D2} para superar el umbral de 512 bytes de rotación segura en disco.");
            }
            string activeFile = AppLogger.CurrentLogFilePath;
            string rotatedFile = Path.Combine(tmpDir, $"pesaje_{DateTime.Today:yyyyMMdd}_001.log");
            Assert.True(File.Exists(activeFile));
            Assert.True(File.Exists(rotatedFile));

            // 4. Expired log pruning
            string oldFile = Path.Combine(tmpDir, "pesaje_20200101.log");
            File.WriteAllText(oldFile, "old log");
            File.SetLastWriteTime(oldFile, DateTime.Today.AddDays(-45));
            int pruned = AppLogger.PruneExpiredLogs(tmpDir);
            Assert.True(pruned >= 1);
            Assert.False(File.Exists(oldFile));

            // 5. DatabaseSettings.EffectiveCommandTimeout bounds + DatabaseSessionFactory.CreateCommand
            var dbSettings = new PesajeProCamion.Data.Configuration.DatabaseSettings { CommandTimeout = 2 };
            Assert.Equal(5, dbSettings.EffectiveCommandTimeout);
            dbSettings.CommandTimeout = 999;
            Assert.Equal(300, dbSettings.EffectiveCommandTimeout);
            dbSettings.CommandTimeout = 45;
            var sessionFactory = new PesajeProCamion.Data.Infrastructure.DatabaseSessionFactory(dbSettings);
            using var fbConn = new FirebirdSql.Data.FirebirdClient.FbConnection(dbSettings.BuildConnectionString());
            using var cmd = sessionFactory.CreateCommand("SELECT 1 FROM RDB$DATABASE", fbConn);
            Assert.Equal(45, cmd.CommandTimeout);
        }
        finally
        {
            AppLogger.MaxFileSizeBytes = prevMaxSize;
            AppLogger.RetentionDays = prevRetention;
            AppLogger.ResetDirectory();
            AppLogger.ClearMemory();
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, true);
            }
        }
    }

    [Fact]
    public void Ods9BinaryReader_RejectsInvalidHeaderAndZeroPageSize()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"wm_ods_bad_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string badZeros = Path.Combine(tmpDir, "zeros.gdb");
            File.WriteAllBytes(badZeros, new byte[4096]);
            Assert.Throws<InvalidDataException>(() => new Ods9BinaryReader(badZeros));

            string truncated = Path.Combine(tmpDir, "short.gdb");
            File.WriteAllText(truncated, "not a gdb file");
            Assert.Throws<InvalidDataException>(() => new Ods9BinaryReader(truncated));

            byte[] badVersion = new byte[4096];
            badVersion[0] = 0x01;
            BinaryPrimitives.WriteUInt16LittleEndian(badVersion.AsSpan(16, 2), 4096);
            BinaryPrimitives.WriteUInt16LittleEndian(badVersion.AsSpan(18, 2), 15);
            string badOdsPath = Path.Combine(tmpDir, "ods15.gdb");
            File.WriteAllBytes(badOdsPath, badVersion);
            Assert.Throws<InvalidDataException>(() => new Ods9BinaryReader(badOdsPath));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void DataExporter_ExportToCsv_NeutralizesFormulaInjection_AndPreservesNegatives()
    {
        string csvPath = Path.Combine(Path.GetTempPath(), $"wm_csv_sec_{Guid.NewGuid():N}.csv");
        try
        {
            DataExporter.ExportToCsv(
                csvPath,
                ["Patente", "Obs", "Saldo"],
                [
                    ["ABCD12", "=CMD|' /C calc'!A0", "-150"],
                    ["EFGH34", "+1+1", "@SUM(1,1)"],
                    ["IJKL56", "\t1+1", "-CMD|calc"]
                ]);

            string content = File.ReadAllText(csvPath, Encoding.UTF8);
            Assert.Contains("'=CMD|' /C calc'!A0", content);
            Assert.Contains("'+1+1", content);
            Assert.Contains("'@SUM(1,1)", content);
            Assert.Contains("'\t1+1", content);
            Assert.Contains("'-CMD|calc", content);
            Assert.Contains("-150", content);
            Assert.DoesNotContain("'-150", content);
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public void ComPortDiagnostics_And_ScaleReaderService_OpenCloseReleaseAndPnpWorkCleanly()
    {
        Assert.Equal(18, ComPortDiagnostics.TryParsePortNumber("COM18 — USB-SERIAL CH340 [Disponible]"));
        Assert.Equal("COM18", ComPortDiagnostics.FormatPortName(18));
        Assert.Null(ComPortDiagnostics.TryParsePortNumber("SIN PUERTO"));

        ComPortReport report = ComPortDiagnostics.InspectAllPorts(probeOpen: false);
        Assert.NotNull(report.SummaryText);

        using var scale = new ScaleReaderService();
        var cfg = new ConfiguracionSistema();

        // Unplugged/missing port fails cleanly with diagnostic
        if (!ScaleReaderService.GetAvailablePorts().Contains("COM250", StringComparer.OrdinalIgnoreCase) &&
            ScaleReaderService.GetAvailablePorts().Length > 0)
        {
            Assert.False(scale.TryOpenSerial(new HardwareSetup { Device = "BASCULA", ComNumber = 250 }, cfg, out string? missingErr));
            Assert.False(string.IsNullOrWhiteSpace(missingErr));
            Assert.False(scale.IsSerialOpen);
        }

        if (ScaleReaderService.GetAvailablePorts().Contains("COM1", StringComparer.OrdinalIgnoreCase))
        {
            var hw1 = new HardwareSetup { Device = "BASCULA", ComNumber = 1, BaudRateIndex = 0, DataBitsIndex = 1, ParityIndex = 0 };
            if (scale.TryOpenSerial(hw1, cfg, out _))
            {
                Assert.True(scale.IsSerialOpen);
                Assert.Equal("COM1", scale.ActivePortName);

                // Liberar manualmente para Windows / devmgmt y reabrir rápido sin 'Access denied'
                scale.ReleasePortForExternalTool();
                Assert.False(scale.IsSerialOpen);
                Assert.Null(scale.ActivePortName);
                Assert.True(scale.TryOpenSerial(hw1, cfg, out string? reopenErr), reopenErr);
                Assert.True(scale.IsSerialOpen);

                // Simular WM_DEVICECHANGE (DBT_DEVICEQUERYREMOVE = 0x8001) con DEV_BROADCAST_PORT("COM1")
                byte[] nameBytes = Encoding.Unicode.GetBytes("COM1\0");
                int sz = 12 + nameBytes.Length;
                IntPtr ptr = Marshal.AllocHGlobal(sz);
                try
                {
                    Marshal.WriteInt32(ptr, 0, sz);
                    Marshal.WriteInt32(ptr, 4, 3); // DBT_DEVTYP_PORT
                    Marshal.WriteInt32(ptr, 8, 0);
                    Marshal.Copy(nameBytes, 0, IntPtr.Add(ptr, 12), nameBytes.Length);
                    bool handled = scale.HandleWindowMessage(0x0219, (IntPtr)0x8001, ptr, out IntPtr res);
                    Assert.True(handled);
                    Assert.Equal((IntPtr)1, res);
                    Assert.False(scale.IsSerialOpen);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }
    }
}
