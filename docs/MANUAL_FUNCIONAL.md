# Manual Funcional — PesajeProCamion v3.0.0

## 1. Arranque, Inicio de Sesión y Navegación Principal (6 Menús / 4 Pestañas)
1. Al iniciar **PesajeProCamion**, se muestra la pantalla corporativa de carga (`v3.0.0`) y luego el **Inicio de Sesión**.
2. En **Servidor BD** (desde el Login o en *Configuración -> Servidor Firebird y Migración...*) puede conectarse a una base local o remota en red (`\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB`), probar conexión y migrar archivos legacy ODS 9.1.
3. La ventana principal organiza todas las funciones en **6 menús** (**Inicio**, **Pesaje**, **Informes**, **Administración**, **Configuración**, **Ayuda**) y 4 pestañas (**Inicio**, **Pesaje de Camiones**, **Administración de Pesajes**, **Informes y Auditoría**). Use `F1` para abrir el manual integrado y `F2`–`F4` para cambiar de pestaña.

## 2. Administración de Catálogos y Usuarios RBAC
1. Desde **Administración** acceda a *Camiones, Clientes, Productos, Transportistas, Choferes, Orígenes, Destinos* (con filtro en línea, checkbox *Solo activos*, historial de uso y protección frente a borrado si tienen tickets) y *Usuarios y Permisos RBAC...*.
2. Las contraseñas nuevas requieren al menos **6 caracteres** y tanto la UI como los repositorios validan permisos granulares antes de modificar datos.

## 3. Visor de Báscula RS-232, Pesaje Comercial y Ejes M.O.P.
1. En *Configuración -> Visor Serial RS-232 / Báscula*, configure `COM1..COM16`, velocidad, paridad y trama (`STX > 0` o `STX = 0` por línea `CR/LF`). Use *Liberar Puerto COM* si necesita ceder el dispositivo a `devmgmt.msc`.
2. Ingrese **Patente**, complete catálogos activos con lupa/Tab, capture pesos (evitando duplicar vehículos ya en tránsito) y acceda a **Pesaje -> Pesaje por Ejes M.O.P.** con soporte normativo D.S. 158/1980 y **D.S. 181/2025** (`RS >= 315 mm`, `8.000 kg` eje delantero).

## 4. Visor Personalizable, Edición en Vivo, Pesos Manuales y División de Tickets
1. **Personalización por Checkboxes (`TicketViewerDialog`)**: marque/desmarque libremente cualquier campo (*Patente, Cliente, Producto, Origen, Destino, Transportista, Chofer, Guía Despacho, Cant. de Fardos, Estado, Fechas/Oper., Observaciones*). El folio se presenta siempre como **`N° Folio: xxxxxx`**, destaca **`Tipo de Pesaje`**, muestra **Bruto/Tara** en negrita y **Neto** en negrita con fuente mayor.
2. **CRUD con Pesos Manuales y División (`TicketEditorDialog`, `SplitTicketDialog`)**: ingrésese **Bruto**, **Tara**, **Neto** y **Cantidad de Fardos** manualmente o use **Dividir en 2** con reparto validado de netos (`|Bruto - Tara| == Neto`) y distribución explícita de fardos (`FOLIO_ORIGEN` protegido contra doble conteo).

## 5. Centro Analítico BI KPI, Segmentación y Reportes
1. En **Informes y Auditoría** (o directamente desde el menú **Informes**), utilice los 17 informes consolidados más los 3 reportes de auditoría RBAC, accesos rápidos de fecha, filtros universales y gráficos BI.
2. Exporte de forma asíncrona (sin bloquear la interfaz) a **PDF**, **Excel `.xlsx` (9 hojas analíticas)**, **CSV** o **DBF**.
