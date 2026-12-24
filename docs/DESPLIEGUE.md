# Guía de Despliegue, Conexión Remota y Portabilidad

## 1. Requisitos en Equipo Cliente (Cero Dependencias)
- **Windows 10 / 11 (64 bits)**, resolución mínima `1024x700`.
- **Cero dependencias de .NET ni Excel**: tanto el instalador como la versión Portable son compilaciones **autocontenidas (.NET 10 self-contained)** con exportación nativa integrada a `.pdf`, `.xlsx`, `.dbf` y `.csv`.
- Acceso TCP al puerto `3050` del servidor **Firebird / InterBase** (local `localhost` o equipo en red LAN como `192.168.2.56`).

## 2. Despliegue por Instalador o Modo Portable
- **Instalador Windows (`PesajeProCamion_Setup_v3.0.0.exe`)**:
  ```powershell
  PesajeProCamion_Setup_v3.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  ```
  Las configuraciones personales (`appsettings.json`) se almacenan en `%LocalAppData%\PesajeProCamion\` sin requerir privilegios de administrador y se conservan entre actualizaciones.
- **Versión Portable (`PesajeProCamion_Portable_v3.0.0_win-x64.zip`)**: descomprimir y ejecutar `PesajeProCamion.App.exe` directamente desde una carpeta limpia o medio portable. Al incluir `portable.flag` junto al ejecutable, preferencias de campos de ticket, conexión BD y logs se mantienen dentro de esa misma carpeta.

## 3. Credenciales Administrativas e Inicio de Sesión
- Al inicializar una base nueva o migrar un respaldo legacy ODS 9.1, se crea la cuenta administradora inicial **`barriagada`** (para entornos heredados) y el sistema ofrece actualizar la contraseña a una clave segura mínima de 6 caracteres. Todos los usuarios creados desde **Administración -> Usuarios y Permisos RBAC...** exigen al menos 6 caracteres y se almacenan con hash PBKDF2-SHA256.

## 4. Conexión a Base de Datos Remota (Incluyendo Rutas UNC de Red)
En **Configuración -> Servidor Firebird (Local / Red) y Migración...** (o **Servidor BD** desde el Login):
1. Pegue una ruta compartida UNC de Windows, por ejemplo `\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB`, y presione **Analizar Ruta Red** / **Probar Conexión**.
2. Use **Aplicar (Sin Cerrar)** o **Guardar y Conectar**, o valide desde consola:
   ```powershell
   PesajeProCamion.App.exe --probe "\\192.168.2.56\bdwm\placilla2\WMDBSPC.GDB"
   ```
