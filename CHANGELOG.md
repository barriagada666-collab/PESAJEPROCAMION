# Historial de Cambios (CHANGELOG)

## [3.0.0] - 2026-12-24
### Auditoría Integral P1–P6, Simplificación de Navegación, Reforzamiento Transaccional/RBAC y Paquetes Actualizados
- **P1 — Pesaje Comercial, Folios, División y M.O.P. Chile (`WeighingRepository`, `MopRepository`, `DatabaseSessionFactory`, `PesajeMopForm`, `TicketViewerDialog`, `TicketEditorDialog`, `SplitTicketDialog`)**:
  - Agregada columna `DBPESAJES.FOLIO_ORIGEN` y 6 índices Firebird (`FECHAING`, `FORIG`, `DBMOPPJES(FECHA)`, `DBTRAN_ANUL`, `DBCAMIONES(TARA, FTARA)`).
  - Serialización transaccional segura de folios sobre `DBFOLIOS` con reintento acotado ante conflictos transitorios `ReadCommitted` (`IsTransientLockConflict` en `ExecuteInTransactionAsync`) y guarda contra patentes duplicadas activas en tránsito.
  - Vinculación bidireccional de `DBMOPPJES.FLPESAJE` en `CompletarPesajeAsync`, registro de auditoría en `SavePesajeMopAsync`, soporte normativo D.S. 181/2025 (`RS >= 315 mm`, `8,000 kg` eje delantero en `NM_TANDEMS`) y verificación completa de ejes capturados en `PesajeMopForm`.
  - Validación consistente `|Bruto - Tara| == Neto`, limpieza de tokens de fardos en `SplitTicketAsync`, preservación de neto manual en `TicketEditorDialog`, ajuste tipográfico y layout corporativo `Graphics` para boleto M.O.P. en `TicketPrinterService` (`BeginPrint` reset), y retiro de `ModPesajeDialog` legado duplicado.
- **P2 — Centro de Informes BI, Filtros Universales y Exportación Asíncrona (`ReportsWorkspaceControl`, `AnalyticsCalculator`, `PdfDocumentWriter`, `DataExporter`)**:
  - Consolidación de **17 informes operativos** (sin redundancias) más **3 reportes de auditoría/logs** restringidos por permiso `VerAuditoria`.
  - Deduplicación anti-doble conteo para tickets divididos vía `FOLIO_ORIGEN` asegurando coherencia matemática `Bruto - Tara == Neto`, corrección de filtro por proveedor/origen y nuevos filtros/segmentaciones por `Destino`, `Chofer`, `Operador` y `Folio`, además de accesos rápidos de rango y búsqueda con debounce sin doble recálculo.
  - Exportación asíncrona no bloqueante en PDF (Vertical/Horizontal automático), Excel `.xlsx` analítico multi-hoja (9 hojas) y CSV con folio `D6` y fila de totales.
- **P3 & P4 — Ciclo de Vida de Catálogos, Migración Saneada y Seguridad RBAC (`CatalogRepository`, `CatalogCrudBaseForm`, `CatalogForms`, `SecurityRepository`, `Ods9Migrator`, `LoginForm`, `UsuariosForm`, `SetupForms`)**:
  - Migración segura `ACTIVO CHAR(1) DEFAULT '1'` en los 7 catálogos maestros (`DBCLIENTES`, `DBPRODUCTOS`, `DBORIGEN`, `DBDESTINOS`, `DBCHOFERES`, `DBTRANSP`, `DBCAMIONES`), filtros `soloActivos: true` en selectores de pesaje/edición manteniendo históricos consultables, bloqueo de borrado físico cuando existen operaciones históricas asociadas, búsqueda inline en formularios maestros e historial de uso por entidad.
  - Autorización RBAC verificada directamente en la capa de repositorios (`AuthorizeActorInternalAsync` en `WeighingRepository`, `CatalogRepository`, `MopRepository`, `SecurityRepository`), requisito mínimo de 6 caracteres en creación/cambio de contraseñas, clonación segura de configuración temporal en `VisorSetupForm`, persistencia de `VLIMIT`/`VDELTA` en `SaveConfigAsync`, migración de `DBTRAN_ANUL` en `Ods9Migrator` y saneamiento de usuarios duplicados o vacíos heredados.
- **P5 — Navegación Simplificada y Dashboard Inicio (`MainShellForm`, `InicioWorkspaceControl`, `ManualHelpDialog`)**:
  - Reorganización completa de menús en 6 grupos limpios (**Inicio**, **Pesaje**, **Informes**, **Administración**, **Configuración**, **Ayuda**) eliminando accesos duplicados, nueva pestaña **Inicio** con KPIs del día y tablas en tiempo real, y manual operativo integrado con atajos (`F1`–`F5`).
- **P6 — Dependencias, Portabilidad, Compilación y Empaquetado**:
  - Actualización de paquetes NuGet verificada sin vulnerabilidades conocidas: `FirebirdSql.Data.FirebirdClient 10.3.4`, `System.IO.Ports 11.0.1`, `Microsoft.NET.Test.Sdk 18.13.0`, `xunit.runner.visualstudio 4.0.2`.
  - Alineamiento de `AppConfigStore.IsPortableMode` y `ConfigFilePath` (`%LocalAppData%\PesajeProCamion\` en modo instalado sin requerir privilegios elevados; junto al binario con `portable.flag` en modo portable).
  - Centralización de versión (`AppVersionInfo` -> `3.0.0`), pruebas ampliadas (**48 pruebas automatizadas**), CI/CD con artefactos Setup + Portable + `.trx`, e instalador Inno Setup 7 actualizado.

## [2.5.1] - 2026-12-11
### Corregido (Visor RS-232 COM, PnP Device Manager y Esquema Legacy)
- **Cooperación PnP Windows `devmgmt.msc` y Ciclo de Vida Seguro del Visor (`ScaleReaderService`, `MainShellForm`, `Program`)**:
  - Registradas notificaciones PnP `DEV_BROADCAST_DEVICEINTERFACE` (`GUID_DEVINTERFACE_COMPORT`) y `DEV_BROADCAST_HANDLE` (`RegisterDeviceNotification`) vinculadas al manejador activo `SerialStream` en Windows. Al recibir `WM_DEVICECHANGE` (`DBT_DEVICEQUERYREMOVE` / `DBT_DEVICEREMOVEPENDING` / `DBT_DEVICEREMOVECOMPLETE`) desde el Administrador de Dispositivos (`devmgmt.msc`) o desconexión USB-Serial, la aplicación libera y cierra inmediatamente el handle serial devolviendo `TRUE` para evitar bloqueos de `"en uso / already in use / close"`, y reconecta automáticamente al re-habilitar o reconectar el dispositivo (`DBT_DEVICEARRIVAL`).
  - Reintento automático ante latencia de cierre del driver (`~180 ms`) y respaldo automático en modo 3 hilos (`DtrEnable = false, RtsEnable = false`) cuando el controlador/adaptador RS-232 deniega líneas DTR/RTS.
  - Manejo explícito de `ErrorReceived`, `IOException`, `UnauthorizedAccessException` y `ObjectDisposedException` en `OnSerialDataReceived` para liberar el puerto sin handles zombis.
  - Liberación garantizada del puerto COM en `MainShellForm.OnFormClosing`, `Application.ApplicationExit`, `AppDomain.ProcessExit` y `SystemEvents.SessionEnding`, más menú directo **Configuración -> Liberar Puerto COM (devmgmt / Otros)** y acceso por doble clic en la barra de estado.
  - Protección de segunda instancia en `Program.cs` (permite abrir ventana en Modo Consulta / Simulación sin competir ni bloquear el COM de la sesión activa) y omisión automática de apertura COM para perfiles de **Solo Consulta**.
- **Diagnóstico Avanzado y UI del Visor (`ComPortDiagnostics`, `VisorSetupForm`)**:
  - Enumeración de nombres amigables PnP en `HKLM\SYSTEM\CurrentControlSet\Enum`, detección de puertos fantasma marcados como `"en uso"` en `ComDB` de Windows, detección de procesos en conflicto (`WeighMaster.exe`, instancias previas, etc.), botón **Detectar / Diag.**, botón **Liberar COM**, campo visible `Var. Estab. (kg)` (`_numDelta`) y aplicación inmediata al guardar (`SaveAsync` con `AppTheme.SafeLoadAsync` y guarda `_isSaving`).
- **Compatibilidad `DBBASCULAS` / `DBHWSETUP` en Bases Remotas Legacy (`DatabaseCapabilities`, `CatalogRepository`, `SetupForms`)**:
  - Detectadas longitudes reales de `DBBASCULAS` (`DESCRIP VARCHAR(25)`, `NOMBRE VARCHAR(30)`, `DIRECCION VARCHAR(30)`, `NROINST`, `RUT`) y tipo `DBHWSETUP.PRINTER` (`SMALLINT` heredado) en `DatabaseCapabilities` / `SaveBasculaAsync` / `SaveHardwareSetupAsync`, eliminando el error `string right truncation` al guardar parámetros de instalación en servidores Firebird ODS 9 / Dialecto 1 (`192.168.2.56`), junto con `MaxLength` dinámico y envoltura `SafeLoadAsync` en `InstalacionForm` y `DinamicoSetupForm`.

## [2.5.0] - 2026-12-07
### Auditoría Integral, Optimización SQL y Endurecimiento de Seguridad
- **Optimización SQL Firebird (19.7x más rápido en concurrencia)**:
  - Eliminada la envoltura no-sargable `TRIM(...)` sobre claves primarias indexadas en los 6 `LEFT JOIN` de `WeighingRepository` (`QueryPesajesAsync`, `GetTransitoAsync`, `GetTransitoPorPatenteAsync`, `GetTarasCamionesReporteAsync`) y agregado índice descendente `IDX_DBPESAJES_FL_DESC` en `FirebirdSchemaManager` (`CREATE DESCENDING INDEX IDX_DBPESAJES_FL_DESC ON DBPESAJES (FLPESAJE)`).
  - La prueba de 40 consultas concurrentes sobre 2,734 registros migrados bajó de `17,527 ms` (fallo de umbral `15 s`) a **`891 ms`** en Release (`BATCH_100_MS=1,423 ms`).
  - Incorporadas consultas puntuales O(1) en `CatalogRepository` (`GetProductoAsync`, `GetOrigenAsync`, `GetDestinoAsync`, `GetTransportistaAsync`, `GetChoferAsync`) y búsqueda SQL filtrada en `GetTransitoPorPatenteAsync`, junto con aplicación consistente de `DatabaseSessionFactory.CreateCommand` (respeto de `CommandTimeout` en lectura y escritura).
- **Integridad de Datos y Concurrencia Transaccional (`WeighingRepository`)**:
  - Corregido truncamiento del código `PRODUCTO` de 10 a 12 caracteres (`FitLength(..., 12)`) en creación, ingreso en tránsito y modificación histórica/en tránsito.
  - Agregada guarda de concurrencia en `CompletarPesajeAsync` para impedir doble cierre de un mismo folio en tránsito (`InvalidOperationException`).
  - Preservada la nota legada de `Fardos` de Parte 1 (`MergeFardosNote`) en `SplitTicketAsync` cuando el servidor Firebird remoto carece de columna `FARDOS`.
- **Seguridad y Robustez**:
  - **CWE-1236 (CSV Formula Injection)**: Neutralización segura (`'`) para celdas CSV que inician con `=`, `+`, `@`, `\t`, `\r` o `-` no numérico en `DataExporter.EscapeCsv`, preservando números negativos (ej. `-150`).
  - **PBKDF2 Guard (`PasswordHasher`)**: Validación estricta de decodificación Base64 sin excepciones y cota segura de iteraciones `[1 .. 1,000,000]` contra denegación de servicio por hashes alterados.
  - **Validación binaria ODS (`Ods9BinaryReader`)**: Validación estricta de página raíz (`0x01`), tamaño de página (`1024..16384`), archivo truncado y versión ODS `[8..12]` antes de operar divisiones o migraciones.
  - **Coherencia RBAC (`PermissionService` + `MainShellForm`)**: Alinear permiso `IngresarPesaje` para administradores y corregir `_gestionTab.Enabled = canGestion` eliminando el bypass para usuarios `Consulta` sin `IngresoGestion`.
- **Rendimiento UI, Fuentes Compartidas y Prevención de Doble Envío**:
  - Fuentes estáticas compartidas en `AppTheme` (`FontHeaderCompany`, `FontNetoLabel`, `FontLcdWeight`, `FontLcdNeto`) reduciendo 20 ciclos crear/liberar de interfaz de `12,861 ms` a **`4,857 ms`** (Release) / `6,121 ms` (Debug).
  - Guardas contra doble clic (`_isSaving`) en `PesajeWorkspaceControl`, `TicketEditorDialog` y `UsuariosForm`; envoltura `AppTheme.SafeLoadAsync` en `GestionPesajesControl`; y cancelación cooperativa `_generateCts` en `ReportsWorkspaceControl`.
  - Agregadas pruebas automatizadas de regresión y seguridad (44 pruebas en total: unitarias, integración Firebird/UNC, funcionales, UI y estrés).

## [2.4.0] - 2026-11-27
### Optimizado, Endurecido y Corregido
- **Eliminación de Fugas de Memoria, GDI y Suscripciones WinForms**:
  - Agregada desuscripción garantizada en `Dispose(bool)` para `VisorSetupForm` y `PesajeMopForm` (frente al singleton `ScaleReaderService.ReadingReceived`), eliminando retención de formularios completos y handles GDI en aperturas/cierres repetidos.
  - Centralizadas fuentes compartidas (`AppTheme.FontSmall`, `FontSmallBold`, `FontBodyBoldLarge`, `FontChartTitle`, `FontInput`, `FontKpiTitle`, `FontKpiSub`, `FontKpiValue`) y singleton `SharedFormIcon` en `AppTheme`, eliminando fugas de objetos `Font`/`Icon` por refresco de grilla y eventos `Paint` (`GestionPesajesControl`, `ReportsWorkspaceControl`, `TicketViewerDialog`, `ErrorLogViewerDialog`, `CatalogCrudBaseForm`).
  - Ciclo de vida determinístico de `ContextMenuStrip` (`UniversalContextMenuService.ReplaceContextMenu`) y desuscripción segura en `ErrorLogViewerDialog.Dispose`.
- **Rendimiento de Consultas y Asignaciones (`MopRepository`, `ScaleReaderService`)**:
  - Eliminado patrón N+1 en `MopRepository.GetPesajesMopAsync`: reemplazada lectura detalle fila a fila por una sola consulta batch con `INNER JOIN` sobre `DBMOPDETPJES`.
  - Uso de `ArrayPool<byte>.Shared` en lectura serial RS-232 (`ScaleReaderService.OnSerialDataReceived`) y registro explícito CodePages `1252` en `TicketPrinterService.SendRawTextToPrinter`.
- **Sistema Centralizado de Logs, Sanitización y Manejo de Errores (`AppLogger`, `Program`, `AppTheme`)**:
  - Agregados niveles `Debug` y `Critical`, `NewCorrelationId()` (`OP-...`), sanitización automática de secretos/credenciales (`Password=`, `PWD=`, `Bearer`, `ghp_`), deduplicación de errores repetidos (`RepeatCount`), rotación por tamaño (`5 MB` por defecto) y depuración por retención (`30` días), con fallback seguro a `%TEMP%` y registro no recursivo en `LastWriteWarning`.
  - Diálogos de error amigables con código de correlación sin exposición de credenciales ni trazas sensibles; `CatalogCrudBaseForm` protegido con `AppTheme.SafeLoadAsync`.
- **Resiliencia Firebird (`DatabaseSettings`, `DatabaseSessionFactory`, `WeighingRepository`, `CatalogRepository`)**:
  - Soporte configurable de `CommandTimeout` (rango `[5..300]s`, defecto `30s`) aplicado mediante `DatabaseSessionFactory.CreateCommand` y persistido en `appsettings.json` (`AppConfigStore`).
  - Rollback transaccional seguro con `CancellationToken.None` y registro aislado sin enmascarar la excepción original.
- **Cobertura de Pruebas Automatizadas**:
  - Nuevas pruebas para rotación, retención, deduplicación, sanitización de secretos, `CommandTimeout`, benchmark analítico/exportación de `5,000` tickets y verificación de fugas GDI/heap en ciclos repetidos de UI.

## [2.3.0] - 2026-11-27
### Agregado y Estandarizado
- **Checkbox de Visibilidad para `Estado` y `Cantidad de Fardos` (`TicketViewerDialog`, `AppConfigStore`, `TicketFieldVisibility`)**:
  - Nuevas opciones **Estado** y **Cant. de Fardos** en el menú de campos configurables del ticket, persistidas automáticamente en `appsettings.json` (`MostrarEstado`, `MostrarFardos`) y aplicadas de forma consistente al cargar la aplicación en visor gráfico, vista previa, impresión, exportación PDF, Excel (`.xlsx`) y copia de texto.
  - Ocultar un campo solo afecta su presentación; nunca borra ni altera el valor almacenado en Firebird.
- **Campo Numérico `Cantidad de Fardos` en Todo el Proyecto + Migración Idempotente**:
  - Campo entero no negativo (`>= 0`) y checkbox de visualización sincronizado en Pesaje Comercial (`PesajeWorkspaceControl`), Creación/Edición Manual (`TicketEditorDialog`, `ModPesajeDialog`), Visor (`TicketViewerDialog`), Administración (`GestionPesajesControl`), Centro de Informes BI (`ReportsWorkspaceControl`) y Migrador ODS 9 (`Ods9Migrator`).
  - Migración segura e idempotente (`FirebirdSchemaManager.EnsureAdditionalColumnsAsync`: `FARDOS INTEGER DEFAULT 0` en `DBTRANSITO`, `DBTRAN_ANUL`, `DBPESAJES`), preservando todos los registros históricos y manteniendo compatibilidad total (`-206`-free) frente a servidores Firebird remotos heredados sin columna `FARDOS`.
  - En **Dividir Ticket (`SplitTicketDialog` / `WeighingRepository.SplitTicketAsync`)**, distribución proporcional explícita al Neto (`Fardos 1 + Fardos 2 = Original`) con confirmación obligatoria si el usuario ingresa una suma distinta.
- **Jerarquía Visual Corporativa para `Bruto`, `Tara`, `Neto`, `N° Folio: xxxxxx` y `Tipo de Pesaje`**:
  - Formato uniforme **`N° Folio: xxxxxx`** en negrita (preservando ceros iniciales) y **`Tipo de Pesaje: RECEPCIÓN DE CARGA` / `DESPACHO DE CARGA` / `MOVIMIENTO INTERNO`** destacado sin recortes en PDF, impresión, visor y listados.
  - **Bruto** y **Tara** en negrita; **Neto** en negrita con tamaño de fuente mayor en formularios, visor, impresión, PDF y Excel.
- **Servicio Centralizado de Menú Contextual Universal (`UniversalContextMenuService`)**:
  - Estandarizado en todas las grillas, resultados de búsqueda y formularios aplicables (`PesajeWorkspaceControl`, `GestionPesajesControl`, `ReportsWorkspaceControl` — 6 grillas + panel de gráficos, `UsuariosForm`, `PesajeMopForm`, `ErrorLogViewerDialog`, `CatalogLookupDialog`, `CatalogCrudBaseForm` y `TicketViewerDialog`), ocultando dinámicamente acciones incompatibles o no autorizadas por RBAC.
- **Exportación e Impresión Estandarizada a Página Completa (`StandardTableReport`, `PdfDocumentWriter`, `DataExporter`, `TicketPrinterService`)**:
  - Títulos, criterios de filtros, KPIs, encabezados repetidos por página (`Print_Titles` en Excel y multipágina PDF/Impresión), totales al pie, formato numérico `#,##0` / `000000` y ajuste automático a página (`fitToPage`).

## [2.2.1] - 2026-11-27
### Corregido (Compatibilidad BD Remota Legacy ODS 9 / Firebird)
- **`DBLOGSINGRESO` sin columna `ID_LOG` (error SQL `-206 Column unknown ID_LOG`)**: `DatabaseCapabilities` detecta `HasLogIngresoId`; tanto `RegistrarLogIngresoAsync` como `GetLogsIngresoAsync` omiten `ID_LOG` automáticamente en bases remotas legacy, eliminando el error al iniciar sesión e inspeccionar logs.
- **`DBTRAN_ANUL` legacy sin `FECHAANUL`/`USUAANUL`/`MOTIVO` y `GDESPACHO` entero**: `DatabaseCapabilities` detecta `HasTranAnulAuditColumns` y `TranAnulGdespachoIsInteger`; `EliminarTransitoAsync` y `GetTransitoAnuladoAsync` archivan y consultan anulaciones de tránsito de forma nativa sin errores SQL `-206`.
- **Protección contra truncamientos en campos legacy (`VARCHAR(50)` / `VARCHAR(12)` / `VARCHAR(20)` / `VARCHAR(10)`)**: `FitLength` ajusta longitudes dinámicamente en `OBSERVA1`/`OBSERVA2`, `CHOFER`, `DBUSUARIOS.NOMBRE`/`CARGO` y `EnsureBarriagadaAdminAsync`.

## [2.2.0] - 2026-11-27
### Agregado
- **Personalización y Edición en Vivo en Visor de Tickets (`TicketViewerDialog` + `TicketFieldVisibility`)**:
  - Panel derecho interactivo con **Checkboxes de visibilidad por campo** (`Patente / Acoplado`, `Cliente`, `Producto`, `Origen / Prov.`, `Destino`, `Transportista`, `Chofer`, `Guía Despacho`, `Fechas / Operador` y `Observaciones`) más botones rápidos **Marcar Todos** y **Solo Básicos**, persistidos automáticamente en `appsettings.json` (`AppConfigStore`) y aplicados de forma consistente en **Vista Previa / Impresión**, **Exportación PDF** y **Copiar Texto**.
  - Edición directa del contenido del ticket en vivo (Empresa, Tipo de Pesaje, Patente, Acoplado, Cliente, Producto, Origen, Destino, Transportista, Chofer, Guía, Bruto, Tara, Neto y Observaciones) con reflejo inmediato en pantalla y botón **Guardar Cambios en BD**.
- **Tipo de Pesaje Destacado en Encabezado Superior Derecho**:
  - Reemplaza el indicador genérico superior derecho por una insignia destacada de operación (**RECEPCIÓN DE CARGA**, **DESPACHO DE CARGA** o **MOVIMIENTO INTERNO**, reflejando también `EN PROCESO` o `ANULADO` cuando corresponde) tanto en el visor gráfico como en impresión y PDF, conservando `ESTADO` claro junto al número de folio.
- **Ingreso Manual Independiente de Bruto, Tara y Neto en CRUD de Tickets (`TicketEditorDialog`)**:
  - Campo **Neto (kg)** editable libremente junto a opción **Auto-calcular Neto (`|Bruto - Tara|`)**; al editar manualmente se conserva íntegramente `Bruto`, `Tara` y `Neto` en `DBPESAJES` (`preserveManualNeto: true`).
- **División de Ticket en 2 Folios sin Conflicto (`SplitTicketDialog` + `WeighingRepository.SplitTicketAsync`)**:
  - Asistente accesible desde la barra y clic derecho de **Administración de Pesajes**, y desde **Visor de Ticket**: divide un ticket cerrado en 2 tickets con reparto exacto de neto (ej.: Folio #1 con Neto 10 dividido en Folio #1 con Neto 6 + nuevo Folio #2 con Neto 4), presets **50%/50%**, **60%/40%**, **70%/30%**, ajuste opcional de Bruto/Tara y asignación automática del nuevo folio respetando estrictamente históricos y folios **En Proceso** (`DBTRANSITO`).

## [2.1.0] - 2026-11-27
### Agregado
- **Gestión Completa de Usuarios, Claves y Matriz RBAC (`UsuariosForm` + `SecurityRepository`)**:
  - Cuenta administradora principal **`barriagada`** (contraseña **`Cambias0`**) sembrada y normalizada automáticamente con privilegios totales en bases locales, migraciones ODS 9.1 y validación de acceso.
  - Formulario renovado con buscador en vivo, plantillas rápidas de rol (**Admin Total**, **Operador Pesaje**, **Solo Consulta**), restablecimiento de clave con toggle Mostrar/Ocultar, activación/desactivación con protección del último administrador activo, exportación Excel y menú contextual por clic derecho.
- **CRUD Completo de Tickets sin Conflictos de Folio (`TicketEditorDialog` + `WeighingRepository`)**:
  - Creación manual de tickets terminados (`DBPESAJES`) o En Proceso (`DBTRANSITO`) y modificación de registros históricos o en tránsito respetando estrictamente `DBTRANSITO`, `DBTRAN_ANUL` y `DBFOLIOS`.
- **Visor Gráfico de Tickets (`TicketViewerDialog`)**:
  - Previsualización corporativa con logotipo oficial, selector de copias, impresión directa, exportación unitaria a PDF y copia de texto.
- **Menús Contextuales por Clic Derecho (`ContextMenuStrip`)**:
  - Acciones rápidas CRUD, duplicar, completar salida, anular/reactivar, exportar PDF, copiar y actualizar en Pesaje En Tránsito, Administración de Pesajes, Usuarios, Detalle BI y Búsquedas.
- **Centro Analítico BI KPI y Segmentación (`ReportsWorkspaceControl` + `AnalyticsCalculator`)**:
  - Rango `DatePicker` con accesos rápidos (**Hoy / 7D / Mes / Todo**), segmentadores reactivos (**Patente, Proveedor/Origen, Cliente, Producto, Tipo, Estado, Búsqueda**), 5 tarjetas KPI, pestañas segmentadas, gráficos GDI+ y exportación zero-dependencias a **PDF** y libro **Excel `.xlsx` de 6 hojas**.

## [2.0.0] - 2026-11-27
### Agregado
- **Identidad Visual Corporativa Petrol Teal + Logo**, **Conexión Remota Inteligente UNC** (`\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB`), **Visor y Trazabilidad de Errores (`AppLogger` + `ErrorLogViewerDialog`)**, **Edición Portable Single-File + Instalador Inno Setup 7** y **Visor RS-232 Ampliado** (`STX=0`).
