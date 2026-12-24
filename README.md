# PesajeProCamion

<p align="center">
  <img src="src/PesajeProCamion.App/Assets/logo_cambiaso.png" alt="Logo de la aplicación" width="110" />
</p>

[![Versión](https://img.shields.io/badge/Versi%C3%B3n-v3.0.0-8b5cf6?style=for-the-badge&logoColor=white&labelColor=4c1d95)](https://github.com/barriagada666-collab/PESAJEPROCAMION/releases) [![.NET](https://img.shields.io/badge/.NET-10.0-512bd4?style=for-the-badge&logoColor=white&logo=dotnet&labelColor=2d1b69)](https://github.com/barriagada666-collab) [![WinForms](https://img.shields.io/badge/WinForms-84cc16?style=for-the-badge&labelColor=3f6212&logo=dotnet&logoColor=white)](https://github.com/barriagada666-collab) [![Firebird](https://img.shields.io/badge/Firebird-0d9488?style=for-the-badge&labelColor=115e59&logoColor=white)](https://github.com/barriagada666-collab) [![Inno Setup](https://img.shields.io/badge/Inno%20Setup-Inno%20Setup-0891b2?style=for-the-badge&logoColor=white&labelColor=0e4f63)](https://github.com/barriagada666-collab) [![Plataformas](https://img.shields.io/badge/Plataformas-Windows-f97316?style=for-the-badge&logoColor=white&labelColor=9a3412)](https://github.com/barriagada666-collab) [![CI](https://img.shields.io/github/actions/workflow/status/barriagada666-collab/PESAJEPROCAMION/dotnet-desktop.yml?branch=main&label=CI&logo=github&style=for-the-badge&labelColor=24292f)](https://github.com/barriagada666-collab/PESAJEPROCAMION/actions/workflows/dotnet-desktop.yml)

Sistema integral de pesaje de camiones en báscula comercial, control de peso por ejes (normativa M.O.P. Chile D.S. 158 / D.S. 181), gestión administrativa CRUD de tickets/catálogos/usuarios y analítica BI en planta, desarrollado sobre **.NET 10 Zero-Dependencias**, **Firebird SQL** e instalador **Inno Setup 7** (con versión **Portable Single-File** y conexión transparente a servidores locales o remotos en red).

---

## Descripción del Proyecto

**PesajeProCamion v3.0.0** moderniza y consolida la operación de romana y gestión administrativa bajo una interfaz corporativa **Petrol Teal + Dorado** responsiva (validada desde `1024x700` hasta `4K`), con barra de navegación simplificada en **6 menús** (**Inicio**, **Pesaje**, **Informes**, **Administración**, **Configuración**, **Ayuda**) y 4 áreas de trabajo (**Inicio**, **Pesaje de Camiones**, **Administración de Pesajes**, **Informes y Auditoría**), eliminando dependencias BDE/ODS 9.1, conectándose a bases locales o compartidas en red (`\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB`) y garantizando integridad transaccional y seguridad RBAC desde la capa de datos hasta la interfaz.

### Características Principales
- **Tablero de Inicio (`InicioWorkspaceControl`) y Navegación Unificada (`MainShellForm`)**:
  - Resumen operativo en vivo del día con 5 tarjetas KPI (pesajes cerrados, tránsito activo, recepción vs despacho, ejes M.O.P. y fardos), acciones rápidas por rol, grillas con clic derecho universal y manual operativo integrado (`ManualHelpDialog`, tecla `F1`).
- **Pesaje Comercial, Control de Folios, Ejes M.O.P. y Visor Personalizable (`PesajeWorkspaceControl`, `PesajeMopForm`, `TicketViewerDialog`, `TicketEditorDialog`, `SplitTicketDialog`)**:
  - Checkboxes persistentes por campo (*Patente, Cliente, Producto, Origen, Destino, Transportista, Chofer, Guía Despacho, Cant. de Fardos, Estado, Fechas/Oper., Observaciones*) aplicados a visor, vista previa, impresión, PDF, Excel y copia de texto sin alterar los datos en Firebird.
  - Encabezado corporativo estándar **`N° Folio: xxxxxx`**, **`Tipo de Pesaje`** destacado, **Bruto/Tara** en negrita y **Neto** en negrita con fuente mayor.
  - Ingreso manual o automático de pesos, protección concurrente de folios con reintento transaccional Firebird, división atómica de tickets en 2 folios (`FOLIO_ORIGEN`, suma exacta de netos y reparto validado de fardos) y normativa M.O.P. Chile con soporte **D.S. 181/2025** (`RS >= 315 mm`, `8.000 kg` eje delantero).
- **Catálogos Maestros, Seguridad RBAC y Diagnóstico (`CatalogCrudBaseForm`, `UsuariosForm`, `SecurityRepository`)**:
  - Ciclo de vida completo con columna `ACTIVO`, buscador inline, historial de operaciones asociadas por cliente/camión/producto/origen/destino/chofer/transportista y bloqueo de borrado físico cuando hay historial.
  - Validación RBAC verificada en repositorios, contraseñas mínimas de 6 caracteres con PBKDF2-SHA256 acotado, protección del último administrador y cuenta inicial **`barriagada`**.
- **Centro Analítico BI (17 Informes + Auditoría RBAC) y Exportación Asíncrona (`ReportsWorkspaceControl`, `DataExporter`, `PdfDocumentWriter`)**:
  - KPIs con prevención de doble conteo en tickets divididos, filtros combinables con debounce (`Patente, Proveedor/Origen, Cliente, Producto, Destino, Transportista, Chofer, Operador, Folio, Tipo, Estado` + rango de fechas) y exportación **zero-dependencias** a **PDF**, libro **Excel `.xlsx` analítico (9 hojas)**, **CSV** (protegido CWE-1236) y **DBF**.
- **Conexión Firebird Remota/Local, Visor RS-232 PnP y Cero Dependencias (`RemoteDatabaseResolver`, `ScaleReaderService`, `ComPortDiagnostics`)**:
  - Resolución UNC/TCP `3050`, migrador incremental ODS 9.1, cooperación PnP con `devmgmt.msc` (`Liberar Puerto COM`) y visor de logs rotativos con sanitización de secretos y códigos de correlación.

---

## Capturas

| Pantalla de Arranque Corporativa | Inicio de Sesión y Acceso BD/Logs |
| :---: | :---: |
| ![Splash Corporativo](docs/screenshots/splash.png) | ![Inicio de Sesión](docs/screenshots/login.png) |

| Panel de Pesaje Comercial y Visor RS-232 | Administración de Pesajes (CRUD + Dividir + Clic Derecho) |
| :---: | :---: |
| ![Panel de Pesaje](docs/screenshots/pesaje_main.png) | ![Administración de Pesajes](docs/screenshots/gestion_crud.png) |

| Visor Personalizable de Ticket (Checkboxes + Edición en Vivo) | División de Ticket en 2 Folios sin Colisión |
| :---: | :---: |
| ![Visor Personalizable](docs/screenshots/ticket_viewer.png) | ![Dividir Ticket](docs/screenshots/split_ticket.png) |

| Centro Analítico BI KPI y Segmentación | Gestión Integral de Usuarios y RBAC |
| :---: | :---: |
| ![Informes BI KPI](docs/screenshots/informes_bi_kpi.png) | ![Usuarios y Permisos](docs/screenshots/usuarios_crud.png) |

| Editor / Creador Manual de Ticket (Bruto/Tara/Neto Manual) | Conexión Remota BD y Migrador |
| :---: | :---: |
| ![Editor de Ticket](docs/screenshots/ticket_editor.png) | ![Conexión BD Remota](docs/screenshots/remote_db.png) |

---

## Requisitos

### Equipos Finales (Cero Dependencias)
- **Windows 10 / Windows 11 (64 bits)**, resolución mínima recomendada `1024x700`.
- **No requiere instalar .NET Runtime ni Excel** (compilación autocontenida con motores nativos OpenXML `.xlsx` y PDF 1.4 integrados).
- Conectividad hacia servidor **Firebird / InterBase** (local `localhost:3050` o equipo remoto en red TCP `3050`).

### Desarrollo y Empaquetado
- **Windows 10 / 11 (x64)**
- **.NET 10 SDK** (`10.0.100+` Windows Desktop)
- **Firebird 2.5+** para pruebas de integración
- **Inno Setup 7** (`ISCC.exe`)

---

## Instalación

### Opción 1 — Instalador Windows (Inno Setup 7)
Descargue `PesajeProCamion_Setup_v3.0.0.exe` desde la sección **Releases** de GitHub y ejecute el asistente (actualiza versiones anteriores conservando configuración y datos):
```powershell
PesajeProCamion_Setup_v3.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

### Opción 2 — Edición Portable Zero-Dependencias
Descomprima `PesajeProCamion_Portable_v3.0.0_win-x64.zip` y ejecute `PesajeProCamion.App.exe` directamente sin instalar ni requerir privilegios administrativos. Con `portable.flag` o `appsettings.json` junto al ejecutable, la configuración y los archivos `Logs\` se conservan junto al binario.

---

## Configuración y Acceso Inicial

- **Usuario administrador predeterminado**: `barriagada` / contraseña: `Cambias0` (administración completa desde *Configuración -> Usuarios y Permisos...*).
- **Conexión BD local o remota**: En **Login** (`Servidor BD`) o en la barra superior principal (**Configurar Servidor BD...**), ingrese la ruta UNC compartida (ej.: `\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB`), presione **Probar Conexión** y guarde con **Aplicar (Sin Cerrar)** o **Guardar y Conectar**.

```powershell
# Probar conexión remota UNC por línea de comandos
PesajeProCamion.App.exe --probe "\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB"

# Migrar archivo legacy ODS 9.1 hacia base moderna Firebird UTF8
PesajeProCamion.App.exe --migrate "D:\ruta\WMDBSPC.GDB" "C:\ProgramData\PesajeProCamion\Data\WMDBSPC.FDB"
```

---

## Uso y Compilación Rápida

```powershell
# Compilar en Debug y Release (0 errores, 0 advertencias)
dotnet build PesajeProCamion.sln -c Debug -p:TreatWarningsAsErrors=true
dotnet build PesajeProCamion.sln -c Release -p:TreatWarningsAsErrors=true

# Ejecutar suite completa (Unit, Integration, Network UNC, Functional, UI, Stress)
dotnet test PesajeProCamion.sln -c Release --no-build

# Generar Instalador + Edición Portable autocontenidos
dotnet publish src\PesajeProCamion.App\PesajeProCamion.App.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" installer\PesajeProCamion.iss
dotnet publish src\PesajeProCamion.App\PesajeProCamion.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish\portable-win-x64
```

Documentación detallada en `docs/`:
- [Auditoría Integral v3.0.0](docs/AUDITORIA_INTEGRAL_v3.0.md)
- [Auditoría Legacy](docs/AUDITORIA_LEGACY.md)
- [Arquitectura Técnica](docs/ARQUITECTURA.md)
- [Manual Funcional](docs/MANUAL_FUNCIONAL.md)
- [Guía de Compilación](docs/COMPILACION.md)
- [Guía de Despliegue y Conexión Remota](docs/DESPLIEGUE.md)

---

## Ubicación de Configuración, Logs y Datos
- **Modo Instalado**: Configuración de servidor BD y preferencias visuales (`appsettings.json`) en `%LocalAppData%\PesajeProCamion\`; logs de diagnóstico en `%LocalAppData%\PesajeProCamion\Logs\` (o junto al ejecutable si la carpeta es escribible fuera de Archivos de Programa); base Firebird local por defecto en `%ProgramData%\PesajeProCamion\Data\WMDBSPC.FDB`.
- **Modo Portable**: Si existe `portable.flag` o `appsettings.json` junto a `PesajeProCamion.App.exe`, tanto `appsettings.json` como `Logs\` permanecen junto al binario sin tocar el registro del sistema.

---

## Solución de Problemas Frecuentes
- **Error de red o ruta UNC en BD remota**: Use **Configuración -> Servidor Firebird y Migración...** -> **Analizar Ruta Red** y **Probar Conexión**; verifique que el puerto TCP `3050` de Firebird esté abierto en el equipo servidor y que los logs (*Ayuda -> Visor de Logs y Diagnóstico*) no indiquen bloqueo de firewall.
- **Bases Firebird ODS 9 heredadas sin columnas recientes (`FARDOS`, `ID_LOG`, `ACTIVO`, `FOLIO_ORIGEN`)**: `DatabaseCapabilities` adapta las consultas automáticamente de forma segura sin alterar el esquema remoto.

---

## Versionado e Historial de Cambios

Versionado semántico (`MAJOR.MINOR.PATCH`). Versión actual: **`3.0.0`**.
Ver historial completo en [CHANGELOG.md](CHANGELOG.md).

## Créditos

PesajeProCamion — Plataforma industrial de pesaje vehicular, control de ejes M.O.P. y analítica BI sobre **.NET 10** y **Firebird SQL**.
