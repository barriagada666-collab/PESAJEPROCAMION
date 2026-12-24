# Arquitectura Técnica — PesajeProCamion (.NET 10)

## 1. Diagrama de Capas

```mermaid
flowchart TD
    APP["PesajeProCamion.App (WinForms .NET 10 High-DPI | Petrol Teal + Gold)"]
    DOMAIN["PesajeProCamion.Domain (Entidades, TicketCustomization, AnalyticsCalculator, RBAC, MOP, AppLogger)"]
    DATA["PesajeProCamion.Data (FirebirdSql, RemoteResolver, SplitTicket/CRUD, Migrador ODS 9.1)"]
    HW["PesajeProCamion.Hardware (Visor RS-232, Dinámico, Tickets Personalizables, PDF/XLSX/DBF)"]
    FB_LOCAL[("Firebird 2.5+ Local (.FDB UTF8 Dialecto 3)")]
    FB_REMOTE[("Firebird/InterBase Remoto en Red (ej. 192.168.2.56:3050)")]
    LEGACY[("Archivo Legacy ODS 9.1 (.GDB)")]

    APP --> DOMAIN
    APP --> DATA
    APP --> HW
    DATA --> DOMAIN
    HW --> DOMAIN
    DATA --> FB_LOCAL
    DATA --> FB_REMOTE
    DATA -. "Lectura Binaria FileShare.ReadWrite" .-> LEGACY
```

## 2. Proyectos de la Solución

| Proyecto | Responsabilidad |
| :--- | :--- |
| `PesajeProCamion.Domain` | Entidades de pesaje (`FOLIO_ORIGEN`, `PesajeMop`), catálogos con estado `Activo`, `TicketFieldVisibility`, `TicketSplitRequest`, `TicketCustomizationHelper`, `AnalyticsCalculator` (anti-doble conteo para tickets divididos y filtros universales), validadores chilenos Módulo 11 y patentes (`ChileanValidators`), `WeighingCalculator`, `PasswordHasher` (PBKDF2 acotado), RBAC (`PermissionService`) y `AppLogger` (sanitización de credenciales, IDs de correlación, deduplicación multihilo y rotación/retención). |
| `PesajeProCamion.Data` | `RemoteDatabaseResolver` para rutas UNC de red y TCP 3050, `DatabaseCapabilities`, `DatabaseSessionFactory` (con `CurrentUserProvider`, `CommandTimeout` configurable y reintentos transitorios `ReadCommitted`), `FirebirdSchemaManager` (`FOLIO_ORIGEN`, `ACTIVO`, 6 índices nuevos, siembra `DBTCARGA` y normativa `NM_*` D.S. 158/181), repositorios con autorización RBAC verificada en capa de datos (`AuthorizeActorInternalAsync`), `CatalogRepository` (ciclo activo/inactivo, bloqueo de borrado con historial, consultas O(1)), `WeighingRepository`, `MopRepository`, `SecurityRepository`, `Ods9BinaryReader` y `Ods9Migrator`. |
| `PesajeProCamion.Hardware` | Parser serial `SerialFrameParser`, `ScaleReaderService` (respaldo 3 hilos DTR/RTS, liberación PnP `DEV_BROADCAST_HANDLE`/`WM_DEVICECHANGE` para `devmgmt.msc` y reconexión automática), `ComPortDiagnostics`, `DynamicAxleProcessor`, impresión gráfica/RAW y PDF (`TicketPrinterService` incluyendo boleto gráfico M.O.P.), `PdfDocumentWriter` (Vertical/Horizontal automático) y exportación asíncrona OpenXML `.xlsx` (hasta 9 hojas analíticas) / `.dbf` / `.csv` (protección CWE-1236). |
| `PesajeProCamion.App` | `AppTheme`, `IconCatalog`, `AppVersionInfo`, `AppConfigStore`, `SplashForm`, `LoginForm`, `MainShellForm` (barra simplificada de 6 menús y 4 pestañas), `InicioWorkspaceControl`, `ManualHelpDialog`, `DatabaseConnectionForm`, `UsuariosForm`, `ErrorLogViewerDialog`, `VisorSetupForm`, `PesajeWorkspaceControl`, `PesajeMopForm`, `GestionPesajesControl`, `TicketEditorDialog`, `TicketViewerDialog`, `SplitTicketDialog`, `ReportsWorkspaceControl` (17 informes + auditoría RBAC) y catálogos CRUD con filtro e historial. |
| `PesajeProCamion.Tests` | Suite xUnit automatizada (48 pruebas): unitarias, seguridad PBKDF2/RBAC/CSV/ODS, integración Firebird/UNC/migración, funcionales CRUD/folios/división/catálogos/RBAC, auditoría UI WinForms STA (`1024x700` a `1920x1080`) y pruebas de estrés/fugas GDI. |
