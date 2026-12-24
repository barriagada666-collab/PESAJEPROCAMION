using System.Text;
using FirebirdSql.Data.FirebirdClient;
using PesajeProCamion.Data.Configuration;
using PesajeProCamion.Data.Infrastructure;

namespace PesajeProCamion.Data.Schema;

/// <summary>Crea e inicializa de manera idempotente la base de datos Firebird Dialect 3 UTF8.</summary>
public static class FirebirdSchemaManager
{
    public static async Task EnsureDatabaseInitializedAsync(DatabaseSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string? dir = Path.GetDirectoryName(settings.DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string connStr = settings.BuildConnectionString();
        bool exists = await CanOpenAsync(connStr, ct).ConfigureAwait(false);
        if (!exists)
        {
            FbConnection.CreateDatabase(connStr, pageSize: 8192, forcedWrites: true, overwrite: false);
        }

        await using var conn = new FbConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        await EnsureSequencesAsync(conn, ct).ConfigureAwait(false);
        await EnsureTablesAsync(conn, ct).ConfigureAwait(false);
        await EnsureAdditionalColumnsAsync(conn, ct).ConfigureAwait(false);
        await EnsureIndexesAsync(conn, ct).ConfigureAwait(false);
        await EnsureSeedDefaultsAsync(conn, ct).ConfigureAwait(false);
        Infrastructure.DatabaseSessionFactory.InvalidateCapabilitiesCache();
    }

    private static async Task<bool> CanOpenAsync(string connStr, CancellationToken ct)
    {
        try
        {
            await using var conn = new FbConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (FbException)
        {
            return false;
        }
    }

    private static async Task EnsureSequencesAsync(FbConnection conn, CancellationToken ct)
    {
        string[] seqs = ["GEN_FLPESAJE", "GEN_FLPESAJEMOP", "GEN_FLUSUARIO", "GEN_LOGINGRESO", "GEN_AUDITLOG"];
        foreach (string seq in seqs)
        {
            await using var check = new FbCommand("SELECT COUNT(*) FROM RDB$GENERATORS WHERE TRIM(RDB$GENERATOR_NAME) = @N", conn);
            check.Parameters.AddWithValue("@N", seq);
            int count = Convert.ToInt32(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (count == 0)
            {
                await ExecuteDdlAsync(conn, $"CREATE SEQUENCE {seq}", ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task EnsureTablesAsync(FbConnection conn, CancellationToken ct)
    {
        (string TableName, string Ddl)[] tables =
        [
            ("DBBASCULAS", """
                CREATE TABLE DBBASCULAS (
                    BASCULA SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(40),
                    FLPESAJEMOP INTEGER DEFAULT 1 NOT NULL,
                    NROINST VARCHAR(10),
                    RUT VARCHAR(12),
                    NOMBRE VARCHAR(60),
                    DIRECCION VARCHAR(60),
                    FOLIO INTEGER,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBCONFIG", """
                CREATE TABLE DBCONFIG (
                    ID SMALLINT NOT NULL PRIMARY KEY,
                    FECHAINST DATE,
                    NPORCTARA INTEGER DEFAULT 10 NOT NULL,
                    NROCOPTCK INTEGER DEFAULT 1 NOT NULL,
                    BASCENCERO CHAR(1) DEFAULT '1',
                    CEROBASC INTEGER DEFAULT 50,
                    DINACTIVO CHAR(1) DEFAULT '1',
                    STABLEESTATICO CHAR(1),
                    CONFIMPTICKET CHAR(1) DEFAULT '1',
                    SISTOP SMALLINT DEFAULT 1,
                    PRINTINDEX INTEGER DEFAULT 0,
                    PRINTINDEX2 INTEGER DEFAULT 0,
                    TITLE1 VARCHAR(40),
                    TITLE2 VARCHAR(40),
                    TITLE3 VARCHAR(40),
                    SEGACTIVA CHAR(1),
                    VMOPUNDER INTEGER DEFAULT 350,
                    VMOPOVER INTEGER DEFAULT 350,
                    VMOPPRESAMPLE INTEGER DEFAULT 800,
                    VMOPMINSAMPLE INTEGER DEFAULT 500,
                    VMOPLOWSAMPLES INTEGER DEFAULT 5,
                    VMOPHISAMPLES INTEGER DEFAULT 12,
                    VMOPINSIDESAMPLES INTEGER DEFAULT 0,
                    VMOPCUTLEFT INTEGER DEFAULT 30,
                    VMOPCUTRIGHT INTEGER DEFAULT 30,
                    VMOPMAXNODES INTEGER DEFAULT 0,
                    VLIMIT INTEGER DEFAULT 1,
                    VDELTA INTEGER DEFAULT 10,
                    VISOR_STX INTEGER DEFAULT 2,
                    VISOR_POSDATA INTEGER DEFAULT 3,
                    VISOR_LENDATA INTEGER DEFAULT 5,
                    VNRO_FILTROS INTEGER DEFAULT 80,
                    DSTDUPFACTOR DOUBLE PRECISION DEFAULT 1.0,
                    DSTDDOWNFACTOR DOUBLE PRECISION DEFAULT 1.0,
                    OFFSET1 INTEGER DEFAULT 0,
                    OFFSET2 INTEGER DEFAULT 0,
                    OFFSET3 INTEGER DEFAULT 0,
                    OFFSET4 INTEGER DEFAULT 0,
                    OFFSET5 INTEGER DEFAULT 0,
                    OFFSET6 INTEGER DEFAULT 0,
                    OFFSET7 INTEGER DEFAULT 0,
                    CALIB1 INTEGER DEFAULT 0,
                    CALIB2 INTEGER DEFAULT 0,
                    CALIB3 INTEGER DEFAULT 0,
                    CALIB4 INTEGER DEFAULT 0,
                    CALIB5 INTEGER DEFAULT 0,
                    CALIB6 INTEGER DEFAULT 0,
                    CALIB7 INTEGER DEFAULT 0
                )
                """),
            ("DBFOLIOS", """
                CREATE TABLE DBFOLIOS (
                    ID SMALLINT NOT NULL PRIMARY KEY,
                    FLPESAJE INTEGER DEFAULT 1 NOT NULL,
                    FLPESAJEMOP INTEGER DEFAULT 1 NOT NULL,
                    FLUSUARIO INTEGER DEFAULT 1 NOT NULL,
                    FLGDESPACHO INTEGER DEFAULT 1
                )
                """),
            ("DBHWSETUP", """
                CREATE TABLE DBHWSETUP (
                    DEVICE VARCHAR(15) NOT NULL PRIMARY KEY,
                    COMNUMBER SMALLINT DEFAULT 1 NOT NULL,
                    BAUDRATE INTEGER DEFAULT 0 NOT NULL,
                    PARITY INTEGER DEFAULT 0 NOT NULL,
                    DATABITS INTEGER DEFAULT 1 NOT NULL,
                    STOPBITS INTEGER DEFAULT 0,
                    PRINTER VARCHAR(80)
                )
                """),
            ("DBPERFILES", """
                CREATE TABLE DBPERFILES (
                    PERFIL SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(35) NOT NULL
                )
                """),
            ("DBESTPESAJEMOP", """
                CREATE TABLE DBESTPESAJEMOP (
                    ESTADO SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(30) NOT NULL
                )
                """),
            ("DBSISTACCION", """
                CREATE TABLE DBSISTACCION (
                    ACCION SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(25) NOT NULL
                )
                """),
            ("DBSISTEMAS", """
                CREATE TABLE DBSISTEMAS (
                    SISTEMA SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(30) NOT NULL,
                    IP VARCHAR(20)
                )
                """),
            ("DBTPESAJE", """
                CREATE TABLE DBTPESAJE (
                    TPESAJE SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(30) NOT NULL
                )
                """),
            ("DBTCARGA", """
                CREATE TABLE DBTCARGA (
                    TCARGA SMALLINT NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(60) NOT NULL,
                    TCNORMAL SMALLINT DEFAULT 0 NOT NULL,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBUSUARIOS", """
                CREATE TABLE DBUSUARIOS (
                    USUARIO SMALLINT NOT NULL PRIMARY KEY,
                    NOMBRE VARCHAR(40) NOT NULL,
                    CARGO VARCHAR(30),
                    PASS_WORD VARCHAR(128) NOT NULL,
                    ACTIVO CHAR(1) DEFAULT '1' NOT NULL,
                    MODIFICAR CHAR(1) DEFAULT '0' NOT NULL,
                    AGREGAR CHAR(1) DEFAULT '0' NOT NULL,
                    ELIMINAR CHAR(1) DEFAULT '0' NOT NULL,
                    IMPRIMIR CHAR(1) DEFAULT '1' NOT NULL,
                    CAMBIOPW CHAR(1) DEFAULT '1' NOT NULL,
                    INGRESOPJ CHAR(1) DEFAULT '1' NOT NULL,
                    INGRESOGT CHAR(1) DEFAULT '0' NOT NULL,
                    SUPSISTEMA CHAR(1) DEFAULT '0',
                    PERFIL SMALLINT DEFAULT 0 NOT NULL,
                    JTURNO CHAR(1) DEFAULT '0',
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBCLIENTES", """
                CREATE TABLE DBCLIENTES (
                    RUT VARCHAR(10) NOT NULL PRIMARY KEY,
                    DIGITO VARCHAR(1),
                    NOMBRE VARCHAR(60) NOT NULL,
                    DIRECCION VARCHAR(60),
                    GIRO VARCHAR(40),
                    COMUNA VARCHAR(40),
                    CIUDAD VARCHAR(30),
                    TELEFONO VARCHAR(25),
                    FAX VARCHAR(25),
                    CASILLA VARCHAR(25),
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBPRODUCTOS", """
                CREATE TABLE DBPRODUCTOS (
                    PRODUCTO VARCHAR(12) NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(60) NOT NULL,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBORIGEN", """
                CREATE TABLE DBORIGEN (
                    ORIGEN VARCHAR(10) NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(40) NOT NULL,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBDESTINOS", """
                CREATE TABLE DBDESTINOS (
                    DESTINO VARCHAR(10) NOT NULL PRIMARY KEY,
                    DESCRIP VARCHAR(40) NOT NULL,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBCHOFERES", """
                CREATE TABLE DBCHOFERES (
                    CHOFER VARCHAR(12) NOT NULL PRIMARY KEY,
                    DIGITO VARCHAR(1),
                    NOMBRE VARCHAR(45) NOT NULL,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBTRANSP", """
                CREATE TABLE DBTRANSP (
                    TRANSP VARCHAR(10) NOT NULL PRIMARY KEY,
                    DIGITO VARCHAR(1),
                    NOMBRE VARCHAR(45) NOT NULL,
                    DIRECCION VARCHAR(60),
                    CIUDAD VARCHAR(30),
                    TELEFONO VARCHAR(25),
                    FAX VARCHAR(25),
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBCAMIONES", """
                CREATE TABLE DBCAMIONES (
                    PATENTE VARCHAR(8) NOT NULL PRIMARY KEY,
                    ACOPLADO VARCHAR(8),
                    TRANSP VARCHAR(10),
                    CHOFER VARCHAR(35),
                    TMOP SMALLINT DEFAULT 0,
                    LARGO SMALLINT DEFAULT 0,
                    TARA INTEGER DEFAULT 0,
                    FTARA DATE,
                    HTARA VARCHAR(5),
                    TARAREG CHAR(1) DEFAULT '0',
                    FTARAREG DATE,
                    NDIAS SMALLINT DEFAULT 0,
                    USUAING SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0
                )
                """),
            ("DBTRANSITO", """
                CREATE TABLE DBTRANSITO (
                    FLPESAJE INTEGER NOT NULL PRIMARY KEY,
                    PATENTE VARCHAR(8) NOT NULL,
                    ACOPLADO VARCHAR(8),
                    PRODUCTO VARCHAR(12),
                    CLIENTE VARCHAR(10),
                    ORIGEN VARCHAR(10),
                    DESTINO VARCHAR(10),
                    GDESPACHO VARCHAR(50),
                    NETOINF INTEGER DEFAULT 0,
                    FECHAING DATE NOT NULL,
                    HORAING VARCHAR(5),
                    BRUTO INTEGER DEFAULT 0,
                    TARA INTEGER DEFAULT 0,
                    TMOP SMALLINT DEFAULT 0,
                    LARGO SMALLINT DEFAULT 0,
                    MAXBRUTO INTEGER DEFAULT 0,
                    CHOFER VARCHAR(35),
                    OBSERVA1 VARCHAR(120),
                    FARDOS INTEGER DEFAULT 0,
                    TRANSP VARCHAR(10),
                    TPESAJE SMALLINT DEFAULT 1 NOT NULL,
                    SAVEDTOSERVER CHAR(1),
                    USUAING SMALLINT DEFAULT 0,
                    TRASPASO VARCHAR(10)
                )
                """),
            ("DBTRAN_ANUL", """
                CREATE TABLE DBTRAN_ANUL (
                    FLPESAJE INTEGER NOT NULL PRIMARY KEY,
                    PATENTE VARCHAR(8),
                    ACOPLADO VARCHAR(8),
                    PRODUCTO VARCHAR(12),
                    CLIENTE VARCHAR(10),
                    DESTINO VARCHAR(10),
                    GDESPACHO VARCHAR(50),
                    NETOINF INTEGER DEFAULT 0,
                    FECHAING DATE,
                    HORAING VARCHAR(5),
                    BRUTO INTEGER DEFAULT 0,
                    TARA INTEGER DEFAULT 0,
                    TMOP SMALLINT DEFAULT 0,
                    LARGO SMALLINT DEFAULT 0,
                    MAXBRUTO INTEGER DEFAULT 0,
                    OBSERVA VARCHAR(120),
                    CHOFER VARCHAR(35),
                    FARDOS INTEGER DEFAULT 0,
                    TRANSP VARCHAR(10),
                    USUAING SMALLINT DEFAULT 0,
                    FECHAANUL DATE,
                    HORAANUL VARCHAR(5),
                    USUAANUL SMALLINT DEFAULT 0,
                    MOTIVO VARCHAR(120)
                )
                """),
            ("DBPESAJES", """
                CREATE TABLE DBPESAJES (
                    FLPESAJE INTEGER NOT NULL PRIMARY KEY,
                    PATENTE VARCHAR(8) NOT NULL,
                    ACOPLADO VARCHAR(8),
                    FLPESAJEMOP INTEGER DEFAULT 0,
                    PRODUCTO VARCHAR(12),
                    CLIENTE VARCHAR(10),
                    ORIGEN VARCHAR(10),
                    DESTINO VARCHAR(10),
                    GDESPACHO VARCHAR(50),
                    NETOINF INTEGER DEFAULT 0,
                    FECHAING DATE NOT NULL,
                    HORAING VARCHAR(5),
                    FECHASAL DATE,
                    HORASAL VARCHAR(5),
                    FECHAMOD DATE,
                    HORAMOD VARCHAR(5),
                    BRUTO INTEGER DEFAULT 0 NOT NULL,
                    TARA INTEGER DEFAULT 0 NOT NULL,
                    NETO INTEGER DEFAULT 0 NOT NULL,
                    TMOP SMALLINT DEFAULT 0,
                    LARGO SMALLINT DEFAULT 0,
                    MAXBRUTO INTEGER DEFAULT 0,
                    ESTADOMOP CHAR(1) DEFAULT '0',
                    CHOFER VARCHAR(35),
                    TRASPASO VARCHAR(10),
                    OBSERVA1 VARCHAR(120),
                    OBSERVA2 VARCHAR(120),
                    FARDOS INTEGER DEFAULT 0,
                    TRANSP VARCHAR(10),
                    TARAREG CHAR(1) DEFAULT '0',
                    TPESAJE SMALLINT DEFAULT 1 NOT NULL,
                    SAVEDTOSERVER CHAR(1),
                    USUAING SMALLINT DEFAULT 0,
                    USUASAL SMALLINT DEFAULT 0,
                    USUAMOD SMALLINT DEFAULT 0,
                    USUADEL SMALLINT DEFAULT 0,
                    ANULADO CHAR(1) DEFAULT '0' NOT NULL
                )
                """),
            ("DBMOPPJES", """
                CREATE TABLE DBMOPPJES (
                    FLMOP INTEGER NOT NULL,
                    BASCULA SMALLINT NOT NULL,
                    FLPESAJE INTEGER DEFAULT 0,
                    PATENTE VARCHAR(8) NOT NULL,
                    ACOPLADO VARCHAR(8),
                    FECHA DATE NOT NULL,
                    HORA VARCHAR(5),
                    TCARGA SMALLINT DEFAULT 7,
                    TRANSP VARCHAR(10),
                    TMOP SMALLINT DEFAULT 0,
                    LARGO SMALLINT DEFAULT 0,
                    BRUTO INTEGER DEFAULT 0,
                    MAXIMO INTEGER DEFAULT 0,
                    SOBREPESO INTEGER DEFAULT 0,
                    GDESPACHO VARCHAR(12),
                    CHOFER VARCHAR(35),
                    ESTADO CHAR(1) DEFAULT '1',
                    SAVEDTOSERVER CHAR(1),
                    USUARIO SMALLINT DEFAULT 0,
                    CONSTRAINT PK_DBMOPPJES PRIMARY KEY (FLMOP, BASCULA)
                )
                """),
            ("DBMOPDETPJES", """
                CREATE TABLE DBMOPDETPJES (
                    FLMOP INTEGER NOT NULL,
                    BASCULA SMALLINT NOT NULL,
                    EJNRO SMALLINT NOT NULL,
                    EJTPO SMALLINT DEFAULT 0,
                    EJPES INTEGER DEFAULT 0,
                    EJLIM INTEGER DEFAULT 0,
                    TDNRO SMALLINT DEFAULT 0,
                    TDTPO SMALLINT DEFAULT 0,
                    TDPES INTEGER DEFAULT 0,
                    TDLIM INTEGER DEFAULT 0,
                    SAVEDTOSERVER CHAR(1),
                    CONSTRAINT PK_DBMOPDETPJES PRIMARY KEY (FLMOP, BASCULA, EJNRO)
                )
                """),
            ("DBLOGSINGRESO", """
                CREATE TABLE DBLOGSINGRESO (
                    ID_LOG INTEGER NOT NULL PRIMARY KEY,
                    USUARIO INTEGER NOT NULL,
                    SISTEMA INTEGER NOT NULL,
                    FECHA DATE NOT NULL,
                    HORA VARCHAR(5) NOT NULL,
                    TURNO INTEGER DEFAULT 0,
                    ACCION INTEGER NOT NULL
                )
                """),
            ("DBAUDITLOG", """
                CREATE TABLE DBAUDITLOG (
                    ID_AUDIT INTEGER NOT NULL PRIMARY KEY,
                    FECHA DATE NOT NULL,
                    HORA VARCHAR(8) NOT NULL,
                    USUARIO SMALLINT NOT NULL,
                    MODULO VARCHAR(25) NOT NULL,
                    ENTIDAD VARCHAR(30) NOT NULL,
                    CLAVE VARCHAR(30) NOT NULL,
                    ACCION VARCHAR(20) NOT NULL,
                    DETALLE VARCHAR(240)
                )
                """),
            ("NM_LCAMION", """
                CREATE TABLE NM_LCAMION (
                    DESDE SMALLINT NOT NULL,
                    HASTA SMALLINT NOT NULL,
                    MAXIMO DOUBLE PRECISION NOT NULL,
                    CONSTRAINT PK_NM_LCAMION PRIMARY KEY (DESDE, HASTA)
                )
                """),
            ("NM_TANDEMS", """
                CREATE TABLE NM_TANDEMS (
                    TANDEM SMALLINT NOT NULL PRIMARY KEY,
                    NOMBRE VARCHAR(25) NOT NULL,
                    MAXIMO DOUBLE PRECISION NOT NULL,
                    TOLERANCIA INTEGER NOT NULL
                )
                """),
            ("NM_EJES", """
                CREATE TABLE NM_EJES (
                    TANDEM SMALLINT NOT NULL,
                    EJE SMALLINT NOT NULL,
                    TIPO_EJE SMALLINT NOT NULL,
                    MAXIMO DOUBLE PRECISION NOT NULL,
                    TOLERANCIA INTEGER NOT NULL,
                    NOMEJE VARCHAR(10) NOT NULL,
                    CONSTRAINT PK_NM_EJES PRIMARY KEY (TANDEM, EJE)
                )
                """),
            ("NM_CAMIONES", """
                CREATE TABLE NM_CAMIONES (
                    TIPO SMALLINT NOT NULL PRIMARY KEY,
                    TANDEM01 SMALLINT DEFAULT 0 NOT NULL,
                    TANDEM02 SMALLINT DEFAULT 0 NOT NULL,
                    TANDEM03 SMALLINT DEFAULT 0 NOT NULL,
                    TANDEM04 SMALLINT DEFAULT 0 NOT NULL,
                    MAXIMO INTEGER
                )
                """),
            ("DEMO1", """
                CREATE TABLE DEMO1 (
                    ID_MUESTRA INTEGER NOT NULL PRIMARY KEY,
                    PESO DOUBLE PRECISION NOT NULL,
                    HORA VARCHAR(10) NOT NULL
                )
                """),
            ("EXP_STGO_SAP", """
                CREATE TABLE EXP_STGO_SAP (
                    LIN_DATOS VARCHAR(120)
                )
                """),
            ("EXP_PROV_STGO", """
                CREATE TABLE EXP_PROV_STGO (
                    LINEA VARCHAR(120)
                )
                """)
        ];

        foreach ((string tableName, string ddl) in tables)
        {
            await using var check = new FbCommand("SELECT COUNT(*) FROM RDB$RELATIONS WHERE TRIM(RDB$RELATION_NAME) = @N", conn);
            check.Parameters.AddWithValue("@N", tableName);
            int exists = Convert.ToInt32(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (exists == 0)
            {
                await ExecuteDdlAsync(conn, ddl, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task EnsureAdditionalColumnsAsync(FbConnection conn, CancellationToken ct)
    {
        (string Table, string Column, string ColumnDef)[] extraCols =
        [
            ("DBTRANSITO", "FARDOS", "INTEGER DEFAULT 0"),
            ("DBTRAN_ANUL", "FARDOS", "INTEGER DEFAULT 0"),
            ("DBPESAJES", "FARDOS", "INTEGER DEFAULT 0"),
            ("DBPESAJES", "FOLIO_ORIGEN", "INTEGER DEFAULT 0"),
            ("DBCLIENTES", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBPRODUCTOS", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBORIGEN", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBDESTINOS", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBCHOFERES", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBTRANSP", "ACTIVO", "CHAR(1) DEFAULT '1'"),
            ("DBCAMIONES", "ACTIVO", "CHAR(1) DEFAULT '1'")
        ];

        foreach ((string table, string col, string colDef) in extraCols)
        {
            await using var check = new FbCommand("SELECT COUNT(*) FROM RDB$RELATION_FIELDS WHERE TRIM(RDB$RELATION_NAME) = @T AND TRIM(RDB$FIELD_NAME) = @C", conn);
            check.Parameters.AddWithValue("@T", table);
            check.Parameters.AddWithValue("@C", col);
            int exists = Convert.ToInt32(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (exists == 0)
            {
                await ExecuteDdlAsync(conn, $"ALTER TABLE {table} ADD {col} {colDef}", ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task EnsureIndexesAsync(FbConnection conn, CancellationToken ct)
    {
        (string Name, string Table, string RequiredCol, string Ddl)[] indexes =
        [
            ("IDX_DBPESAJES_FL_DESC", "DBPESAJES", "FLPESAJE", "CREATE DESCENDING INDEX IDX_DBPESAJES_FL_DESC ON DBPESAJES (FLPESAJE)"),
            ("IDX_DBPESAJES_FECHASAL", "DBPESAJES", "FECHASAL", "CREATE INDEX IDX_DBPESAJES_FECHASAL ON DBPESAJES (FECHASAL)"),
            ("IDX_DBPESAJES_FECHAING", "DBPESAJES", "FECHAING", "CREATE INDEX IDX_DBPESAJES_FECHAING ON DBPESAJES (FECHAING)"),
            ("IDX_DBPESAJES_FORIG", "DBPESAJES", "FOLIO_ORIGEN", "CREATE INDEX IDX_DBPESAJES_FORIG ON DBPESAJES (FOLIO_ORIGEN)"),
            ("IDX_DBPESAJES_PATENTE", "DBPESAJES", "PATENTE", "CREATE INDEX IDX_DBPESAJES_PATENTE ON DBPESAJES (PATENTE)"),
            ("IDX_DBPESAJES_CLIENTE", "DBPESAJES", "CLIENTE", "CREATE INDEX IDX_DBPESAJES_CLIENTE ON DBPESAJES (CLIENTE)"),
            ("IDX_DBPESAJES_PRODUCTO", "DBPESAJES", "PRODUCTO", "CREATE INDEX IDX_DBPESAJES_PRODUCTO ON DBPESAJES (PRODUCTO)"),
            ("IDX_DBPESAJES_TRANSP", "DBPESAJES", "TRANSP", "CREATE INDEX IDX_DBPESAJES_TRANSP ON DBPESAJES (TRANSP)"),
            ("IDX_DBPESAJES_TPESAJE", "DBPESAJES", "TPESAJE", "CREATE INDEX IDX_DBPESAJES_TPESAJE ON DBPESAJES (TPESAJE)"),
            ("IDX_DBTRANSITO_PATENTE", "DBTRANSITO", "PATENTE", "CREATE INDEX IDX_DBTRANSITO_PATENTE ON DBTRANSITO (PATENTE)"),
            ("IDX_DBMOPPJES_FECHA", "DBMOPPJES", "FECHA", "CREATE INDEX IDX_DBMOPPJES_FECHA ON DBMOPPJES (FECHA)"),
            ("IDX_DBTRAN_ANUL_FI", "DBTRAN_ANUL", "FECHAING", "CREATE INDEX IDX_DBTRAN_ANUL_FI ON DBTRAN_ANUL (FECHAING)"),
            ("IDX_DBTRAN_ANUL_FA", "DBTRAN_ANUL", "FECHAANUL", "CREATE INDEX IDX_DBTRAN_ANUL_FA ON DBTRAN_ANUL (FECHAANUL)"),
            ("IDX_DBCAMIONES_TARA", "DBCAMIONES", "TARA", "CREATE INDEX IDX_DBCAMIONES_TARA ON DBCAMIONES (TARA, FTARA)"),
            ("IDX_DBLOGSINGRESO_FECHA", "DBLOGSINGRESO", "FECHA", "CREATE INDEX IDX_DBLOGSINGRESO_FECHA ON DBLOGSINGRESO (FECHA, SISTEMA)"),
            ("IDX_DBAUDITLOG_FECHA", "DBAUDITLOG", "FECHA", "CREATE INDEX IDX_DBAUDITLOG_FECHA ON DBAUDITLOG (FECHA)"),
            ("IDX_DBUSUARIOS_NOMBRE", "DBUSUARIOS", "NOMBRE", "CREATE UNIQUE INDEX IDX_DBUSUARIOS_NOMBRE ON DBUSUARIOS (NOMBRE)")
        ];

        foreach ((string name, string table, string requiredCol, string ddl) in indexes)
        {
            await using var checkCol = new FbCommand("SELECT COUNT(*) FROM RDB$RELATION_FIELDS WHERE TRIM(RDB$RELATION_NAME) = @T AND TRIM(RDB$FIELD_NAME) = @C", conn);
            checkCol.Parameters.AddWithValue("@T", table);
            checkCol.Parameters.AddWithValue("@C", requiredCol);
            if (Convert.ToInt32(await checkCol.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
            {
                continue;
            }

            await using var check = new FbCommand("SELECT COUNT(*) FROM RDB$INDICES WHERE TRIM(RDB$INDEX_NAME) = @N", conn);
            check.Parameters.AddWithValue("@N", name);
            int exists = Convert.ToInt32(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (exists == 0)
            {
                await ExecuteDdlAsync(conn, ddl, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task EnsureSeedDefaultsAsync(FbConnection conn, CancellationToken ct)
    {
        // Catálogos base requeridos si la base se crea desde cero
        await using var checkPerfil = new FbCommand("SELECT COUNT(*) FROM DBPERFILES", conn);
        if (Convert.ToInt32(await checkPerfil.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
        {
            string[] seedSqls =
            [
                "INSERT INTO DBPERFILES (PERFIL, DESCRIP) VALUES (0, 'Operacion de Pesaje')",
                "INSERT INTO DBPERFILES (PERFIL, DESCRIP) VALUES (1, 'Consulta de Datos')",
                "INSERT INTO DBPERFILES (PERFIL, DESCRIP) VALUES (2, 'Administracion')",
                "INSERT INTO DBESTPESAJEMOP (ESTADO, DESCRIP) VALUES (1, 'Dentro de Norma')",
                "INSERT INTO DBESTPESAJEMOP (ESTADO, DESCRIP) VALUES (2, 'Fuera de Norma')",
                "INSERT INTO DBSISTACCION (ACCION, DESCRIP) VALUES (1, 'Ingreso')",
                "INSERT INTO DBSISTACCION (ACCION, DESCRIP) VALUES (2, 'Salida')",
                "INSERT INTO DBSISTACCION (ACCION, DESCRIP) VALUES (3, 'Mov. Interno')",
                "INSERT INTO DBSISTEMAS (SISTEMA, DESCRIP) VALUES (1, 'GESTION')",
                "INSERT INTO DBSISTEMAS (SISTEMA, DESCRIP) VALUES (2, 'PESAJE DE CAMIONES')",
                "INSERT INTO DBTPESAJE (TPESAJE, DESCRIP) VALUES (1, 'Recepcion de carga')",
                "INSERT INTO DBTPESAJE (TPESAJE, DESCRIP) VALUES (2, 'Despacho de Carga')",
                "INSERT INTO DBTPESAJE (TPESAJE, DESCRIP) VALUES (3, 'Movimiento Interno')",
                "INSERT INTO DBFOLIOS (ID, FLPESAJE, FLPESAJEMOP, FLUSUARIO, FLGDESPACHO) VALUES (1, 1, 1, 2, 1)",
                "INSERT INTO DBHWSETUP (DEVICE, COMNUMBER, BAUDRATE, PARITY, DATABITS, STOPBITS) VALUES ('BASCULA', 1, 0, 0, 1, 0)",
                "INSERT INTO DBHWSETUP (DEVICE, COMNUMBER, BAUDRATE, PARITY, DATABITS, STOPBITS) VALUES ('PRINTER', 1, 0, 0, 1, 0)",
                "INSERT INTO DBBASCULAS (BASCULA, DESCRIP, FLPESAJEMOP, NROINST, RUT, NOMBRE, DIRECCION, USUAING, USUAMOD) VALUES (1, 'BASCULA PRINCIPAL', 1, '1', '1-9', 'EMPRESA DEMO', 'PLANTA CENTRAL', 1, 1)",
                "INSERT INTO DBCONFIG (ID, FECHAINST, NPORCTARA, NROCOPTCK, BASCENCERO, CEROBASC, DINACTIVO, CONFIMPTICKET, SISTOP, VMOPUNDER, VMOPOVER, VMOPPRESAMPLE, VMOPMINSAMPLE, VMOPLOWSAMPLES, VMOPHISAMPLES, VMOPCUTLEFT, VMOPCUTRIGHT, VLIMIT, VDELTA, VISOR_STX, VISOR_POSDATA, VISOR_LENDATA, VNRO_FILTROS, DSTDUPFACTOR, DSTDDOWNFACTOR) VALUES (1, CURRENT_DATE, 10, 1, '1', 50, '1', '1', 1, 350, 350, 800, 500, 5, 12, 30, 30, 1, 10, 2, 3, 5, 80, 1.0, 1.0)"
            ];

            await using FbTransaction tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            foreach (string sql in seedSqls)
            {
                await using var cmd = new FbCommand(sql, conn, tx);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        await EnsureTiposCargaAndMopNormsAsync(conn, ct).ConfigureAwait(false);

        // Cuenta administradora principal requerida por especificación operativa (barriagada / Cambias0)
        await EnsureBarriagadaAdminInternalAsync(conn, ct).ConfigureAwait(false);
    }

    private static async Task EnsureTiposCargaAndMopNormsAsync(FbConnection conn, CancellationToken ct)
    {
        await SeedTableIfEmptyAsync(conn, "DBTCARGA",
        [
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (1, 'PRODUCTOS AGRICOLAS Y ALIMENTICIOS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (2, 'PRODUCTOS MINEROS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (3, 'PRODUCTOS FORESTALES', 1, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (4, 'PRODUCTOS GAN., PECUARIOS, AVICOLAS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (5, 'CARGAS LIQUIDAS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (6, 'PRODUCTOS INDUSTRIALES Y CONSTRUCCION', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (7, 'OTROS PRODUCTOS Y VARIOS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (8, 'CAMIONES VACIOS', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (9, 'OTROS SIN DETERMINAR VISUALMENTE', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (10, 'BUSES', 0, 1, 1)",
            "INSERT INTO DBTCARGA (TCARGA, DESCRIP, TCNORMAL, USUAING, USUAMOD) VALUES (11, 'CONTENEDOR', 0, 1, 1)"
        ], ct).ConfigureAwait(false);

        await SeedTableIfEmptyAsync(conn, "NM_LCAMION",
        [
            "INSERT INTO NM_LCAMION (DESDE, HASTA, MAXIMO) VALUES (1, 13, 39000)",
            "INSERT INTO NM_LCAMION (DESDE, HASTA, MAXIMO) VALUES (13, 15, 42000)",
            "INSERT INTO NM_LCAMION (DESDE, HASTA, MAXIMO) VALUES (15, 90, 45000)"
        ], ct).ConfigureAwait(false);

        await SeedTableIfEmptyAsync(conn, "NM_TANDEMS",
        [
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (1, '2RD', 18000, 700)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (2, '2RD + RS', 23000, 900)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (3, '2RS', 14000, 600)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (4, '3RD', 25000, 900)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (5, '3RS', 19000, 700)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (6, 'RD', 11000, 500)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (7, 'RD + RS', 16000, 600)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (8, 'RD + RS + RD', 16000, 600)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (9, 'RS', 7000, 500)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (10, 'RS +2RD', 23000, 900)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (11, 'RS + RD', 16000, 600)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (12, 'RS + RD + RS', 16000, 600)",
            "INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (13, 'RS (>=315mm)', 8000, 500)"
        ], ct).ConfigureAwait(false);

        await SeedTableIfEmptyAsync(conn, "NM_EJES",
        [
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (1, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (1, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (2, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (2, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (2, 3, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (3, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (3, 2, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (4, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (4, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (4, 3, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (5, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (5, 2, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (5, 3, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (6, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (7, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (7, 2, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (8, 1, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (8, 2, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (8, 3, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (9, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (10, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (10, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (10, 3, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (11, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (11, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (12, 1, 1, 7000, 500, 'RS')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (12, 2, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (12, 3, 2, 11000, 500, 'RD')",
            "INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (13, 1, 3, 8000, 500, 'RS315')"
        ], ct).ConfigureAwait(false);

        await SeedTableIfEmptyAsync(conn, "NM_CAMIONES",
        [
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (200, 9, 6, 0, 0, 17000)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (300, 9, 6, 6, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (310, 9, 1, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (312, 9, 11, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (313, 9, 7, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (315, 9, 3, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (340, 3, 6, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (400, 9, 6, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (410, 9, 6, 1, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (413, 9, 6, 11, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (414, 9, 6, 7, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (420, 9, 1, 6, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (423, 9, 11, 6, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (450, 3, 1, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (453, 3, 11, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (454, 3, 7, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (470, 9, 4, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (472, 9, 10, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (474, 9, 2, 0, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (510, 9, 6, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (514, 9, 6, 6, 11, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (515, 9, 6, 6, 7, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (520, 9, 1, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (522, 9, 11, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (523, 9, 7, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (530, 9, 1, 1, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (532, 9, 11, 1, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (533, 9, 7, 1, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (534, 9, 1, 11, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (535, 9, 1, 7, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (536, 9, 11, 11, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (537, 9, 7, 11, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (538, 9, 7, 7, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (540, 3, 6, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (545, 3, 6, 9, 9, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (570, 9, 6, 4, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (573, 9, 6, 10, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (575, 9, 6, 2, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (630, 9, 1, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (632, 9, 11, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (633, 9, 7, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (635, 9, 1, 6, 11, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (636, 9, 1, 6, 7, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (637, 9, 11, 6, 11, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (638, 9, 7, 6, 11, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (639, 9, 7, 6, 7, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (650, 3, 6, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (655, 3, 6, 6, 11, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (656, 3, 6, 6, 7, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (660, 3, 1, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (663, 3, 11, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (664, 3, 7, 6, 6, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (690, 9, 1, 4, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (692, 9, 11, 4, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (693, 9, 7, 4, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (694, 9, 1, 10, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (696, 9, 1, 2, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (697, 9, 7, 10, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (699, 9, 7, 2, 0, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (770, 3, 1, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (773, 3, 11, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (774, 3, 7, 6, 1, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (776, 3, 1, 6, 7, NULL)",
            "INSERT INTO NM_CAMIONES (TIPO, TANDEM01, TANDEM02, TANDEM03, TANDEM04, MAXIMO) VALUES (777, 3, 1, 6, 7, NULL)"
        ], ct).ConfigureAwait(false);

        // Si ya existían NM_TANDEMS/NM_EJES de una migración antigua, añadir fila normativa 13 (D.S. 181/2025 RS >= 315 mm) idempotente
        await using var chk13T = new FbCommand("SELECT COUNT(*) FROM NM_TANDEMS WHERE TANDEM = 13", conn);
        if (Convert.ToInt32(await chk13T.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
        {
            await using var ins13T = new FbCommand("INSERT INTO NM_TANDEMS (TANDEM, NOMBRE, MAXIMO, TOLERANCIA) VALUES (13, 'RS (>=315mm)', 8000, 500)", conn);
            await ins13T.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var chk13E = new FbCommand("SELECT COUNT(*) FROM NM_EJES WHERE TANDEM = 13 AND EJE = 1", conn);
        if (Convert.ToInt32(await chk13E.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
        {
            await using var ins13E = new FbCommand("INSERT INTO NM_EJES (TANDEM, EJE, TIPO_EJE, MAXIMO, TOLERANCIA, NOMEJE) VALUES (13, 1, 3, 8000, 500, 'RS315')", conn);
            await ins13E.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task SeedTableIfEmptyAsync(FbConnection conn, string tableName, IReadOnlyList<string> sqlStatements, CancellationToken ct)
    {
        await using var check = new FbCommand($"SELECT COUNT(*) FROM {tableName}", conn);
        if (Convert.ToInt32(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) > 0)
        {
            return;
        }

        await using FbTransaction tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (string sql in sqlStatements)
        {
            await using var cmd = new FbCommand(sql, conn, tx);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public static async Task EnsureBarriagadaAdminAsync(DatabaseSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await using var conn = new FbConnection(settings.BuildConnectionString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await EnsureBarriagadaAdminInternalAsync(conn, ct).ConfigureAwait(false);
    }

    private static async Task EnsureBarriagadaAdminInternalAsync(FbConnection conn, CancellationToken ct)
    {
        await using var checkBar = new FbCommand("SELECT COUNT(*) FROM DBUSUARIOS WHERE UPPER(TRIM(NOMBRE)) = 'BARRIAGADA'", conn);
        if (Convert.ToInt32(await checkBar.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) > 0)
        {
            return;
        }

        DatabaseCapabilities caps = await DatabaseSessionFactory.DetectCapabilitiesAsync(conn, ct).ConfigureAwait(false);
        await using var nextIdCmd = new FbCommand("SELECT COALESCE(MAX(USUARIO), 0) + 1 FROM DBUSUARIOS", conn);
        short nextId = Convert.ToInt16(await nextIdCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);

        string pwToStore = caps.PasswordMaxLength >= 80
            ? Domain.Security.PasswordHasher.HashPassword("Cambias0")
            : DatabaseSessionFactory.FitLength("CAMBIAS0", caps.PasswordMaxLength);
        await using var cmd = new FbCommand("""
            INSERT INTO DBUSUARIOS (USUARIO, NOMBRE, CARGO, PASS_WORD, ACTIVO, MODIFICAR, AGREGAR, ELIMINAR, IMPRIMIR, CAMBIOPW, INGRESOPJ, INGRESOGT, SUPSISTEMA, PERFIL, JTURNO, USUAING, USUAMOD)
            VALUES (@U, @NOM, @CAR, @PW, '1', '1', '1', '1', '1', '1', '1', '1', '1', 2, '1', @U, @U)
            """, conn);
        cmd.Parameters.AddWithValue("@U", nextId);
        cmd.Parameters.AddWithValue("@NOM", DatabaseSessionFactory.FitLength("BARRIAGADA", caps.UsernameMaxLength));
        cmd.Parameters.AddWithValue("@CAR", DatabaseSessionFactory.FitLength("ADMIN SISTEMA", caps.UsernameMaxLength));
        cmd.Parameters.AddWithValue("@PW", pwToStore);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ExecuteDdlAsync(FbConnection conn, string ddl, CancellationToken ct)
    {
        await using var cmd = new FbCommand(ddl, conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public static async Task SynchronizeGeneratorAsync(FbConnection conn, FbTransaction tx, string generatorName, int value, CancellationToken ct = default)
    {
        // SET GENERATOR cannot be parameterized in Firebird DDL; validate identifier safely first
        if (!generatorName.All(c => char.IsAsciiLetterUpper(c) || c == '_'))
        {
            throw new ArgumentException("Nombre de generador inválido.", nameof(generatorName));
        }

        string safeSql = new StringBuilder("SET GENERATOR ").Append(generatorName).Append(" TO ").Append(Math.Max(0, value)).ToString();
        await using var cmd = new FbCommand(safeSql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
