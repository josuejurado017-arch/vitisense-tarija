# Manual Operativo y Mapa de Flujo Real — VitiSense Tarija

Documento técnico-operativo generado por inspección directa del código fuente vigente en `backend/VitiSense.Api/` y `frontend/src/app/`. Toda ruta, tabla, cálculo, botón y permiso aquí descrito corresponde exactamente a la implementación actual del sistema.

### Actualizacion: gestion de personal y parcelas

En **LABORES**, Administrador y Soporte disponen de **+ NUEVO OPERARIO**, **EDITAR / ASIGNAR**, **+ NUEVA PARCELA** y **EDITAR PARCELA**. Los operarios pueden vincularse a una finca y a una parcela opcional, con cuenta individual de correo/contrasena o sin acceso al sistema. Las cuentas de campo solo consultan su finca, parcelas permitidas, ordenes asignadas y labores propias; ya no comparten libremente el selector de las tres fincas ni el listado completo de trabajadores. La cuenta demo de Ramiro queda asignada a Santa Ana.

Las parcelas pueden subdividirse redistribuyendo hectareas sin superar la superficie de la finca. Una parcela nueva sin sensores indica **SIN TELEMETRIA**; no crea lecturas ni recomendaciones IA artificiales. Los cambios se conservan al reiniciar. Ver el README para el procedimiento completo y las pruebas automatizadas.

---

## 1. Arquitectura Real y Datos Base del Sistema

- **Despliegue monolítico:** ASP.NET Core (.NET 8) sirve tanto la API REST (`/api/*`), la documentación Swagger (`/swagger`) y el frontend Angular 22 + Three.js compilado en `backend/VitiSense.Api/public` (`WebRootPath = "public"` en `Program.cs`).
- **Base de datos PostgreSQL resiliente:** Al arrancar, `Program.cs` intenta conectar a Supabase (`SUPABASE_CONNECTION_STRING`, `SUPABASE_DB_PASSWORD` o `SupabaseConnection` en `appsettings.json`). Si no está configurada o falla, usa automáticamente PostgreSQL local (`localhost:5432`, base `vitisense_db`, creada automáticamente si no existe) y ejecuta `DbInitializer.SeedAsync()`.
- **Refresco automático en frontend:** Al iniciar sesión, `VitiStore.iniciarPolling(15000)` refresca cada 15 segundos los nodos, gateways, KPIs, log de paquetes, alertas, órdenes y tickets de la finca activa (se pausa mientras dura la animación de simulación cascada).
- **Alcance de filtrado multi-finca:**
  - **Filtrados por finca activa (`?fincaId={id}`):** `Nodos`, `Parcelas`, `Lecturas` (log de paquetes), `Alertas`, `Labores`, `Lotes`, `OrdenesTrabajo`, `Dashboard/kpis-gerenciales`, `Ia/analisis-actual`, `Ia/benchmark`, `Simulador/ejecutar-ciclo`.
  - **Globales de toda la bodega (compartidos entre fincas):** `Insumos` (almacén central), `Operarios` (plantilla de campo), `GatewaysDispositivos` y `TicketsSoporteHardware`.

### 1.1 Fincas Sembradas de Fábrica (`DbInitializer.cs`)

| Código | Finca | Ubicación | Superficie | Perfil 3D | Gateway | Cuarteles (Variedad / Umbral) | Nodos Campo (MQ-2) | Lotes Semilla |
| :--- | :--- | :--- | :---: | :--- | :---: | :--- | :--- | :--- |
| `FIN-STA-ANA` | **Finca Santa Ana** | Santa Ana, Tarija | 16.0 ha | `PoligonoQuebrada` | `GW-01` | Norte (Syrah, 6.5 ha, 35%), Central (Tannat, 5.0 ha, 38%), Perimetral Quebrada (Moscatel de Alejandría, 4.5 ha, 40%) | `V-01` a `V-12` (MQ-2 en `V-10`, `V-11`, `V-12`) | `KHL-2026-SYR01` (23.4 °Brix, ListoCosecha), `KHL-2026-TAN01` (22.1 °Brix, Maduración), `KHL-2026-MOS01` (19.6 °Brix, Envero) |
| `FIN-LA-CABANA` | **Finca La Cabaña** | Valle de la Concepción, Tarija | 11.5 ha | `ValleEnL` | `GW-02` | La Cabaña Oeste (Cabernet Sauvignon, 6.2 ha, 36%), Ribera del Río (Malbec, 5.3 ha, 38%) | `CAB-01` a `CAB-08` (MQ-2 en `CAB-06`, `CAB-07`, `CAB-08`) | `KHL-2026-CAB01` (23.8 °Brix, ListoCosecha), `KHL-2026-MAL01` (21.9 °Brix, Maduración) |
| `FIN-EL-MONTE` | **Finca El Monte** | Tolomosa, Tarija | 8.0 ha | `TerrazaRio` | `GW-03` | Terraza Alta El Monte (Sauvignon Blanc, 4.4 ha, 39%), Terraza Baja Tolomosa (Ugni Blanc, 3.6 ha, 41%) | `MNT-01` a `MNT-06` (MQ-2 en `MNT-05`, `MNT-06`) | `KHL-2026-SAU01` (21.2 °Brix, Maduración), `KHL-2026-UGN01` (19.4 °Brix, Envero) |

### 1.2 Cuentas Reales y Credenciales B2B (`AuthController.cs` + `DbInitializer.cs`)

Todas las cuentas activas utilizan hash BCrypt en `UsuariosSistema`, emiten JWT firmado HMAC-SHA256 válido por 24 horas (`authInterceptor` lo inyecta en `Authorization: Bearer`) y comparten la contraseña **`Tarija2026!`** (también disponibles con acceso rápido de 1 clic en la pantalla de login):

| Rol Exacto en Código | Correo | Nombre Visible | Matrícula JWT | Vista Inicial |
| :--- | :--- | :--- | :---: | :--- |
| `OperarioCampo` | `campo@vitisense.bo` | Ramiro Farfán (Finca Santa Ana) | Ninguna | `ORDENES` |
| `AdminEnologoBodega` | `bodega@vitisense.bo` | Ing. Marcelo Barrenechea (Bodegas Kohlberg — Finca Santa Ana) | `ENOL-TJ-402` | `ANALITICA IA` |
| `SoporteIoTVitiSense` | `soporte@vitisense.bo` | Edgar, César y Alejandro (Soporte VitiSense) | `VS-SUP-2026` | `HARDWARE / IPS` |

---

## 2. Mapa de Flujo Completo (De Inicio a Fin)

```text
[1. ENTRADA DE DATOS]
   (A) ESP32 Real (trama 12B ESP-NOW -> Gateway WiFi/Ethernet)
       - Live:     POST /api/gateway/ingesta-paquete         [AllowAnonymous]
       - Incendio: POST /api/gateway/alerta-flooding         [AllowAnonymous]
       - Offline:  POST /api/gateway/ingesta-lote-offline    [AllowAnonymous + X-Gateway-ApiKey opcional]
   (B) Simulacion Controlada (Solo SoporteIoTVitiSense)
       - Cascada:  POST /api/simulador/ejecutar-ciclo?fincaId={id}
       - Incendio: POST /api/simulador/disparar-incendio-perimetro?codigoNodo={cod}
       - SD Demo:  POST /api/gateway/ingesta-lote-offline (desde boton en HARDWARE / IPS)
   (C) Formularios Humanos (JWT + RBAC)
       - Aprobar/Rechazar IA: POST /api/ia/recomendaciones/{id}/decidir
       - Completar Orden:     POST /api/ordenes/{id}/completar
       - Registrar Labor:     POST /api/labores
       - CRUD Fincas/Insumos/Lotes/Operarios/Umbrales/Gateways/Nodos/Tickets
             |
             v
[2. PROCESAMIENTO BACKEND (.NET 8) Y MOTOR IA LOCAL]
   - Validacion determinista y reglas de alerta inmediata (MQ-2 >= 120 ppm, Hum < 25%, Bat <= 15%)
   - Deduplicacion O(1) de alertas por indice unico MensajeIdUnico
   - IaAgronomicaService (Edge local, USD 0 tokens):
       OLS (18 ventanas) + VPD (Tetens) + ETc (ET0 * Kc variedad/fenologia)
       + Lluvia (> 2.0 mm/h pospone riego) + RDI (-3.5% umbral en ListoCosecha)
       + Riesgo Fungico (Mildiu vs Lobesia) + Filtro Z-Score (|z| > 3.2 o varianza 0)
   - Acoplamiento fisico-operativo al completar orden o labor:
       Descuento exacto de Insumos.StockActual + costo en Bs. + insercion de Lecturas nuevas + cierre de alertas
             |
             v
[3. PERSISTENCIA RELACIONAL (14 TABLAS EN POSTGRESQL / SUPABASE)]
   Fincas | GatewaysDispositivos | Parcelas | Nodos | Lecturas | Alertas
   RecomendacionesIa | OrdenesTrabajo | Labores | Insumos | Operarios | Lotes
   TicketsSoporteHardware | UsuariosSistema
             |
             v
[4. RENDERIZADO REACTIVO EN PANTALLA 3D (ANGULAR SIGNALS + THREE.JS)]
   VitiStore (signals + polling 15s) -> SceneComponent (effects fuera de NgZone):
   - terrain.ts:  poligono irregular real (pointInPolygon), relieve por perfil,
                  espalderas InstancedMesh, camino, quebrada/rio/acequia, caseta bombeo, torre Gateway
   - heatmap.ts:  Custom ShaderMaterial GLSL con interpolacion IDW (p=2) recortada al poligono (u_poly)
                  en 3 capas: HUMEDAD | TEMP. SUELO | RIESGO MQ-2
   - nodes.ts:    postes ESP32 + panel solar + antena + LED + halo pulsante en suelo + enlaces Bezier RSSI
                  + animacion de pulsos TDMA en cascada + onda expansiva roja y humo ante alerta MQ-2
```

### 2.1 Flujo Paso a Paso por Tipo de Entrada

#### A. Dato desde ESP32 Real (Trama Binaria de 12 Bytes -> Gateway -> API)
1. **En el campo (ESP-NOW):** Cada nodo lee sus sensores (DS18B20 temperatura de suelo, capacitivo ADC1 humedad de suelo, ambiente, MQ-2 perimetral, pluviómetro `LluviaMm`, voltaje celda 18650) y arma una trama binaria compacta de 12 bytes little-endian (`trama.ts` muestra su representación exacta para `SoporteIoTVitiSense`: `[0] ID`, `[1..2] T.Suelo x100`, `[3..4] H.Suelo x100`, `[5..6] T.Amb x100`, `[7] H.Amb`, `[8..9] MQ-2 ppm`, `[10] (Vbat-2.5)x100`, `[11] Flags`).
2. **En el Gateway (`GW-01`, `GW-02`, `GW-03`):** Recibe las tramas agregadas por slots TDMA (`Nivel 3 -> Nivel 2 -> Nivel 1 -> Nivel 0`), las desempaqueta en JSON y las envía vía HTTP POST a uno de tres endpoints de `GatewayController.cs`:
   - **Operación normal (`POST /api/gateway/ingesta-paquete`):**
     - Actualiza en `Nodos`: `PorcentajeBateria`, `RssiDbm` y `Estado = "Activo"`.
     - Inserta cada lectura en `Lecturas` (incluyendo `LluviaMm`).
     - Evalúa 3 reglas automáticas deterministas (deduplicadas por `MensajeIdUnico`):
       - `PorcentajeBateria <= 15` -> inserta alerta `BateriaCritica`.
       - `TieneSensorHumoMq2 && GasHumoPpm >= 120.0` -> cambia `Nodo.Estado = "AlertaIncendio"` e inserta alerta `IncendioFlooding`.
       - `HumedadSueloPct > 0 && HumedadSueloPct < 25.0` -> inserta alerta `EstresHidricoSevero`.
     - Actualiza en `GatewaysDispositivos` del gateway remitente: `UltimaConexionUtc = UtcNow` y `Estado = "EnLinea"`.
   - **Alerta inmediata fuera de ciclo (`POST /api/gateway/alerta-flooding`):**
     - Busca `MensajeIdUnico` en `Alertas` (índice único, O(1)). Si ya existe, responde `200 OK` con `deduplicado: true` e ignora la ráfaga repetida.
     - Si es nueva, cambia el nodo a `Estado = "AlertaIncendio"`, guarda la `AlertaPerimetral` y registra una `LecturaTelemetria` inmediata con `FlagsEstado = 0b00001000`.
   - **Sincronización tras corte rural (`POST /api/gateway/ingesta-lote-offline`):**
     - Si el request incluye el header `X-Gateway-ApiKey`, valida que coincida con `GatewaysDispositivos.ApiKey` (si falla devuelve `401 Unauthorized`).
     - Ordena todos los paquetes por `TimestampUtc` original, descarta lecturas ya existentes por `(NodoId, FechaHoraUtc)` (`duplicadasOmitidas`), inserta las nuevas en `Lecturas`, actualiza batería/RSSI en `Nodos` y marca el gateway como `EnLinea`.

#### B. Dato desde Simulación (Solo `SoporteIoTVitiSense`)
1. **Simulación de ciclo cascada (`POST /api/simulador/ejecutar-ciclo?fincaId={id}`):**
   - Toma los nodos de campo (`NivelCascada > 0`) de la finca activa y su última lectura.
   - Genera una nueva lectura realista (variación de batería `-1` a `+1%`, RSSI según nivel `-65 - nivel*5 +/- 3`, leve secado de suelo `-0.25%` + ruido ADC, actualiza `FlagsEstado` si humedad `< 35%` o batería `< 40%`).
   - Guarda en `Nodos` y `Lecturas`.
   - En paralelo en el navegador, `store.simularCiclo()` incrementa `cascadaTick`, haciendo que `RedNodos3D.iniciarCicloCascada()` dispare sprites luminosos viajando sobre las curvas Bézier por slots TDMA (`SLOT_MS = 1150ms`, `SLOT_GAP_MS = 250ms`) desde Nivel 3 hacia Nivel 2, Nivel 1 y finalmente hasta la torre Gateway. Luego refresca telemetría e IA.
2. **Prueba de incendio perimetral (`POST /api/simulador/disparar-incendio-perimetro?codigoNodo={codigo}`):**
   - Pone el nodo en `Estado = "AlertaIncendio"`, inserta lectura crítica (`450-770 ppm` gas, `42-54 °C`, `12% HR`, `FlagsEstado = 0b00001000`) y crea alerta `IncendioFlooding` en `Alertas`.
   - En 3D, `incendioTick` dispara `RedNodos3D.dispararOndaIncendio()`: genera un anillo rojo expansivo (radio de 2m a 40m en 5 segundos) y 5 partículas ascendentes de humo rojo; el LED y halo del nodo parpadean rápido en rojo (`#dc2626`) y el shader `HeatmapOverlay` en capa `RIESGO MQ-2` pulsa en carmesí.

#### C. Ciclo Agronómico Completo: Motor IA -> Aprobación -> Orden -> Campo -> Almacén -> 3D
1. **Evaluación IA (`GET /api/ia/analisis-actual?lang={es|en}&fincaId={id}`):**
   - Lee hasta 800 lecturas recientes de los nodos de la finca, agrupa por cuartel en ventanas de 20 minutos y calcula VPD, `Kc`, `ETc`, pendiente OLS (últimas 18 ventanas), lluvia en últimas 3h (`LluviaMm > 2.0` pospone riego), proyección de humedad a 24h y 48h, riesgo fúngico/plaga (*Mildiu* vs *Lobesia botrana*) y filtro de anomalías Z-Score.
   - Si una parcela requiere agua (`dosisM3 > 0`) o supera riesgo fúngico (`>= 55%`), y no tiene ya una recomendación `Pendiente` ni una orden `IA_Aprobada` sin completar, persiste o actualiza su fila en `RecomendacionesIa`.
2. **Aprobación Human-in-the-Loop (`POST /api/ia/recomendaciones/{id}/decidir`):**
   - El Enólogo o Soporte firma con su matrícula (`ENOL-TJ-402` o `VS-SUP-2026`) y un comentario opcional.
   - Actualiza `RecomendacionesIa.EstadoAprobacion` a `Aprobada` (o `Rechazada`), guarda `UsuarioAprobadorId`, `MatriculaFirma` y `FechaDecisionUtc`.
   - Si se aprueba, crea automáticamente un registro en `OrdenesTrabajo` (`Estado = "Pendiente"`, `Origen = "IA_Aprobada"`, `FirmaAutorizacion = firma`, `RecomendacionIaId = rec.Id`), asignado al primer operario con cargo `"Regador"` y con insumo sugerido (`Fertilizante` 15 u si hay riego, o `Fitosanitario` 5 u si es control fitosanitario).
3. **Ejecución en Campo en 2 Toques (`POST /api/ordenes/{id}/completar`) o Registro Manual (`POST /api/labores`):**
   - Valida que `Insumo.StockActual >= cantidadFinal` (si no alcanza, devuelve `400 BadRequest` sin tocar nada).
   - **Descuenta** `Insumo.StockActual -= cantidadFinal` y calcula `CostoTotalBob = cantidadFinal * Insumo.CostoUnitarioBob`.
   - Inserta registro permanente en `Labores` con `UsuarioId` del usuario logueado y marca la orden como `Estado = "Completada"`, `FechaCompletadaUtc`, `UsuarioCompletadoId`.
   - **Efecto reactivo sobre sensores y alertas:**
     - Si el tipo de labor contiene `"Riego"` o `"Fertirriego"`: inserta nuevas filas en `Lecturas` para todos los nodos de ese cuartel con humedad restituida (`Max(umbral + 6.5, 45.0) + 0..2%` en órdenes; `44.5 + 0..2.5%` en labores manuales) y temperatura radicular fresca (`~18.6-20.0 °C`); además marca automáticamente `Atendida = true` en todas las alertas `EstresHidricoSevero` activas de esos nodos.
     - Si el tipo de labor contiene `"Mantenimiento"`: restaura `PorcentajeBateria` a `98%` (órdenes) o `96%` (labores manuales) en nodos `< 85%`, normaliza estado a `Activo` y atiende automáticamente alertas de `BateriaCritica`.
4. **Reflejo en el Gemelo Digital 3D:**
   - `VitiStore` recarga `ordenes`, `labores`, `insumos`, `nodos`, `kpis`, `alertas`, `analisisIa` y `benchmarkIa`.
   - `HeatmapOverlay.actualizar()` actualiza `u_nodeValues` en el shader GLSL: la mancha del cuartel recién regado pasa de rojo/ámbar (déficit) a esmeralda/cian (óptimo).
   - `RedNodos3D.actualizarEstados()` cambia el color del LED y del halo pulsante del suelo en los nodos afectados (de ámbar `< 36%` a esmeralda `>= 36%`).

---

## 3. Matriz Exacta de Permisos por Rol (UI + Backend RBAC)

El control de acceso se aplica en **dos capas independientes**: en el frontend (`AuthService` en `auth.service.ts`) para mostrar/ocultar módulos y botones, y en el backend mediante atributos `[Authorize(Roles = "...")]` (cualquier intento fuera de rol responde `HTTP 403 Forbidden`).

| Pestaña / Función | `OperarioCampo` | `AdminEnologoBodega` | `SoporteIoTVitiSense` | Verificación en Código |
| :--- | :---: | :---: | :---: | :--- |
| **Selector Multi-Finca** (cambiar de finca) | SOLO FINCA ASIGNADA | SI | SI | `GET /api/fincas` (`[Authorize]` + alcance de campo en servidor) |
| **Botón `+ FINCA`** (crear nueva finca 3D) | BLOQUEADO | SI | SI | `POST /api/fincas` / `canManageInsumos()` |
| **VISTA 3D** + Capas IDW (`HUMEDAD`, `TEMP. SUELO`, `RIESGO MQ-2`) | SI | SI | SI | Siempre visible para usuarios autenticados |
| **Tarjeta Nodo 3D: Telemetría básica** (Batería, RSSI, Hum, Temp, Lluvia) | SI | SI | SI | `GET /api/nodos` |
| **Tarjeta Nodo 3D: Trama Hex 12 Bytes** | BLOQUEADO | BLOQUEADO | SI | `auth.canViewRawHex()` (solo UI) |
| **Tarjeta Nodo 3D: `TEST ALERTA PERIMETRAL MQ-2`** | BLOQUEADO | BLOQUEADO | SI | `SimuladorController` / `canSimulate()` |
| **Tarjeta Nodo 3D: `REPORTAR FALLA`** | BLOQUEADO | SI | SI | `POST /api/soporte/tickets` / `canReportSupport()` |
| **Tarjeta Parcela 3D: `EDITAR UMBRAL`** | BLOQUEADO | SI | SI | `PUT /api/parcelas/{id}/umbral` / `canManageInsumos()` |
| **Pestaña `ORDENES`**: Ver y ejecutar en 2 toques | SI | SI | SI | `POST /api/ordenes/{id}/completar` |
| **Pestaña `ORDENES`**: `+ ASIGNAR NUEVA ORDEN` | BLOQUEADO | SI | SI | `POST /api/ordenes` / `canAssignOrders()` |
| **Pestaña `RED ESP-NOW`**: Acceso general | BLOQUEADO | SI | SI | `!auth.isOperario()` |
| **Pestaña `RED ESP-NOW`**: Simular cascada / Prueba incendio | BLOQUEADO | BLOQUEADO | SI | `SimuladorController` / `canSimulate()` |
| **Pestaña `RED ESP-NOW`**: Salud de Gateways (sin IPs) + Reportar Falla | BLOQUEADO | SI (IPs ocultas) | Ver en `HARDWARE / IPS` | `GatewaysController` enmascara IP y ApiKey |
| **Pestaña `RED ESP-NOW`**: Atender alertas (`ATENDER`) | BLOQUEADO | SI | SI | `PUT /api/dashboard/alertas/{id}/atender` |
| **Pestaña `ANALITICA IA`**: Ver predicción, benchmark, ética y aprobar/rechazar | BLOQUEADO | SI | SI | `POST /api/ia/recomendaciones/{id}/decidir` |
| **Pestaña `LABORES`**: Ver tarjetas riego, registrar labor, ver bitácora | SI (sin costos Bs.) | SI (con costos Bs.) | SI (con costos Bs.) | Backend devuelve `CostoTotalBob = 0` a `OperarioCampo` |
| **Pestaña `LABORES`**: `+ NUEVO OPERARIO` y `EDITAR UMBRAL` | BLOQUEADO | SI | SI | `POST /api/operarios`, `PUT /api/parcelas/{id}/umbral` |
| **Pestaña `INVENTARIO`**: Ver stock, `+ REGISTRAR INSUMO`, `+ REPONER` | BLOQUEADO | SI | SI | `!auth.isOperario()` / `InsumosController` |
| **Pestaña `LOTES BRIX`**: Ver, `+ NUEVO LOTE`, `ACTUALIZAR BRIX`, `ELIMINAR` | BLOQUEADO | SI | SI | `!auth.isOperario()` / `LotesController` |
| **Pestaña `HARDWARE / IPS`**: Gateways, IPs, ApiKeys, Buffer SD, CRUD Nodos | BLOQUEADO | BLOQUEADO | SI | `GatewaysController`, `NodosController`, `canAccessInfra()` |
| **Pestaña `HARDWARE / IPS`**: Subtab `TICKETS DE SOPORTE` y `MARCAR COMO RESUELTO` | BLOQUEADO | BLOQUEADO | SI | `PUT /api/soporte/tickets/{id}/resolver` |
| **Pestaña `IMPACTO / ROI`**: Calculadora ROI, BOM y modelo adopción | BLOQUEADO | SI | SI | `auth.canViewCosts()` |

---

## 4. Inventario Exacto de Pestañas, Botones y Formularios

### 4.1 Barra Superior, Selector de Fincas y VISTA 3D

- **Fuentes de datos:** `GET /api/fincas` (`Fincas`), `GET /api/dashboard/kpis-gerenciales?fincaId={id}` (`Nodos`, `Parcelas`, `Insumos`, `Lotes`, `Alertas`, `Labores`, `Lecturas`), `GET /api/nodos?fincaId={id}` (`Nodos` + última `LecturaTelemetria`), `GET /api/parcelas?fincaId={id}` (`Parcelas`).
- **Información mostrada:**
  - Estado de red (`RED ESP-NOW EN LINEA` o `N ALERTA(S) ACTIVA(S)`).
  - **Selector Multi-Finca (`<select class="estate-select">`):** lista todas las fincas con su superficie (`Finca Santa Ana (16 ha)`, `Finca La Cabaña (11.5 ha)`, `Finca El Monte (8 ha)`). Al cambiar de opción dispara `store.seleccionarFinca(id)`: recarga los datos filtrados de la nueva finca y reconstruye en Three.js el terreno poligonal, relieve, espalderas, camino, cauce de agua, caseta de bombeo, torre Gateway, malla de calor IDW y sensores ESP-NOW, animando la cámara hacia el centroide.
  - **KPI Ribbon (escritorio):** `GATEWAY` (dinámico según finca: `GW-01`, `GW-02` o `GW-03`), `NODOS` (`activos/total`), `BATERIA` (promedio %, alerta ámbar si `< 45%`), `HUM. SUELO` (promedio %) y `STOCK CRITICO` (oculto para `OperarioCampo`).
  - **Controles de sesión e idioma:** Selector `ES` / `EN` (cambia diccionario `I18nService` y llama `store.refrescarIa()` con `?lang=en|es`), nombre de usuario, rol, matrícula profesional y botón `SALIR` (borra `localStorage` y vuelve al Login 3D con cámara en autorrotación).
- **Botones y acciones exactas:**
  - `+ FINCA` (`AdminEnologoBodega`, `SoporteIoTVitiSense`): abre modal **Registrar Nueva Finca / Viñedo** (`Nombre`, `Ubicación en Tarija`, `Superficie ha`, `Variedad principal`, `Perfil poligonal 3D`: `PoligonoQuebrada` | `ValleEnL` | `TerrazaRio`). El botón `CREAR Y RENDERIZAR EN 3D` llama `POST /api/fincas`: crea 1 finca en `Fincas`, 2 cuarteles en `Parcelas`, 1 gateway físico en `GatewaysDispositivos`, 1 nodo Gateway nivel 0 + 4 nodos ESP-NOW iniciales (2 con MQ-2) en `Nodos`, 32 lecturas iniciales (8 por nodo) en `Lecturas` y 1 lote en `Lotes`; luego cambia automáticamente la escena 3D a la nueva finca.
  - `VISTA 3D` (todos los roles): cierra cualquier panel modal abierto (`store.vista.set(null)`), deselecciona nodo/parcela y centra la cámara sobre la finca activa según su perfil topográfico.
  - Selector de capas IDW (`HUMEDAD`, `TEMP. SUELO`, `RIESGO MQ-2`): cambia el uniform `u_layerType` del shader `HeatmapOverlay` y actualiza la leyenda inferior izquierda (`20% déficit -> 55% óptimo`, `12 °C -> 32 °C`, `Seguro -> Alerta MQ-2`).
  - **Clic sobre un nodo en el canvas 3D:** enfoca la cámara (distancia 32m), enciende el anillo blanco de selección y abre la **Tarjeta de Telemetría del Nodo** mostrando nivel cascada, código, estado, badge `MQ-2 PERIMETRO` (si aplica), `SLEEP Xm`, batería % y voltaje V, RSSI dBm y nodo padre, humedad capacitiva %, temperatura radicular DS18B20 °C y precipitación/lluvia en `mm/h` (`CONDICION SECA` o `LLUVIA ACTIVA DETECTADA` si `> 2 mm/h`).
    - Solo `SoporteIoTVitiSense`: muestra además la **Trama Binaria ESP-NOW (12 bytes HEX)** y, si tiene MQ-2, el botón `TEST ALERTA PERIMETRAL MQ-2` (`POST /api/simulador/disparar-incendio-perimetro?codigoNodo={codigo}`).
    - `AdminEnologoBodega` y `SoporteIoTVitiSense`: ven `REPORTAR FALLA / SOLICITAR SOPORTE VITISENSE`, que abre el modal preseleccionando ese nodo.
  - **Clic sobre un cuartel en el canvas 3D:** enfoca la cámara (distancia 72m) y abre la **Tarjeta de Parcela** mostrando nombre, variedad, superficie y umbral mínimo %. `AdminEnologoBodega` y `SoporteIoTVitiSense` ven el botón `EDITAR UMBRAL` -> guarda vía `PUT /api/parcelas/{id}/umbral` y recalcula KPIs e IA.

---

### 4.2 Pestaña `ORDENES` (Visible para los 3 roles)

- **Endpoint / Tablas:** `GET /api/ordenes?fincaId={id}` (`OrdenesTrabajo`, `Parcelas`, `Operarios`, `Insumos`, `UsuariosSistema`). Muestra contador de pendientes en la pestaña.
- **Información mostrada:**
  - Sección **PENDIENTES**: tarjetas ordenadas por prioridad (`Urgente` -> `Alta` -> `Normal`) y fecha, con código (`OT-KHL-2026-101`, etc.), prioridad, origen (`IA APROBADA` o `MANUAL`), firma de autorización (`ENOL-TJ-402`), tipo de labor, parcela, instrucciones, horas estimadas, agua estimada (`m3`) e insumo sugerido con cantidad.
  - Sección **COMPLETADAS**: tabla con código, parcela, tipo de labor, firma y responsable que completó.
- **Botones y efectos exactos:**
  - `+ ASIGNAR NUEVA ORDEN` (`AdminEnologoBodega`, `SoporteIoTVitiSense`): abre formulario inline (Parcela, Operario asignado, Tipo de labor, Prioridad, Instrucciones, Horas estimadas, Insumo opcional, Cantidad). `EMITIR ORDEN` ejecuta `POST /api/ordenes` -> inserta fila en `OrdenesTrabajo` (`Origen = "Manual"`, `Estado = "Pendiente"`, firma tomada de la matrícula JWT).
  - **Flujo 2 Toques (todos los roles):**
    - **Toque 1 — `EJECUTAR EN CAMPO`:** despliega caja de confirmación precargada con horas estimadas, cantidad sugerida de insumo y campo opcional de observación.
    - **Toque 2 — `CONFIRMAR Y DESCONTAR STOCK`:** ejecuta `POST /api/ordenes/{id}/completar` -> descuenta `Insumos.StockActual`, calcula costo en Bs., registra labor inmutable en `Labores`, cambia orden a `Completada`, inyecta nuevas `Lecturas` de humedad (si es Riego/Fertirriego) o recarga batería a 98% (si es Mantenimiento), atiende alertas relacionadas y refresca la vista 3D e IA.

---

### 4.3 Pestaña `RED ESP-NOW` (Bloqueada para `OperarioCampo`; visible para `AdminEnologoBodega` y `SoporteIoTVitiSense`)

- **Endpoints / Tablas:** `GET /api/nodos?fincaId={id}`, `GET /api/dashboard/alertas-recientes?soloActivas=true&fincaId={id}`, `GET /api/gateway/log-paquetes?limite=40&fincaId={id}`, `GET /api/gateways`, `GET /api/soporte/tickets`.
- **Información mostrada:**
  - **Árbol topológico por niveles (`NIVEL 0` a `NIVEL 3/4`):** chips clicables de cada nodo con código, batería % (rojo si `< 40%`), RSSI dBm y etiqueta `MQ-2`. Al hacer clic selecciona el nodo en la escena 3D y abre su tarjeta flotante.
  - **Alertas Perimetrales Activas:** tipo de alerta, nodo, `MensajeIdUnico` (prueba de deduplicación) y valor detectado.
  - **Log de Tramas del Gateway:** últimas 12 lecturas de la finca activa (hora, nodo, nivel, hum. suelo, temp. suelo, MQ-2 ppm, voltaje V).
  - **Sección exclusiva `AdminEnologoBodega`:** aviso de protección de IPs/API Keys + tarjetas **Salud de Gateways** (código, ubicación, estado `EnLinea`/`OfflineBuffer`/`Desconectado`, sin exponer IPs ni claves).
  - **Solicitudes de Soporte Técnico VitiSense** (`AdminEnologoBodega` y `SoporteIoTVitiSense`): tabla con código de ticket, dispositivo, tipo de falla, estado (`Abierto`/`Resuelto`) y descripción/nota de resolución.
- **Botones y efectos exactos:**
  - `SIMULAR CICLO CASCADA (SLOTS 1-4)` (solo `SoporteIoTVitiSense`): llama `POST /api/simulador/ejecutar-ciclo?fincaId={id}`, inserta nuevas lecturas para todos los nodos de la finca activa y dispara animación de pulsos TDMA en 3D.
  - `PRUEBA ALERTA INCENDIO (MQ-2 EN V-10)` (solo `SoporteIoTVitiSense`): llama `POST /api/simulador/disparar-incendio-perimetro?codigoNodo=V-10`, genera alerta `IncendioFlooding`, lectura crítica y onda expansiva roja en 3D. *(Nota práctica: este botón apunta al código fijo `V-10` de Finca Santa Ana; para probar incendio en `Finca La Cabaña` o `Finca El Monte`, hacer clic en un nodo perimetral MQ-2 en 3D como `CAB-08` o `MNT-05` y usar el botón de su tarjeta flotante).*
  - `ATENDER` (`AdminEnologoBodega`, `SoporteIoTVitiSense`): llama `PUT /api/dashboard/alertas/{id}/atender` -> marca `Alertas.Atendida = true`, guarda `UsuarioAtencionId` y `FechaAtencionUtc`, y si el nodo estaba en `AlertaIncendio` lo normaliza a `Activo`.
  - `+ REPORTAR FALLA` (`AdminEnologoBodega` en Salud de Gateways y tabla de tickets): abre modal B2B Support Bridge -> `POST /api/soporte/tickets` -> inserta ticket `Abierto` en `TicketsSoporteHardware`.

---

### 4.4 Pestaña `ANALITICA IA` (Bloqueada para `OperarioCampo`; visible para `AdminEnologoBodega` y `SoporteIoTVitiSense`)

- **Endpoints / Tablas:** `GET /api/ia/analisis-actual?lang={es|en}&fincaId={id}`, `GET /api/ia/benchmark?lang={es|en}&fincaId={id}`, `POST /api/ia/recomendaciones/{id}/decidir` (`Parcelas`, `Nodos`, `Lecturas`, `Lotes`, `RecomendacionesIa`, `OrdenesTrabajo`).
- **Botón de cabecera:** `RECALCULAR MODELO` -> re-ejecuta `GET /api/ia/analisis-actual` y `GET /api/ia/benchmark` en vivo.
- **Cinta superior:** muestra badge `EJECUCION EDGE LOCAL · COSTO TOKENS USD 0.00` y nombre del modelo `VitiSense-Predict-v2.2`.
- **Subtab 1 — `PREDICCION 24H/48H Y APROBACION`:**
  - Tarjetas por cuartel de la finca activa: variedad, fenología, °Brix, hectáreas, badge `LLUVIA X mm/h` (cuando hay lluvia), nivel de riesgo (`CRITICO`/`ALTO`/`MODERADO`/`BAJO`), humedad actual, proyección `24h / 48h`, `ETc` diaria, riesgo fúngico %, dosis recomendada (`m3` y horas, `0 m3 (Optimo)` o `0 m3 (Pospuesto por lluvia)`), confianza %, plaga objetivo, explicación numérica de factores (`VPD`, `ETc`, `Kc`) y chequeo `Z-Score`.
  - **Controles Human-in-the-Loop** (cuando existe `recomendacionId` en estado `Pendiente`): campo de nota agronómica opcional, pill con `FIRMA ACTIVA` (`ENOL-TJ-402` o `VS-SUP-2026`), botón `APROBAR Y EMITIR ORDEN` (`aprobar: true` -> actualiza `RecomendacionesIa` y crea `OrdenTrabajo` en `ORDENES`) y botón `RECHAZAR` (`aprobar: false` -> registra rechazo auditado sin emitir orden). Si ya hay orden IA activa en campo, muestra badge `ORDEN IA EMITIDA EN CAMPO` (anti-duplicación).
  - **Tabla `AUDITORIA HUMAN-IN-THE-LOOP`** (registro inmutable): últimas 10 decisiones tomadas (fecha/hora, parcela, dosis, decisión, responsable, rol, matrícula, observación).
- **Subtab 2 — `BENCHMARK VS. SIN IA`:**
  - 4 tarjetas KPI calculadas en vivo sobre series reales de PostgreSQL: `CASOS REALES EVALUADOS`, `REDUCCION FALSOS POSITIVOS`, `AHORRO DE AGUA ESTIMADO` (`m3` y `%`), `AHORRO OPERATIVO` (`Bs.`).
  - Tabla comparativa **Método Tradicional (Umbral Estático)** vs **Modelo VitiSense IA (Multivariable + Fenología RDI)** (falsos positivos, anticipación `0 h` vs `48 h`, agua proyectada y precisión).
  - Tabla **Evaluación por Parcela**: compara humedad observada, umbral fijo vs umbral IA RDI, decisión sin IA vs con IA y evidencia de mejora.
- **Subtab 3 — `ARQUITECTURA Y ETICA`:**
  - Tabla **Qué módulos usan IA y cuáles son deterministas** (3 con IA: Predicción 48h, Riesgo Fúngico, Z-Score; 3 deterministas: Contabilidad Almacén ACID, ESP-NOW/MQ-2, RBAC/Bitácoras).
  - Tarjetas **Lista de verificación ética (Criterio E)**: Datos Transparentes, Privacidad y Seguridad, Mitigación de Sesgos/Errores y Supervisión Humana.

---

### 4.5 Pestaña `LABORES` (Visible para los 3 roles; finanzas y administración bloqueadas para `OperarioCampo`)

- **Endpoints / Tablas:** `GET /api/labores?fincaId={id}`, `POST /api/labores`, `GET /api/parcelas?fincaId={id}`, `PUT /api/parcelas/{id}/umbral`, `GET /api/operarios`, `POST /api/operarios`, `GET /api/insumos`.
- **Información mostrada:**
  - Contador `PERSONAL ACTIVO EN FINCA` (`Operarios.length`).
  - **Resumen Financiero** (oculto para `OperarioCampo`): `GASTO ACUMULADO LABORES` (Bs. de la finca activa), `VALORIZACION ALMACEN` (Bs. global) y `LABORES AUDITADAS`.
  - **Tarjetas de Riego por Cuartel:** humedad actual promedio (calculada en `VitiStore.humedadParcelas` desde nodos de la parcela), umbral mínimo, déficit %, recomendación (`RIEGO REQUERIDO` con `m3` y horas estimadas, o `ESTADO HIDRICO SALUDABLE`).
  - **Formulario rápido de Labor** (todos los roles): Parcela, Operario, Tipo de labor (`Riego por Goteo`, `Fertirriego`, `Control Fitosanitario`, `Mantenimiento Nodos`), Horas, Insumo opcional (muestra stock disponible), Cantidad y vista previa `COSTO EST.` (oculta para `OperarioCampo`).
  - **Bitácora Inmutable de Labores:** últimas 14 labores de la finca activa (fecha/hora, parcela, operario, tipo, insumo usado, columna `COSTO` solo para Admin/Soporte, y columna `AUDITORIA` con usuario y rol). No existe botón de eliminar ni endpoint `DELETE` en backend.
- **Botones y efectos exactos:**
  - `+ NUEVO OPERARIO` (`AdminEnologoBodega`, `SoporteIoTVitiSense`): abre modal (Nombre completo, CI único, Cargo) -> `POST /api/operarios` -> inserta en `Operarios`.
  - `EDITAR UMBRAL` -> `GUARDAR UMBRAL` (`AdminEnologoBodega`, `SoporteIoTVitiSense`, en cada tarjeta de cuartel): ejecuta `PUT /api/parcelas/{id}/umbral` (clamp `10..90%`) -> actualiza `Parcelas.UmbralHumedadMinPct` y recalcula KPIs e IA.
  - `REGISTRAR LABOR` (todos los roles): ejecuta `POST /api/labores` -> descuenta `Insumos.StockActual`, inserta `LaborCampo`, inyecta lecturas nuevas si es Riego/Fertirriego o restaura batería a 96% si es Mantenimiento, y atiende alertas hídricas/batería automáticamente.

---

### 4.6 Pestaña `INVENTARIO` (Bloqueada para `OperarioCampo`; visible para `AdminEnologoBodega` y `SoporteIoTVitiSense`)

- **Endpoints / Tablas:** `GET /api/insumos`, `POST /api/insumos`, `PATCH /api/insumos/{id}/reponer` (`Insumos`, almacén global compartido).
- **Información mostrada:**
  - 4 tarjetas KPI: `TOTAL INSUMOS`, `STOCK CRITICO` (donde `StockActual <= StockMinimo`), `VALORIZACION ALMACEN` (Bs.) y `GASTO ACUMULADO LABORES` (Bs.).
  - Grilla de tarjetas por insumo: categoría (`Fertilizante`, `Fitosanitario`, `RepuestoRiego`, `Combustible`), badge `STOCK CRITICO` en rojo si aplica, stock actual, stock mínimo, costo unitario en Bs. y barra visual de nivel de stock.
- **Botones y efectos exactos:**
  - `+ REGISTRAR INSUMO`: abre modal (Nombre, Categoría, Unidad, Stock inicial, Stock mínimo, Costo Bs.) -> `POST /api/insumos` (con auto-recuperación de secuencia PostgreSQL si hubiese desincronización) -> agrega registro en `Insumos` y refresca KPIs.
  - `+ REPONER` (en cada tarjeta de insumo): despliega formulario inline precargado con una cantidad sugerida (para llevar stock crítico al doble del mínimo) y el costo unitario actual en Bs. Al pulsar `CONFIRMAR` ejecuta `PATCH /api/insumos/{id}/reponer` -> **suma** `cantidadAgregada` a `Insumos.StockActual`, actualiza `CostoUnitarioBob` si se modificó, quita el estado `STOCK CRITICO` si superó el mínimo y recalcula en vivo el KPI `STOCK CRITICO` y `VALORIZACION ALMACEN`.

---

### 4.7 Pestaña `LOTES BRIX` (Bloqueada para `OperarioCampo`; visible para `AdminEnologoBodega` y `SoporteIoTVitiSense`)

- **Endpoints / Tablas:** `GET /api/lotes?fincaId={id}`, `POST /api/lotes`, `PUT /api/lotes/{id}`, `DELETE /api/lotes/{id}` (`Lotes`, `Parcelas`).
- **Información mostrada:**
  - Tarjetas de lotes de vendimia de la finca activa: código (`KHL-2026-SYR01`, etc.), badge fenológico (`Envero`, `Maduración`, `ListoCosecha` en esmeralda), cuartel, variedad de uva, indicador grande de **Grados Brix** (`23.4 BRIX`), rendimiento estimado en Kg y etiqueta automática (`Optimo para Reserva` si `>= 23 °Brix`, o `Acumulando azucares`).
- **Botones y efectos exactos:**
  - `+ NUEVO LOTE`: abre modal (Código único, Cuartel productivo de la finca activa, Grados Brix `0..40`, Rendimiento Kg, Estado fenológico) -> `POST /api/lotes` -> inserta en `Lotes` y recalcula KPI `GradosBrixPromedio` y modelo IA (la fenología afecta `Kc` y RDI).
  - `ACTUALIZAR BRIX` (en cada tarjeta): abre el mismo modal precargado con los datos del lote -> `PUT /api/lotes/{id}` -> actualiza °Brix, rendimiento y fenología en `Lotes`, y dispara `store.refrescarIa()` (por ejemplo, cambiar a `ListoCosecha` activa inmediatamente el Riego Deficitario Controlado RDI en `ANALITICA IA`).
  - `ELIMINAR` (en cada tarjeta): ejecuta `DELETE /api/lotes/{id}` directamente (sin confirmación secundaria) y refresca lotes, KPIs e IA.

---

### 4.8 Pestaña `HARDWARE / IPS` (Exclusiva de `SoporteIoTVitiSense`)

Bloqueada completamente en UI (`canAccessInfra()`) y en backend (`[Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]`) para `OperarioCampo` y `AdminEnologoBodega`. Muestra un contador de tickets abiertos en el botón de navegación.

#### Subtab 1: `GATEWAYS E IPS`
- **Endpoints / Tablas:** `GET/POST/PUT /api/gateways`, `POST /api/gateways/{id}/probar-conexion`, `POST /api/gateways/{id}/rotar-apikey`, `POST /api/gateway/ingesta-lote-offline` (`GatewaysDispositivos`).
- **Información mostrada:** Tarjetas de `GW-01`, `GW-02`, `GW-03` con ubicación física, estado (`EnLinea`, `OfflineBuffer`, `Desconectado`), IP local + puerto HTTP, modo (`PushDesdeGateway` o `PollingHaciaIp`), intervalo de sincronización (min), última conexión UTC, `X-GATEWAY-APIKEY` completa y notas técnicas.
- **Botones y efectos exactos:**
  - `+ AGREGAR GATEWAY`: abre formulario inline -> `POST /api/gateways` (autogenera ApiKey aleatoria `VS-{COD}-{HEX}`).
  - `EDITAR`: abre el formulario precargado -> `PUT /api/gateways/{id}` (actualiza IP, puerto, modo, intervalo, estado y notas).
  - `PROBAR / CODIGO ESP32`: llama `POST /api/gateways/{id}/probar-conexion` -> en modo `PollingHaciaIp` intenta HTTP GET real a `http://{IP}:{Puerto}/status` con timeout 1.2s; en ambos modos devuelve diagnóstico y muestra un **snippet C++ listo para copiar al firmware ESP32** con URLs reales, `VITISENSE_API_KEY` y payload JSON con `lluviaMm`.
  - `ROTAR API KEY`: llama `POST /api/gateways/{id}/rotar-apikey` -> genera y persiste nueva clave criptográfica con `RandomNumberGenerator`.
  - `SIMULAR SYNC BUFFER SD OFFLINE`: construye 3 paquetes históricos (-75, -50 y -25 min) para los primeros 4 nodos de la finca activa y llama `POST /api/gateway/ingesta-lote-offline` -> inserta 12 lecturas históricas ordenadas cronológicamente y reporta cuántas fueron ingestadas y cuántas duplicadas omitidas (si se pulsa dos veces seguidas con las mismas marcas, deduplica).

#### Subtab 2: `CRUD NODOS ESP32`
- **Endpoints / Tablas:** `GET /api/nodos?fincaId={id}`, `POST /api/nodos`, `PUT /api/nodos/{id}`, `DELETE /api/nodos/{id}` (`Nodos`, `Lecturas`).
- **Información mostrada:** Tabla con código, nivel cascada, nodo padre, posición 3D `(X, Z)`, sensor MQ-2 (`SI`/`NO`), batería % y estado operativo.
- **Botones y efectos exactos:**
  - `+ REGISTRAR NODO ESP32`: abre formulario inline (Código, Nivel 1-4, Nodo padre, Estado, Coords 3D `X`/`Z`, Deep Sleep min, checkbox MQ-2) -> `POST /api/nodos` (asigna automáticamente `fincaId` de la finca activa, inserta el nodo en `Nodos` y siembra 1 lectura inicial en `Lecturas` para que aparezca de inmediato en la malla 3D y heatmap).
  - `EDITAR`: precarga el formulario -> `PUT /api/nodos/{id}` -> actualiza topología, coordenadas 3D o estado operativo (`Activo`, `DeepSleep`, `EnMantenimiento`, `Reemplazado`, `PerdidaSincronia`).
  - `ELIMINAR` (solo nodos con `NivelCascada > 0`): llama `DELETE /api/nodos/{id}` -> reasigna hijos al padre superior y elimina el nodo (protege los Gateways Nivel 0).

#### Subtab 3: `TICKETS DE SOPORTE`
- **Endpoints / Tablas:** `GET /api/soporte/tickets`, `POST /api/soporte/tickets`, `PUT /api/soporte/tickets/{id}/resolver` (`TicketsSoporteHardware`, `Nodos`).
- **Información mostrada:** Bandeja de tickets reportados por la bodega (ej. `SUP-2026-001` en `V-12` Abierto y `SUP-2026-000` en `GW-02` Resuelto) con código, dispositivo, estado, tipo de falla, fecha/hora, descripción, reportado por y resolución.
- **Botones y efectos exactos:**
  - `+ REPORTAR FALLA`: abre modal para crear ticket manualmente (`POST /api/soporte/tickets`).
  - `MARCAR COMO RESUELTO` (junto al input de nota técnica en tickets `Abierto`): llama `PUT /api/soporte/tickets/{id}/resolver` -> cambia estado a `Resuelto`, guarda `ResueltoPor`, `NotasResolucion` y `FechaResolucionUtc`; además, si el dispositivo era un nodo en estado `EnMantenimiento` o `PerdidaSincronia`, lo normaliza a `Activo` y sube su batería a `98%` si estaba `< 60%`.

---

### 4.9 Pestaña `IMPACTO / ROI` (Bloqueada para `OperarioCampo`; visible para `AdminEnologoBodega` y `SoporteIoTVitiSense`)

- **Fuente de datos:** Cálculo interactivo en tiempo real en `HudComponent.roiCalculado` (`hud.component.ts`, sin llamadas HTTP adicionales).
- **Información y control exacto:**
  - **Slider de superficie (`5` a `60 ha`, paso `0.5`, inicial `16.0 ha`):** recalcula al instante:
    - Nodos estimados: `max(4, round(ha * 0.85))` + 1 Gateway.
    - Inversión Hardware: `(nodos * USD 26) + USD 38` (y conversión en Bs. a `6.96`).
    - Ahorro anual de agua: `ha * 640 m3/año` (~24% sobre 2,650 m3/ha·año).
    - Ahorro operativo anual: `(aguaAhorrada * 2.85 Bs/m3) + (ha * 420 Bs fitosanitarios)`.
    - Retorno de inversión (ROI en meses): `(inversionHardwareBob / ahorroAnualTotalBob) * 12`.
    - Valor del cultivo protegido: `ha * USD 14,500`.
  - **Tabla BOM Hardware + Cloud/Edge:** desglose de costos unitarios (Nodo ESP32 USD 26, MQ-2 +USD 4, Gateway GW-01 USD 38, Servidor + IA Edge Local USD 0-25/mes).
  - **Modelo de Adopción:** comparativa bodega familiar (1-2 personas) vs bodega mediana/industrial (roles separados).

---

## 5. Guión Práctico de Prueba y Defensa (3 Minutos Exactos)

### Pre-chequeo de 10 segundos antes de presentar
1. Verificar que el backend esté corriendo con la compilación actualizada (si ya había un `VitiSense.Api` abierto antes de compilar multi-finca, detenerlo y volver a iniciar):
   ```powershell
   dotnet run --project backend\VitiSense.Api --urls "http://localhost:5000"
   ```
2. Abrir `http://localhost:5000` en el navegador (el fondo 3D aparece girando automáticamente detrás del login).

---

### Minuto 0:00 – 0:40 | Login Enólogo + Cambio de Finca en 3D + Capas Térmicas
1. En la pantalla de login, clic en la tarjeta rápida **`ADMIN / ENOLOGO BODEGA`** (`Ing. Marcelo Barrenechea · ENOL-TJ-402`).
   - *Qué ocurre:* Se autentica con JWT, carga **Finca Santa Ana (16 ha)** y abre la pestaña `ANALITICA IA`.
2. Clic en **`VISTA 3D`** (en la barra superior) para despejar el panel y ver el gemelo digital completo.
3. En el **selector de fincas** (arriba a la izquierda), cambiar de `Finca Santa Ana (16 ha)` a **`Finca La Cabaña (11.5 ha)`**, y luego a **`Finca El Monte (8 ha)`**.
   - *Qué señalar al jurado:* Cambia el polígono irregular real (`PoligonoQuebrada` -> `ValleEnL` con río -> `TerrazaRio` escalonada), cambian el Gateway (`GW-01` -> `GW-02` -> `GW-03`), los nodos (`V-01..12` -> `CAB-01..08` -> `MNT-01..06`), las hileras recortadas con `pointInPolygon` y el heatmap GLSL.
4. Volver en el selector a **`Finca Santa Ana (16 ha)`**. Hacer clic en los botones de capa **`HUMEDAD`** -> **`TEMP. SUELO`** -> **`RIESGO MQ-2`** y luego volver a **`HUMEDAD`**.
5. Hacer clic en el nodo rojo/ámbar del sector sur (**`V-12`** o **`V-10`**) en el mapa 3D: se enfoca la cámara y se abre la tarjeta flotante (mostrar humedad, temp. radicular, lluvia `0.0 mm/h` y notar que **no** muestra trama hex ni IPs porque somos cliente Bodega). Cerrar la tarjeta con `X`.

### Minuto 0:40 – 1:15 | Analítica IA + Aprobación Human-in-the-Loop
6. Clic en la pestaña **`ANALITICA IA`**.
7. Mostrar brevemente la cinta `EJECUCION EDGE LOCAL · COSTO TOKENS USD 0.00` y la tarjeta de **Cuartel Santa Ana Central** o **Cuartel Perimetral Quebrada** (proyección `24h / 48h`, `ETc`, riesgo fúngico, dosis recomendada en `m3` y chequeo `Z-Score`).
8. En la tarjeta que tenga recomendación `Pendiente`, escribir una nota corta (ej. `"Aprobado para turno nocturno"`) y hacer clic en **`APROBAR Y EMITIR ORDEN`**.
   - *Qué ocurre por dentro:* Firma con matrícula `ENOL-TJ-402`, graba auditoría inmutable en `RecomendacionesIa` y genera automáticamente una `OrdenTrabajo` (`Origen = "IA_Aprobada"`) visible en `ORDENES`.
9. Hacer clic 5 segundos en la subtab **`BENCHMARK VS. SIN IA`** para mostrar al jurado la tabla comparativa en vivo contra umbral estático (reducción de falsos positivos y ahorro de agua en m3/Bs.) y la subtab **`ARQUITECTURA Y ETICA`**.

### Minuto 1:15 – 1:50 | Ejecución en Campo (Operario en 2 Toques) -> Descuento de Stock y Cambio en 3D
10. Clic en **`SALIR`** (arriba a la derecha) y entrar con 1 clic en **`OPERARIO CAMPO`** (`Ramiro Farfán`).
    - *Qué señalar al jurado:* Interfaz simplificada móvil: solo ve `ORDENES`, `LABORES` y `VISTA 3D`; cero costos en Bs., cero IPs, cero botones técnicos.
11. En **`ORDENES`**, ubicar la orden urgente **`OT-KHL-2026-101`** (*Fertirriego* en *Cuartel Perimetral Quebrada*, 20 Kg de KNO3) o la recién aprobada por IA:
    - **Toque 1:** clic en **`EJECUTAR EN CAMPO`**.
    - **Toque 2:** clic en **`CONFIRMAR Y DESCONTAR STOCK`**.
    - *Qué ocurre por dentro:* Descuenta 20 Kg de *Nitrato de Potasio Soluble (KNO3)* en `Insumos`, crea labor inmutable en `Labores`, inyecta lecturas de humedad restituida (`> 46%`) en `V-10`, `V-11`, `V-12` y cierra la alerta de estrés hídrico de `V-10`.
12. Clic en **`VISTA 3D`**: señalar cómo la zona sur (Quebrada) acaba de cambiar de tono rojo/ámbar a verde/cian tras ejecutarse el riego.

### Minuto 1:50 – 2:25 | Reposición de Insumo Crítico + Edición de °Brix
13. Clic en **`SALIR`** y entrar con 1 clic en **`ADMIN / ENOLOGO BODEGA`**.
14. Ir a **`INVENTARIO`**: señalar los 3 insumos con badge rojo **`STOCK CRITICO`** (ej. *Azufre Mojable Micronizado 80% WP*, `24 Kg` actual / `45 Kg` mínimo).
    - Clic en **`+ REPONER`** en la tarjeta de *Azufre Mojable* -> aceptar la cantidad sugerida (ej. `66 Kg`) -> clic en **`CONFIRMAR`**.
    - *Qué ocurre:* `PATCH /api/insumos/{id}/reponer` suma el stock a `90 Kg`, desaparece el badge `STOCK CRITICO`, baja el KPI `STOCK CRITICO` de la barra superior y sube `VALORIZACION ALMACEN` en Bs.
15. Ir a **`LOTES BRIX`**: en la tarjeta **`KHL-2026-TAN01`** (*Cuartel Santa Ana Central*, Tannat, `22.1 °Brix`, `Maduración`), hacer clic en **`ACTUALIZAR BRIX`**.
    - Cambiar Grados Brix a **`23.5`** y Estado Fenológico a **`ListoCosecha`** -> **`GUARDAR CAMBIOS`**.
    - *Qué señalar:* La tarjeta pasa a estado verde **`ListoCosecha`** (`Optimo para Reserva`) y automáticamente el motor IA activa Riego Deficitario Controlado (`RDI`: baja umbral efectivo en `-3.5%` y `Kc x0.68`) para no diluir azúcares antes de vendimia.

### Minuto 2:25 – 3:00 | Puente B2B de Soporte Hardware (Ticket + Resolución + Hardware Plug & Play)
16. *(Opcional si quieres crear uno nuevo en vivo, o usar el ticket abierto `SUP-2026-001` en `V-12`)*: en **`RED ESP-NOW`**, mostrar la tarjeta **Salud de Gateways** (sin IPs visibles) y la tabla de tickets donde aparece **`SUP-2026-001`** (`V-12`, *BateriaDegradada*, `Abierto`).
17. Clic en **`SALIR`** y entrar con 1 clic en **`SOPORTE IOT VITISENSE`** (`Edgar, César y Alejandro · VS-SUP-2026`).
    - *Qué ocurre:* Abre directamente la pestaña exclusiva **`HARDWARE / IPS`** con el contador de tickets abiertos.
18. En subtab **`GATEWAYS E IPS`**, hacer clic en **`PROBAR / CODIGO ESP32`** en `GW-01` para mostrar el snippet C++ autogenerado con la `X-GATEWAY-APIKEY` real y el campo `lluviaMm`, y luego clic en **`SIMULAR SYNC BUFFER SD OFFLINE`** para demostrar la recuperación de lecturas tras cortes de internet rural.
19. Cambiar a la subtab **`TICKETS DE SOPORTE`**: en **`SUP-2026-001`** (`V-12`), escribir en el campo de resolución `"Celda 18650 reemplazada y panel solar limpiado en campo"` y hacer clic en **`MARCAR COMO RESUELTO`**.
    - *Qué ocurre:* `PUT /api/soporte/tickets/{id}/resolver` cierra el ticket con auditoría del técnico y normaliza el nodo si estaba en mantenimiento/pérdida de sincronía.
20. Cierre opcional de alto impacto (10 segundos): ir a **`RED ESP-NOW`** y pulsar **`SIMULAR CICLO CASCADA (SLOTS 1-4)`**, luego **`VISTA 3D`** para ver los pulsos luminosos viajando en vivo desde los sensores Nivel 3 hacia la torre `GW-01`.

---

## 6. Guía Rápida de Respuestas ante Preguntas del Jurado

| Si el jurado pregunta... | Respuesta exacta respaldada por el código |
| :--- | :--- |
| **"¿Realmente usan IA o es solo un `if` simple?"** | El motor `IaAgronomicaService.cs` (`VitiSense-Predict-v2.2`) combina 5 técnicas sobre series temporales reales de PostgreSQL: regresión lineal por mínimos cuadrados (OLS) sobre 18 ventanas de 20 min, cálculo físico de déficit de presión de vapor (VPD con ecuación de Tetens) y evapotranspiración `ETc` ajustada por variedad y fenología (RDI en `ListoCosecha`), factor de pluviometría (`LluviaMm > 2 mm/h` pospone riego), modelo epidemiológico de riesgo fúngico (*Mildiu* vs *Lobesia botrana*) y filtro estadístico `Z-Score` (`|z| > 3.2` o varianza cero) para descartar sensores corruptos. Además corre 100% local en el servidor (USD 0 en tokens) y tiene un **Benchmark en vivo** comparando el método tradicional de umbral estático contra VitiSense IA sobre las mismas lecturas. |
| **"¿Por qué no usan IA en el inventario o en alertas de incendio?"** | Por criterio de ingeniería explícito (visible en `ANALITICA IA -> ARQUITECTURA Y ETICA`): la contabilidad de almacén en Bs. exige transacciones ACID deterministas (cero probabilidad de error) y las alertas de incendio MQ-2 requieren latencia mínima determinista con flooding fuera de ciclo y deduplicación O(1) por índice único `MensajeIdUnico`. |
| **"¿Qué pasa si la IA se equivoca y riega de más?"** | Existe supervisión humana obligatoria (**Human-in-the-Loop**): ninguna recomendación de IA altera riego ni inventario de forma autónoma. Exige aprobación firmada con la matrícula profesional del enólogo (`ENOL-TJ-402`) en `POST /api/ia/recomendaciones/{id}/decidir`, quedando registrada en auditoría inmutable con fecha, usuario, rol y comentario. |
| **"¿Cómo funciona si se corta internet en el campo en Tarija?"** | El Gateway físico ESP32-S3 guarda paquetes en su tarjeta MicroSD local. Cuando regresa el enlace, envía el histórico acumulado a `POST /api/gateway/ingesta-lote-offline` con header `X-Gateway-ApiKey`. El backend ordena cronológicamente por `TimestampUtc` original y deduplica por `(NodoId, FechaHoraUtc)` para que un reenvío nunca duplique datos. |
| **"¿Cómo evitan que un operario borre registros o vea precios/IPs?"** | Separación estricta B2B en 3 roles con JWT + BCrypt + RBAC en servidor y frontend: `OperarioCampo` no tiene acceso a costos (el backend incluso fuerza `CostoTotalBob = 0` en sus respuestas), no tiene acceso a inventario ni a hardware; `AdminEnologoBodega` gestiona su negocio pero recibe IPs y API Keys enmascaradas por `GatewaysController` y reporta fallas mediante tickets; solo `SoporteIoTVitiSense` accede a IPs, claves y CRUD de hardware. Además, `LaboresController` no implementa `DELETE` ni `PUT` para garantizar auditoría permanente. |
| **"¿Cómo conectan una finca o un ESP32 real hoy mismo?"** | Dos clics: en la barra superior `+ FINCA` registra una finca nueva y la dibuja en 3D con su polígono irregular y gateway; luego `SoporteIoTVitiSense` entra a `HARDWARE / IPS -> GATEWAYS E IPS`, edita la IP/puerto/modo (`PushDesdeGateway` o `PollingHaciaIp`) y pulsa `PROBAR / CODIGO ESP32` para copiar el snippet C++ ya configurado con los endpoints y la `X-Gateway-ApiKey` exacta. |
| **"¿Cómo impacta el sensor de lluvia en el sistema?"** | Cada lectura (`LecturaTelemetria.LluviaMm`) registra precipitación en `mm/h`. Se muestra en la tarjeta 3D del nodo y en las tarjetas de `ANALITICA IA`. Si `LluviaMm > 2.0 mm/h` en las últimas 3 horas, `IaAgronomicaService` suma aporte hídrico a la proyección 24h/48h, incrementa el score de riesgo de *Mildiu* (+14 pts por humedad foliar) y pospone el riego por goteo (`0 m3 - Pospuesto por lluvia`). |
| **"¿El modelo 3D es solo decorativo?"** | No: cada elemento responde en vivo a la base de datos. El terreno y las espalderas (`InstancedMesh`) se recortan al polígono real de la finca (`VerticesPoligonoJson`), el shader GLSL `HeatmapOverlay` interpola por IDW las últimas lecturas reales de los sensores, los halos y LEDs cambian según estado (rojo MQ-2, ámbar déficit `< 36%`, cian `DeepSleep`, esmeralda óptimo), y ejecutar una orden de riego en el HUD cambia visualmente el mapa de calor en tiempo real. |
