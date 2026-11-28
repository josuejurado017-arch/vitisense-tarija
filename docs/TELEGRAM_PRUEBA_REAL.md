# Telegram local: diagnóstico y preparación real

Actualización 2026-11-28. Bot de demostración: **NovaCore314bot** (`https://t.me/NovaCore314bot`). El token anterior quedó expuesto y **no se reutilizó**. No se modificaron estados de fincas, no se desplegó ni se hizo push.

## Causa exacta observada

La API local en `localhost:5000` era una ejecución de `VitiSense.Api.dll` en .NET 8. Su endpoint de administración devolvía `modo=Disabled`, bot vacío y `telegramActivo=false`.

En `appsettings.json` y en el archivo local ignorado `appsettings.Development.json`, Mode era Disabled, Token estaba vacío y Simulado era false. No había token configurado en las variables de entorno de proceso inspeccionadas ni en el entorno de usuario/máquina. El proyecto no declaraba UserSecretsId. Tras habilitar un almacén de desarrollo, se comprobó que todavía no existe su archivo de secretos.

El worker receptor **sí estaba registrado** con AddHostedService. No intentaba conexión porque la configuración lo desactivaba. El transporte registrado era API real, no simulado. El diagnóstico anterior deducía actividad solo desde token/modo: eso no probaba credenciales ni recepción.

Se encontró además una versión local de la interfaz con el HUD y asistente como entrada principal. Se conservaron esos cambios: el diagnóstico se corrigió tanto en el panel Campo y Telegram del HUD como en el componente de Santa Ana, sin reemplazar la navegación actual.

## Corrección

- Polling en la configuración **local Development**, producción permanece Disabled por defecto.
- Almacén de secretos de desarrollo habilitado (`UserSecretsId=vitisense-tarija-local`), sin guardar tokens en el proyecto.
- Estado observado singleton: DesactivadoConfiguracion, FaltaToken, CredencialesRechazadas, ErrorConexion, Iniciando, Conectado, Simulado, ConflictoWebhook y ConflictoReceptor.
- Un token escrito no habilita el indicador verde: polling real debe completar getMe y getUpdates correctamente. Última consulta/mensaje y salud del receptor visibles; polling sin confirmación reciente deja de considerarse conectado.
- getMe valida ID, is_bot y username. La identidad esperada es `NovaCore314bot`; si el token devuelve otro bot se informa `ErrorConfiguracion`. Sin `getMe` vigente se borra el nombre usable y no se generan enlaces. El nombre devuelto por getMe, no el escrito en archivos, es el que se usa en invitaciones.
- getWebhookInfo antes de polling y durante recepción. Si existe webhook, se detiene polling y se informa. **Nunca se llama deleteWebhook/setWebhook ni se descartan mensajes pendientes.** No se publica la URL externa, que podría contener secretos.
- Exclusión por archivo bloqueado con ID público del bot entre procesos locales y advisory lock PostgreSQL; conflicto de Telegram 409 también se informa. La exclusión local se probó simulada; unicidad para un bot real en otros equipos queda por comprobar al disponer de credenciales.
- Sin logs de URLs/token ni excepciones originales de HTTP. Diagnóstico de configuración solo muestra presencia y proveedor ganador, nunca valor del token.
- Permisos de celulares, usuarios, invitaciones y revocación conservados; ninguna interacción /start registra personas ni celulares.

## Resultado real actual

| Comprobación | Resultado |
|---|---|
| Modo efectivo | Polling |
| Usuario esperado | NovaCore314bot |
| Proveedores efectivos tras arrancar con el script local | Mode y Simulado: argumentos; Token vacío: appsettings.Development.json |
| Token configurado | No |
| Transporte | API real, Simulado=false |
| Estado observado | FaltaToken |
| getMe real | **No ejecutado con el bot nuevo: no hay token configurado**. Debe devolver NovaCore314bot |
| getWebhookInfo real | **Pendiente por falta de token**; no se afirma que no exista webhook |
| Receptor real | No iniciado; no se finge conexión |
| Mensajes reales / participación humana | Ninguno; pendiente |

No se encontró un token existente que pudiera reutilizarse. No se inventó uno ni se pidió por chat.

Precedencia ASP.NET Core Development: argumentos > variables de entorno > secretos de desarrollo > appsettings.Development.json > appsettings.json. Una variable o secreto vacío también prevalece. El endpoint protegido `GET /api/campo/admin/estado` expone el proveedor ganador y presencia de cada clave sin secretos, además del usuario esperado y el usuario devuelto por getMe cuando existe. Los argumentos de `Start-TelegramLocal.ps1` fijan explícitamente Polling y Simulado=false, nunca el token.

## Introducir el token de forma segura (una sola vez)

Desde PowerShell, en la raíz del repositorio:

```powershell
.\scripts\Set-TelegramLocal.ps1
```

El script abre **un prompt oculto local**. Introducir allí **el token nuevo** de `NovaCore314bot`, nunca el anterior expuesto. No pegarlo en este chat, archivos de Git, Angular, capturas ni comandos `dotnet user-secrets set TOKEN valor` que dejen el token en argumentos/historial.

El script envía JSON por stdin a `dotnet user-secrets set`, guarda Token/BotUsername/Mode/Simulado y limpia los buffers que controla. No muestra el token. Antes de pedirlo, aborta si existe `Telegram__Token` en entorno de proceso/usuario/máquina, para que una credencial antigua no prevalezca sobre los secretos. Tampoco acepta un `Telegram__BotUsername` distinto de `NovaCore314bot`. Los secretos de desarrollo son un archivo del perfil local, **no un almacén cifrado de producción**: proteger cuenta/permisos del sistema. No ejecutar `dotnet user-secrets list` en una sesión grabada.

Después reiniciar solamente la API:

```powershell
.\scripts\Start-TelegramLocal.ps1 -Restart
```

El script comprueba que el propietario del puerto corresponde a la dll de este repositorio antes de detenerlo; no mata procesos dotnet ajenos. Arranca Development con polling real, sin semillas ni migraciones. Para una API ya detenida, omitir `-Restart`.

Abrir http://localhost:5000 → iniciar sesión como administrador/soporte → **Campo y Telegram → Actualizar**. Debe verse:
1. Iniciando (getMe).
2. Bot esperado `NovaCore314bot` y bot validado por getMe. Si difieren, aparece `ErrorConfiguracion` y no se generan enlaces.
3. Conectado y polling operativo, o causa concreta de rechazo/conexión/conflicto.
4. Token configurado y credenciales validadas son comprobaciones distintas. Simulado nunca es conexión real.

Si hay conflicto de webhook, informar al responsable de esa configuración externa. No retirarlo ni descartar updates sin decisión expresa. Si aparece ConflictoReceptor, localizar el otro servicio del mismo bot; no iniciar más instancias para forzar el acceso.

Para enlaces de la web en los celulares, configurar `Telegram:PublicWebUrl` como HTTPS accesible. No localhost ni JWT en URL. Su ausencia no impide activar y conversar con el bot mediante polling, pero sí abrir la web desde Telegram. Secreto de webhook no es necesario en modo Polling; si se elige Webhook posteriormente, exige secreto aleatorio de 32+ caracteres y publicación deliberada.

## Recorrido real con tres participantes (pendiente de intervención humana)

Usar **el mismo bot** para A, B y C, sin límite fijo de usuarios. No enviar mensajes a personas no registradas/autorizadas.

1. Administrador o soporte registra cada operario, cargo y celular internacional desde el panel privado; asigna sus parcelas de Santa Ana y tareas. No trasladar registros de otras fincas.
2. Genera una invitación por persona y se la entrega privadamente. Debe aparecer Pendiente, con vencimiento.
3. Cada persona abre su enlace `t.me/...?...`, pulsa **Iniciar** y, cuando se solicita, **Compartir mi contacto** propio. El backend valida invitación, remitente, teléfono registrado, estado activo y correspondencia UsuarioId/OperarioId/TelegramUserId/ChatId.
4. Tras activación correcta aparece el menú: Mi trabajo, Avisar un problema, Ver mi parcela y Ayuda. No se crean cuentas por /start ni se actualiza el teléfono por contacto.
5. Mi trabajo → consultar tarea → Empezar. Confirmar recepción solo marca recibido, no completa la tarea.
6. Avisar un problema → parcela/tipo/descripción → foto opcional → resumen → confirmar. Esperar **Guardado correctamente** y código de aviso; si falla una operación, no se presenta como guardada.
7. Encargado actualiza Bitácora en la web: revisar autor y parcela correctos, descripción, foto y fecha. La consulta web utiliza PostgreSQL; la persistencia y los permisos se comprobaron automáticamente en base separada.
8. Repetir para los otros dos participantes y verificar que tareas y autores no se mezclan. El encargado inicia los envíos de prueba desde el panel; cada participante confirma recepción.
9. Propuesta → autorización del encargado cuando corresponda → ejecución y materiales → verificación. Repetir una confirmación no debe repetir descuentos.

Guardar el resultado humano en un registro privado sin teléfonos ni token. Este recorrido no se declara aprobado por las pruebas simuladas.

## Pruebas ejecutadas

- Backend/Checks compilan con 0 advertencias y 0 errores. Frontend compila correctamente.
- **312 comprobaciones** correctas en PostgreSQL separado (`vitisense_validation`, puerto 5434), con transporte Telegram simulado sin sockets.
- Incluyen tres identidades, permisos, invitaciones/contactos, tarea ajena, persistencia/reinicio, inventario y fotografías; 20 comprobaciones de estados/getMe/conflictos/exclusividad e identidad `NovaCore314bot`, y 10 de errores/polling/reintentos.
- **10 comprobaciones UI** en Edge a 390×844 y 1440×900 verificaron que el panel reproduce el estado/diagnóstico del servidor y no marca verde FaltaToken.
- Ambos scripts validados por el parser PowerShell (0 errores) y ayuda del CLI confirma JSON por stdin. `Start-TelegramLocal.ps1` se ejecutó con el build actual y dejó la API en puerto 5000 con `Modo=Polling`, `Bot esperado=NovaCore314bot`, `Bot validado=` vacío, `FaltaToken` y receptor sin activar. No se ejecutó el prompt de configuración con un token real.

Repetir pruebas backend desde raíz (el clúster exclusivo de pruebas debe estar iniciado; ver GUIA_SANTA_ANA.md):

```powershell
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet8"
$env:VITISENSE_CHECK_CONNECTION = 'Host=127.0.0.1;Port=5434;Database=vitisense_validation;Username=vitisense_test'
& "$env:DOTNET_ROOT\dotnet.exe" build backend/VitiSense.Checks/VitiSense.Checks.csproj --no-restore
& "$env:DOTNET_ROOT\dotnet.exe" run --project backend/VitiSense.Checks/VitiSense.Checks.csproj --no-build
```

Diagnóstico UI, con API local iniciada y herramienta de navegador instalada como en la guía anterior:

```powershell
$env:VITISENSE_PLAYWRIGHT = "$env:LOCALAPPDATA\Temp\opencode\vitisense-browser-tools\node_modules\playwright-core"
node frontend/scripts/check-telegram-status.cjs
```

**Falta exactamente:** introducir el token nuevo autorizado localmente, reiniciar API, confirmar que getMe devuelve NovaCore314bot, consultar getWebhookInfo y getUpdates reales con un único receptor, y contar con los tres participantes. No falta implementar autorregistro ni relajar permisos; eso está expresamente prohibido.

## Actualización: silencio después de compartir contacto (28/11/2026)

Los apartados de «resultado real actual» anteriores corresponden a la preparación inicial,
no al estado posterior a la configuración privada hecha por los participantes.

- Se comprobó en la API operativa: bot `NovaCore314bot`, `Conectado`, receptor activo,
  `Simulado=false` y mensajes entrantes reales. Había rechazos de vinculación con sus
  respuestas pendientes, mientras que las solicitudes con teclado de contacto sí salían.
- Se omite `reply_markup` cuando es nulo al preparar la petición HTTP, también para
  mensajes antiguos de la cola, sin borrar ni modificar su payload persistido.
- Si hay respuestas listas, el receptor consulta getUpdates con timeout 0 en lugar de
  añadir 20 segundos entre envíos. Sigue existiendo un único receptor y un envío por segundo.
- Los rechazos nuevos distinguen contacto ajeno, celular/formato no coincidente,
  invitación no vigente, cuenta inactiva y vínculo existente. El nombre no interviene.
  La auditoría guarda el código del rechazo, no el teléfono compartido ni el token.
- Compilación sin errores/advertencias y **342 comprobaciones simuladas** aprobadas en
  PostgreSQL aislado. El transporte HTTP se comprobó con handler simulado, sin sockets.
- Con autorización expresa se reinició **solo la API local**, sin semillas ni migraciones.
  Telegram real aceptó al menos tres respuestas antes pendientes con teclado nulo.
  Se observó una vinculación activa y un rechazo nuevo `PhoneMismatch` entre los
  participantes. No se asume que correspondan al mismo chat ni se confirma recepción
  humana. El siguiente paso de cada participante es comprobar la respuesta en su bot.
- No se modificaron celulares ni se forzó la activación. No se descartaron mensajes,
  no se cambió ningún webhook, no se desplegó ni se hizo push.
