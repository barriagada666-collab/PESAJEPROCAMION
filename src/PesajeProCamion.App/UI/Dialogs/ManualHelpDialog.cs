using System.Drawing;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Theme;

namespace PesajeProCamion.App.UI.Dialogs;

/// <summary>Manual operativo integrado y referencia de atajos para operadores y administradores.</summary>
public sealed class ManualHelpDialog : Form
{
    private sealed record HelpTopic(string Title, string Body);

    private readonly ListBox _topics = new();
    private readonly TextBox _content = new();
    private readonly ToolTip _tt = new();

    private static readonly HelpTopic[] Chapters =
    [
        new("1. Inicio Rápido y Romana", """
            OPERACIÓN NORMAL EN BÁSCULA (PESAJE COMERCIAL)
            ==============================================
            1. Seleccione la pestaña "Pesaje de Camiones" (o Menú Pesaje -> Módulo Báscula).
            2. Seleccione el Tipo de Pesaje: RECEPCIÓN DE CARGA, DESPACHO o MOVIMIENTO INTERNO.
            3. Ingrese o busque la Patente del camión (el sistema verifica si ya existe en tránsito).
            4. Complete los datos requeridos: Cliente, Producto, Transportista, Chofer, Origen, Destino,
               Guía de Despacho, Cantidad de Fardos (entero >= 0) y Observaciones.
            5. Presione "Capturar Peso" (o habilite Modo Simulación / Ingreso Manual según permisos).
               - Primer pesaje (Ingreso): registra el vehículo en Camiones en Tránsito con estado EN PROCESO.
               - Segundo pesaje (Salida): al seleccionar un camión en tránsito, calcula Bruto, Tara y Neto,
                 asigna Folio único protegido contra concurrencia y cierra el ticket.

            ATAJOS DE TECLADO EN PESAJE
            ---------------------------
            • F1 : Abrir este Manual del Sistema.
            • F2 : Cambiar a pestaña Pesaje de Camiones.
            • F3 : Cambiar a pestaña Administración de Tickets.
            • F4 : Cambiar a Centro de Informes BI y Auditoría.
            • F5 : Actualizar vista o vehículos en tránsito.
            """),
        new("2. Bruto, Tara, Neto, Fardos y Folios", """
            REGLAS DE CÁLCULO Y FORMATO
            ===========================
            • Fórmula comercial estándar: NETO = |BRUTO - TARA|.
            • El peso NETO se destaca siempre en negrita y mayor tamaño en visor, impresión, PDF y Excel.
            • El folio se presenta de manera uniforme con ceros iniciales:
              N° Folio: 000001
            • Cantidad de Fardos: acepta valores enteros >= 0 y se conserva íntegra aunque se oculte
              su visualización en tickets o grillas.

            VISIBILIDAD CONFIGURABLE DE CAMPOS DEL TICKET
            ---------------------------------------------
            En el Visor de Ticket ("Campos Visibles del Ticket"), cada checkbox (Patente, Cliente,
            Producto, Origen, Destino, Transportista, Chofer, Guía de Despacho, Fechas/Operadores,
            Estado, Fardos, Observaciones) controla únicamente la presentación visual, impresión,
            PDF y copia de texto; nunca borra datos almacenados en Firebird.
            """),
        new("3. Edición, División de Tickets y Clic Derecho", """
            ADMINISTRACIÓN DE TICKETS (CRUD Y DIVISIÓN)
            ===========================================
            Desde la pestaña "Administración de Pesajes" o mediante clic derecho sobre cualquier fila:
            • Crear Nuevo Ticket: asigna folio automático libre de colisiones (bloqueo transaccional).
            • Visualizar / Editar Contenido: permite corregir datos maestros, pesos manuales o fardos
              respetando las reglas RBAC y el registro en auditoría.
            • Dividir Ticket en 2 Folios: reparte un ticket completado en dos folios conservando
              la suma exacta de netos (Neto1 + Neto2 = Neto original) y solicitando distribución
              explícita y validada de Cantidad de Fardos (Fardos1 + Fardos2 = Fardos original).
            • Anular / Reactivar: nunca elimina físicamente tickets históricos; registra usuario y motivo.
            """),
        new("4. Control de Ejes M.O.P. (D.S. 158 / D.S. 181)", """
            NORMATIVA CHILENA DE PESAJE POR EJES
            ====================================
            • Acceda desde Menú Pesaje -> Pesaje por Ejes M.O.P.
            • El módulo carga desde la base Firebird las configuraciones oficiales de ejes, grupos tándem,
              tablas largo-peso y el soporte D.S. 181/2025 para eje delantero simple de ancho >= 315 mm
              (límite 8.000 kg cuando corresponde).
            • Permite evaluar peso medido, límite legal, tolerancia aplicable, exceso por eje/grupo
              y peso bruto total, generando boleto oficial imprimible y vinculable al pesaje comercial.
            """),
        new("5. Informes BI, Filtros y Exportaciones", """
            CENTRO DE INFORMES Y SEGMENTACIÓN DE DATOS
            ==========================================
            • Incluye 17 informes operativos y gerenciales consolidados más 3 reportes de auditoría RBAC.
            • Los indicadores KPI y gráficos aplican deduplicación anti-doble conteo sobre tickets divididos.
            • Filtros universales combinables: rango de fechas o accesos rápidos (Hoy, 7 días, Mes actual,
              Mes anterior, Año, Todo), Patente, Proveedor/Origen, Cliente, Producto, Destino,
              Transportista, Chofer, Operador, Tipo de Pesaje, Estado y N° Folio.
            • Exportación unificada (sin depender de Excel instalado):
              - PDF autoajustable (Vertical u Horizontal automático según columnas, encabezados repetidos).
              - Excel OpenXML (.xlsx) con formato numérico, totales, tabla analítica multi-hoja y ajuste de página.
              - CSV UTF-8 con neutralización contra inyección de fórmulas (=, +, -, @) y dBASE (.dbf).
            """),
        new("6. Visor Serial RS-232 y Puerto COM", """
            CONFIGURACIÓN DE BÁSCULA RS-232 Y DIAGNOSTICO WINDOWS
            ====================================================
            • Configure puerto COM, baudios, paridad, STX, posición y largo de trama en:
              Configuración -> Visor Serial RS-232 / Báscula.
            • Si el Administrador de Dispositivos (devmgmt) indica que el puerto está ocupado o en uso:
              use "Liberar Puerto COM" (desde Configuración o desde la ventana del visor) para cerrar
              limpiamente el handle serial sin cerrar la aplicación.
            • Si no hay báscula física conectada, utilice el Modo Simulación o Ingreso Manual (según rol).
            """),
        new("7. Firebird SQL Local y Remoto (UNC / TCP)", """
            CONEXIÓN LOCAL Y EN RED SIN DEPENDENCIAS
            ========================================
            • En Configuración -> Servidor Firebird y Migración puede especificar:
              - Base local (C:\\ProgramData\\PesajeProCamion\\Data\\WMDBSPC.FDB), o
              - Ruta UNC de red (ej. \\\\192.168.2.56\\bdwm\\placilla2\\WMDBSPC.GDB) resuelta a TCP 3050.
            • Utilice "Probar Conexión" antes de guardar para verificar accesibilidad y esquema ODS 9 / FB 2.5+.
            • La migración desde archivos heredados (.GDB ODS 9) se realiza de forma incremental y segura
              preservando los registros históricos intactos.
            """),
        new("8. Usuarios, Permisos RBAC y Logs", """
            SEGURIDAD Y DIAGNÓSTICO DE ERRORES
            ==================================
            • Perfiles disponibles: Administración Total, Operación de Pesaje y Solo Consulta.
            • Los permisos se validan tanto en la interfaz como en la capa de repositorios Firebird,
              protegiendo siempre al último administrador activo del sistema.
            • Todos los eventos técnicos, SQL y seriales quedan registrados con fecha, módulo, ID de
              correlación y sanitización automática de secretos en archivos diarios rotativos (.log).
            • Para revisar diagnósticos abra Ayuda -> Visor de Logs y Diagnóstico.
            """)
    ];

    public ManualHelpDialog()
    {
        Text = $"Manual del Sistema — PesajeProCamion {AppVersionInfo.Tag}";
        AppTheme.ConfigureResponsiveDialog(this, 860, 580, 680, 460, resizable: true);
        BuildUi();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tt.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BuildUi()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 52 };
        header.Paint += (_, e) => AppTheme.PaintTealGradient(e.Graphics, header.ClientRectangle);
        header.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 0, 16, 0),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = AppTheme.FontTitle,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = $"Centro de Ayuda y Manual Operativo — PesajeProCamion {AppVersionInfo.Tag}"
        });

        var split = new SplitContainer
        {
            Size = new Size(840, 460),
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            Panel1MinSize = 200,
            Panel2MinSize = 360,
            SplitterDistance = 248,
            BackColor = AppTheme.BorderSubtle
        };

        var leftHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.SurfaceCard, Padding = new Padding(10) };
        leftHost.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Text = "Temas del Manual",
            Font = AppTheme.FontBodyBold,
            ForeColor = AppTheme.NavyDark
        });
        _topics.Dock = DockStyle.Fill;
        _topics.BorderStyle = BorderStyle.FixedSingle;
        _topics.Font = AppTheme.FontBody;
        foreach (HelpTopic t in Chapters)
        {
            _topics.Items.Add(t.Title);
        }
        _topics.SelectedIndexChanged += (_, _) =>
        {
            int idx = _topics.SelectedIndex;
            if (idx >= 0 && idx < Chapters.Length)
            {
                _content.Text = Chapters[idx].Body;
            }
        };
        leftHost.Controls.Add(_topics);
        _topics.BringToFront();
        split.Panel1.Controls.Add(leftHost);

        var rightHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.BackgroundLight, Padding = new Padding(10) };
        _content.Dock = DockStyle.Fill;
        _content.Multiline = true;
        _content.ReadOnly = true;
        _content.ScrollBars = ScrollBars.Vertical;
        _content.BackColor = AppTheme.SurfaceCard;
        _content.ForeColor = AppTheme.TextPrimary;
        _content.Font = AppTheme.FontMono;
        rightHost.Controls.Add(_content);
        split.Panel2.Controls.Add(rightHost);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 50,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(12, 8, 14, 8)
        };
        var btnClose = new Button { Size = new Size(118, 34) };
        AppTheme.StylePrimaryButton(btnClose, AppIcon.Check, "Cerrar", "Cerrar manual", _tt);
        btnClose.Click += (_, _) => Close();

        var btnLogs = new Button { Size = new Size(168, 34) };
        AppTheme.StyleSecondaryButton(btnLogs, AppIcon.Logs, "Visor de Logs", "Abrir visor de logs y diagnóstico", AppTheme.AccentAmber, _tt);
        btnLogs.Click += (_, _) => { using var f = new ErrorLogViewerDialog(); f.ShowDialog(this); };

        footer.Controls.AddRange([btnClose, btnLogs]);
        Controls.AddRange([split, footer, header]);

        if (_topics.Items.Count > 0)
        {
            _topics.SelectedIndex = 0;
        }
    }
}
