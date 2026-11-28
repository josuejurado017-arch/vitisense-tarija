# Guía de Santa Ana

## Arranque local (PowerShell, desde la raíz del repositorio)

La conexión local está en configuración de servidor ignorada por Git. No pegar contraseñas en esta guía ni en el chat.

```powershell
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet8"
$env:Path = "$env:DOTNET_ROOT;$env:Path"
dotnet build backend/VitiSense.Api/VitiSense.Api.csproj --no-restore
Push-Location frontend
npm run build
Pop-Location
$env:ASPNETCORE_ENVIRONMENT = 'Development'
Push-Location backend/VitiSense.Api
dotnet bin/Debug/net8.0/VitiSense.Api.dll --urls http://localhost:5000 --Database:Initialize=false --Database:ApplyMigrations=false
```

Abrir http://localhost:5000; Swagger http://localhost:5000/swagger. Detener el servidor propio antes de compilar si Windows bloquea la dll.

`Database:Initialize` es false por defecto. No usar true en la base operativa: es inicialización/semilla para bases de demostración o pruebas.
Las migraciones 02 y 03 son aditivas y no cambian ninguna finca. Se aplicaron localmente, con backup previo y sin semillas.
Para aplicar explícitamente migraciones en una base existente autorizada (revisar conexión y backup primero):

```powershell
dotnet bin/Debug/net8.0/VitiSense.Api.dll --Database:Initialize=false --Database:ApplyMigrations=true --Database:MigrateOnly=true
```

No se requiere borrar la base. No hay Down destructivo automático.

## Por rol

**Administrador / enólogo**
1. Equipo y cargos → Registrar operario. Elegir cargo, registrar celular internacional y parcelas de Santa Ana. Guardar. El cargo no cambia su rol.
2. Para nuevo cargo: Agregar cargo, escribir nombre, guardar. Aparece en el selector; desactivar preserva historia.
3. Generar Vincular Telegram y entregar personalmente el enlace. La invitación se muestra para entrega, vence y se usa una vez.
4. Asignar órdenes desde el sistema completo conservado. Enviar prueba solo desde el botón del encargado.
5. Agua: registrar puntos y límites/vigencia, y lecturas manuales con método. Para humedad ESP32, indicar el ID real del nodo y su parcela. No asociar un nodo de otra parcela. Para nivel, usar sección constante solo si su geometría está documentada.
6. Calidad: declarar pesaje real con evidencia; distribuir cantidades en sublotes por destino/variedad/campaña. Crear versión de perfil, completar reglas y aprobar límites. Registrar controles e informes y evaluar. Leer el resultado, no asumir que guardar equivale a aprobar.

**Soporte**
- Puede gestionar personas, celulares, cargos, invitaciones, puntos y controles; no aprobar límites de calidad (reservado al enólogo administrador).
- Revisar diagnóstico, cola y fallos. Probar con bot exclusivo de demostración, no contactos productivos.

**Operario**
1. Mi trabajo → elegir tarea → Empezar.
2. Avisar un problema → elegir parcela y tipo → describir → foto opcional → guardar.
3. Al terminar: registrar lo que hizo y resultado, agregar cada material con cantidad/unidad, revisar resumen y confirmar. Cancelar no consume inventario.
4. Ver mi parcela → consultar agua o calidad. Sin datos/desactualizado no significa normal ni conforme.
5. Telegram: abrir invitación personal y pulsar Compartir mi contacto propio. No escribir números ni compartir contactos ajenos. El bot no registra personas.
6. Recibí el aviso solo confirma recepción. No completa la tarea ni cierra el problema. Ayuda explica cómo volver/cancelar.

## Configuración Telegram segura

Solo en variables de entorno o almacén de secretos del backend:

| Clave | Uso |
|---|---|
| Telegram__Token | Token del bot exclusivo demo; nunca en Angular, Git ni logs |
| Telegram__BotUsername | Nombre real sin @: `NovaCore314bot`; `getMe` debe devolverlo antes de generar enlaces |
| Telegram__Mode | Polling para demo local, Webhook solo si se publica deliberadamente, Disabled para apagar |
| Telegram__WebhookSecret | Al menos 32 caracteres aleatorios; cabecera X-Telegram-Bot-Api-Secret-Token |
| Telegram__PublicWebUrl | HTTPS pública accesible desde los celulares; sin JWT, no localhost |
| Telegram__Simulado | false para bot real; true únicamente en pruebas automáticas sin sockets |
| ModoDemo__Habilitado | Autoriza registros explícitamente simulados; no convierte datos en reales |

Sin token arranca con diagnóstico FaltaToken y sin enlaces del bot. Polling y webhook no funcionan simultáneamente. Si Telegram conserva un webhook, el worker se detiene y pide retirarlo expresamente antes de cambiar de modo. No registrar una URL de webhook durante la demo polling.

Fotos: `AdjuntosCampo`, contenido bytea en PostgreSQL, máximo 5 MB, JPG/PNG/PDF según firma. Descarga autenticada y autorizada por parcela, no URL pública; incluir adjuntos en backups y prever crecimiento/cifrado/retención. Telegram guarda referencia externa y un worker recupera el archivo; los estados pendiente/rechazado no se presentan como disponibles.

## Pruebas reproducibles

Es obligatorio usar base exclusiva de pruebas. La suite rechaza el nombre operativo `vitisense_db`.
En esta máquina se creó un clúster PostgreSQL desechable aislado con usuario ficticio, trust **solo en loopback**. No copiar esa autenticación a producción:

```powershell
$pg = 'C:\Program Files\PostgreSQL\19\bin'
$data = "$env:LOCALAPPDATA\Temp\opencode\vitisense-validation-pg"
# Solo la primera vez, con directorio nuevo:
& "$pg\initdb.exe" -D $data -U vitisense_test --auth=trust --encoding=UTF8 --locale=C
& "$pg\pg_ctl.exe" -D $data -l "$data.log" -o '-p 5434 -h 127.0.0.1' start
& "$pg\createdb.exe" -h 127.0.0.1 -p 5434 -U vitisense_test vitisense_validation
& "$pg\createdb.exe" -h 127.0.0.1 -p 5434 -U vitisense_test vitisense_ui_validation
```

El clúster/directorios ya existen en la sesión actual; no reinicializarlos ni eliminar directorios para repetir pruebas.

```powershell
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet8"
$env:Path = "$env:DOTNET_ROOT;$env:Path"
$env:VITISENSE_CHECK_CONNECTION = 'Host=127.0.0.1;Port=5434;Database=vitisense_validation;Username=vitisense_test'
dotnet build backend/VitiSense.Checks/VitiSense.Checks.csproj --no-restore
dotnet run --project backend/VitiSense.Checks/VitiSense.Checks.csproj --no-build
```

UI: arrancar una instancia independiente, desde `backend/VitiSense.Api`, exclusivamente sobre la base UI:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__LocalPostgresConnection = 'Host=127.0.0.1;Port=5434;Database=vitisense_ui_validation;Username=vitisense_test'
$env:ConnectionStrings__SupabaseConnection = 'YOUR_SUPABASE_PASSWORD'
$env:Telegram__Mode = 'Disabled'
# Primera inicialización de esta base UI nueva, nunca la operativa:
dotnet bin/Debug/net8.0/VitiSense.Api.dll --urls http://127.0.0.1:5001 --Database:Initialize=true
# En arranques siguientes usar --Database:Initialize=false, y migraciones explícitas si faltan.
```

En otra consola, desde raíz, con Edge instalado:

```powershell
npm install --prefix "$env:LOCALAPPDATA\Temp\opencode\vitisense-browser-tools" playwright-core --no-audit --no-fund
$env:VITISENSE_PLAYWRIGHT = "$env:LOCALAPPDATA\Temp\opencode\vitisense-browser-tools\node_modules\playwright-core"
node frontend/scripts/check-mobile.cjs
```

El script UI crea solo un operario ficticio y cargos ficticios en esa base de demostración. No apuntarlo a datos productivos. Bloquea peticiones externas del navegador. No envía Telegram.

## Demostración manual con tres personas (pendiente, no aprobada automáticamente)

1. Responsable crea un bot exclusivo de demostración y configura token en servidor, fuera del chat. Modo Polling, Simulado=false. Verificar dirección web pública accesible y Telegram sin webhook activo.
2. Administrador/soporte registra A, B y C con sus celulares reales mediante el panel privado; crea sus cuentas y asigna sus parcelas autorizadas de Santa Ana. No mover registros de otras fincas.
3. Crear tres órdenes identificables y generar tres invitaciones personales. Cada persona activa en su chat privado con su contacto propio. Comprobar estados vinculados independientes.
4. Encargado pulsa Enviar prueba para cada persona. Cada una confirma recepción. Comprobar que las órdenes siguen pendientes.
5. A consulta y empieza su tarea; B reporta fuga y foto; C registra su trabajo con dos insumos, revisa resumen y confirma.
6. Encargado revisa autores UsuarioId/OperarioId, foto, propuesta y autorización; finalizar ejecución autorizada y verificar resultado. Repetir botón no debe repetir consumo.
7. Consultar agua/calidad desde Ver mi parcela; comprobar que cada uno solo ve lo autorizado. Intentar desde la cuenta A abrir una tarea de B debe rechazarse.
8. Encargado cambia el celular de C en el panel: revocar vínculo anterior, impedir nuevas salidas por él y solicitar nueva invitación. No se considera probado por solo haber pulsado un botón: revisar cola y confirmación humana.
9. Registrar fecha, tres participantes, órdenes, consumos y resultado en un informe privado, sin publicar teléfonos ni token. Hasta completar la interacción humana, Telegram real permanece **pendiente**.
