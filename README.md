# VitiSense Tarija

**Historial productivo del lote desde el vinedo: IoT de campo + Dashboard Ejecutivo + Gemelo Digital 3D + Copiloto Agronomico Local (USD 0.00) para Bodegas Kohlberg, Tarija, Bolivia.**

Hackathon Regional 2026 · Macro **M1** · Problematica **P2 — Historial productivo del lote desde el vinedo**.

- **Produccion:** `https://vitisense-api.onrender.com` (API + aplicacion web en un solo servicio)
- **Swagger:** `https://vitisense-api.onrender.com/swagger`

---

## 1. Problematica P2 y Contexto (Bodegas Kohlberg, Tarija)

Bodegas Kohlberg opera tres fincas en el Valle Central de Tarija: **Finca Santa Ana**, **Finca La Cabana** y **Finca El Monte**. Hoy el manejo del vinedo es empirico:

1. **Sin microclima por parcela.** Las decisiones de riego y de aplicacion fitosanitaria se toman por calendario o por observacion visual, sin datos de humedad de suelo, temperatura ni humedad relativa de cada cuartel.
2. **Mildiu: el mayor costo fitosanitario.** Las enfermedades fungicas, con el *Mildiu* (*Plasmopara viticola*) a la cabeza y la *Lobesia botrana* como plaga asociada, concentran cerca del **80% del gasto fitosanitario** del viticultor. Sin alerta temprana se aplica de mas (costo) o tarde (perdida de cosecha).
3. **El lote pierde su historia.** No hay forma de trazar un lote de vendimia hasta su origen: que cuartel, que microclima tuvo, que labores e insumos recibio y como evoluciono su °Brix hasta la cosecha.

**VitiSense responde a P2** registrando, desde el vinedo, el historial completo de cada lote: lecturas de sensores por cuartel, riesgo fungico calculado, recomendaciones aprobadas con firma, ordenes de trabajo ejecutadas, insumos descontados del almacen y evolucion de °Brix hasta `ListoCosecha`.

---

## 2. Que Ve el Usuario

### Dashboard Ejecutivo (vista por defecto)
- **KPIs superiores:** humedad de suelo promedio, riesgo fungico de Mildiu, ordenes activas y nodos ESP-NOW activos / stock critico.
- **RESUMEN P2:** estado hidrico por cuartel y tabla de **trazabilidad lote -> cuartel -> humedad -> riesgo fungico -> labores -> °Brix**.
- **Modulos operativos:** Ordenes (ejecucion en 2 toques), Red ESP-NOW, Analitica IA, Labores, Inventario, Lotes Brix, Impacto / ROI y Hardware / IPs, segun el rol.
- **Columna lateral:** acceso al Gemelo 3D, alertas recientes y estado del Gateway de la finca.

### Monitor en vivo y datos reales
- **MONITOR EN VIVO:** mismos campos que envia el hardware (`temp_aire`, `hum_aire`, `suelo_pct`, `suelo_raw`), ultima lectura hace X s y tabla de ultimas lecturas, refresco cada 2 s.
- **Solo datos reales:** en nodos del enlace en vivo no se muestra ni se inventa nada que el hardware no mida (sin temperatura de suelo, MQ-2, lluvia, bateria ni RSSI). Riego, mantenimiento y simulador nunca generan lecturas sobre nodos reales.
- **Calidad del dato:** avisos de suelo saturado o sin calibrar (>= 95 %), valor crudo congelado y temperatura del aire que difiere mas de 5 C entre nodos.

### Control interno con sensores
- **Verificacion de riego:** un riego en un cuartel con nodos reales queda *Pendiente* con la humedad medida antes. Si la humedad sube al menos 3 puntos en 30 min queda *Verificado* (y se cierra el estres hidrico); si no, *No verificado*. Visible en la bitacora de LABORES.
- **Historial productivo por cuartel (P2), ultimos 7 dias:** horas de datos, humedad de suelo, grados-dia, horas en riesgo de Mildiu / Oidio / Botrytis, horas de helada y calor, riegos verificados y aplicaciones fitosanitarias con sus insumos (sin costos).

### Gemelo Digital 3D (boton VER GEMELO 3D)
- Poligono real de cada finca, espalderas, cauce y torre Gateway (Three.js).
- Filtro **MAPA DE CALOR** con capas en vivo y transicion de color: humedad de suelo, exceso hidrico / drenaje, humedad y temperatura del aire, riesgo de Mildiu, Oidio, Botrytis y helada. Temperatura de suelo y MQ-2 solo aparecen si algun nodo mide esos datos.
- Panel en vivo con el valor real de cada nodo para la capa activa.
- Tarjeta de telemetria por nodo y por cuartel; panel de simulacion MQ-2 de la finca activa (rol Soporte).
- Los nodos en mantenimiento se dibujan en gris, sin enlace y sin aportar datos al mapa ni a la IA.

### Copiloto Agronomico Local (USD 0.00)
Motor `VitiSense-Predict-v2.2` (`Services/IaAgronomicaService.cs`), ejecutado 100% en el servidor sobre PostgreSQL, sin llamadas a APIs externas de LLM (costo en tokens: USD 0.00):
- Regresion OLS sobre 18 ventanas, VPD (Tetens) y ETc fenologico para proyectar humedad a 24 h y 48 h.
- Riego Deficitario Controlado en `ListoCosecha` y posposicion de riego por lluvia (`LluviaMm > 2.0`).
- **Indices de riesgo** con los sensores disponibles: Mildiu, Oidio (20-27 C, HR 40-70 %), Botrytis (15-25 C, HR >= 90 %), helada (<= 2 C), golpe de calor (>= 35 C) y Lobesia por temperatura del aire. Son indicadores de condiciones favorables, no diagnostico de plaga (no hay trampas ni sensor de hoja mojada).
- Historia por tiempo: ventanas de 20 min agregadas en PostgreSQL (8 h para la prediccion, 14 dias para el benchmark), independientes de la frecuencia del hardware.
- Filtro Z-Score contra sensores anomalos.
- Recomendaciones con **aprobacion humana obligatoria** (firma `ENOL-TJ-402`) que generan ordenes de trabajo auditadas.
- Benchmark en vivo contra el metodo de umbral estatico sin IA.

---

## 3. Arquitectura

```
[Nodo V-01] --\                                    (red local de la finca)
[Nodo V-02] ---+--> [ESP32 madre GW-01] --HTTP--> [firmware/bridge_render.py]
[V-03, V-04: mantenimiento]                                   |
                                                HTTPS POST /api/telemetria/nodo-live
                                                (X-Gateway-ApiKey opcional)
                                                              v
                       [Render: monolito .NET 8 en Docker, puerto 10000]
                       - API REST + Swagger + Angular 22 / Three.js en /public
                       - Copiloto Agronomico Local (VitiSense-Predict-v2.2)
                       - JWT HMAC-SHA256 + BCrypt, RBAC de 3 roles
                                                              |
                                                              v
                       [Supabase PostgreSQL, Session pooler, rol dedicado vitisense_app]
```

- **Backend:** .NET 8 Web API, Entity Framework Core (Npgsql), PostgreSQL / Supabase, JWT Bearer + BCrypt.
- **Frontend:** Angular 22 Standalone (Signals / Zoneless), Three.js, i18n ES / EN, diseno responsivo con vistas moviles.
- **Hardware:** ESP32 con sensores de humedad de suelo capacitiva, temperatura y humedad del aire; ESP32 madre como Gateway de la finca.

### Despliegue de Finca Santa Ana para la demo
| Dispositivo | Posicion | Cuartel | Estado |
| :--- | :--- | :--- | :--- |
| `GW-01` (ESP32 madre) | Centro de la parcela | Central | Recibe a los nodos en estrella |
| `V-01` | Noroeste | Norte | Funcional |
| `V-02` | Sureste | Quebrada | Funcional |
| `V-03` | Noreste | Norte | Mantenimiento |
| `V-04` | Suroeste | Quebrada | Mantenimiento |

---

## 4. Enlace Directo de Hardware a Produccion

### Endpoint `POST /api/telemetria/nodo-live`
Recibe una lectura de un nodo fisico. Es idempotente por `(nodo, fecha_hora)`: un reenvio no duplica datos.

```json
{
  "nodo_id": "V-01",
  "finca": "Santa Ana",
  "temperatura_aire": 22.5,
  "humedad_aire": 68,
  "humedad_suelo": 41.2,
  "suelo_raw": 2050,
  "fecha_hora": "2026-11-28 13:05:00"
}
```

- `nodo_id` acepta `"V-01"`, `"v01"` o `1` (se normaliza a `V-01`). El nodo debe existir en HARDWARE / IPS.
- `fecha_hora` sin zona horaria se interpreta como hora de Bolivia (UTC-4).
- Guarda la humedad cruda y la **suavizada con promedio movil de las ultimas 5 lecturas**; la suavizada alimenta el mapa 3D y el Copiloto.
- Evalua el **riesgo de Mildiu** con la misma formula del Copiloto y genera la alerta `RiesgoMildiu` (>= 75%, una por hora y nodo) y `EstresHidricoSevero` (< 25%).
- Respuesta `201` con humedad cruda y suavizada, riesgo y nivel de Mildiu y alertas disparadas. `?lang=en` responde en ingles.
- Si existe la variable de entorno `GATEWAY_API_KEY` en el servidor, exige el header `X-Gateway-ApiKey` con ese valor (`401` si falta o no coincide). Sin la variable, el endpoint es abierto.

### Puente `firmware/bridge_render.py`
Lee el historial local del nodo cada 3 segundos y reenvia la lectura a produccion cada vez que cambia `fecha_hora`, mostrando el estado HTTP en consola.

```powershell
pip install requests
python firmware\bridge_render.py
# Opcional: otra fuente, intervalo o clave
$env:GATEWAY_API_KEY = "<clave>"
python firmware\bridge_render.py --origen "http://172.16.3.77:8000/api/historial?n=1" --intervalo 3
```

Reintenta automaticamente ante errores de red o `5xx`, y espera hasta 90 s por respuesta porque el plan gratuito de Render puede tardar en despertar.

### Endpoints del Gateway ESP-NOW
- `POST /api/gateway/ingesta-paquete`: tramas agregadas por slot ESP-NOW.
- `POST /api/gateway/alerta-flooding`: alertas MQ-2 fuera de ciclo con deduplicacion por `MensajeIdUnico`.
- `POST /api/gateway/ingesta-lote-offline`: sincronizacion del buffer SD tras cortes de conectividad rural.

---

## 5. Ejecucion Local

El frontend se compila dentro de `backend/VitiSense.Api/public`, por lo que basta levantar el backend.

En Windows, con el entorno local ya preparado, desde la raiz del proyecto:

```powershell
.\iniciar.cmd
```

Este comando encuentra el SDK instalado localmente, comprueba la instancia PostgreSQL aislada si esta configurada, compila el backend y lo deja en segundo plano en `http://localhost:5000`. Si el sistema ya esta iniciado, reutiliza esa instancia. Guarda registros en `%LOCALAPPDATA%\VitiSenseTarija\logs`. Para omitir el navegador: `.\iniciar.cmd -NoBrowser`.

Alternativa manual (SDK de .NET 8):

```powershell
# 1. Recompilar el frontend si se edito frontend/src
npm run build --prefix frontend

# 2. Levantar API + frontend 3D + Swagger
dotnet run --project backend\VitiSense.Api --urls "http://localhost:5000"
```

### Variables de entorno
| Variable | Uso |
| :--- | :--- |
| `DATABASE_URL` | Cadena `postgresql://...` (Supabase Session pooler o PostgreSQL de Render). Prioritaria. |
| `SUPABASE_CONNECTION_STRING` / `SUPABASE_DB_PASSWORD` | Alternativas de conexion a Supabase. |
| `DB_MAX_POOL_SIZE` | Tope del pool Npgsql en el pooler de Supabase (por defecto 10; el Session pooler admite 15 clientes). |
| `GATEWAY_API_KEY` | Activa la validacion de `X-Gateway-ApiKey` en `/api/telemetria/nodo-live`. Activa en produccion: el puente debe ejecutarse con la misma clave en su entorno. |
| `TELEMETRIA_UTC_OFFSET_HORAS` | Zona horaria de `fecha_hora` sin offset (por defecto `-4`). |

Sin conexion configurada, el backend usa PostgreSQL local (`vitisense_db`, creada automaticamente) con datos de demo. En Supabase crea las tablas y migraciones aditivas al arrancar.

### Despliegue en Render
El `Dockerfile` de la raiz publica `backend/VitiSense.Api` en el puerto `10000` e incluye el frontend ya compilado en `public/`. Antes de cada despliegue con cambios de interfaz, ejecutar `npm run build` en `frontend/` y commitear `backend/VitiSense.Api/public`.

---

## 6. Roles RBAC y Credenciales de Evaluacion

Todas las cuentas usan la clave `Tarija2026!` y tienen acceso rapido de 1 clic en la pantalla de inicio.

| Rol | Email | Responsable / Matricula | Alcance |
| :--- | :--- | :--- | :--- |
| `OperarioCampo` | `campo@vitisense.bo` | Ramiro Farfan (Finca Santa Ana) | Dashboard, mapa 3D y ordenes de trabajo en 2 toques. Sin costos en Bs., IPs ni ApiKeys. |
| `AdminEnologoBodega` | `bodega@vitisense.bo` | Ing. Marcelo Barrenechea (`ENOL-TJ-402`) | Bodegas Kohlberg: aprobacion IA con firma, inventario y costos en Bs., lotes Brix, alertas y tickets a soporte. Sin IPs ni ApiKeys. |
| `SoporteIoTVitiSense` | `soporte@vitisense.bo` | Edgar, Cesar y Alejandro (`VS-SUP-2026`) | Proveedor tecnologico: Gateways, IPs, ApiKeys, CRUD de nodos, simulacion y resolucion de tickets. |

### Gestion de personal y parcelas (Administrador / Soporte)
Desde **LABORES**:

- **+ NUEVO OPERARIO**: registra nombre, CI unico y cargo. Selecciona una finca y, opcionalmente, una parcela concreta (sin seleccion, cubre las parcelas de esa finca).
- **Crear cuenta individual de acceso**: correo unico y contrasena de al menos 10 caracteres. El rol siempre es `OperarioCampo`; este formulario nunca concede permisos de administrador.
- **PERSONAL Y ASIGNACIONES -> EDITAR / ASIGNAR**: asigna operarios existentes, crea su cuenta si aun no tienen y permite cambiar correo o contrasena. Una contrasena vacia conserva la anterior.
- **+ NUEVA PARCELA** y **EDITAR SUPERFICIE**: incorporan o redistribuyen cuarteles (umbral de humedad 10–90%). La suma de superficies no puede superar las hectareas de la finca.
- Una parcela sin sensores muestra **SIN TELEMETRIA** y no genera recomendaciones IA hasta recibir lecturas.

Cada cuenta de campo accede solo a su finca, parcelas permitidas, ordenes asignadas y bitacora propia, con restricciones en servidor.

### Verificacion automatizada
```powershell
dotnet run --project backend\VitiSense.Checks
```

Verifica altas, duplicados, validaciones, permisos por usuario y persistencia tras reiniciar, sobre un esquema PostgreSQL temporal que se elimina al terminar. Usa la conexion local de `appsettings.Development.json` o `VITISENSE_CHECK_CONNECTION`. **No apuntar a produccion.**

---

## 7. Cobertura de la Rubrica Hackathon Regional 2026

| Criterio | Puntos | Evidencia |
| :--- | :---: | :--- |
| **A. Prototipo Funcional e Ingenieria** | 25 | Monolito .NET 8 + Supabase + Gemelo 3D, desplegado en Render. Flujo completo: nodo fisico -> puente -> Copiloto -> firma del enologo -> orden ejecutada en 2 toques -> actualizacion del 3D. |
| **B. IA: Pertinencia, Implementacion y Evidencia** | 25 | Copiloto Agronomico Local (OLS + VPD/ETc + RDI + riesgo Mildiu/Lobesia + Z-Score) con benchmark en vivo contra umbral estatico y matriz explicita de modulos con y sin IA. |
| **C. Problema, Impacto y Validacion** | 20 | P2 sobre Bodegas Kohlberg: trazabilidad lote a vendimia y control de Mildiu (~80% del gasto fitosanitario), con calculadora de Impacto / ROI. |
| **D. Demo en Vivo y Defensa Tecnica** | 10 | Dashboard Ejecutivo + Gemelo 3D en escritorio y movil, quick-login por rol y hardware real enviando a produccion. |
| **E. Uso Responsable de Datos e IA** | 10 | Aprobacion humana obligatoria con matricula, filtro Z-Score, sin PII en el modelo y `DECLARACION_IA.md`. |
| **F. Viabilidad y Sostenibilidad** | 10 | Hardware ESP32 de bajo costo, IA local con USD 0.00 en tokens y despliegue en planes gratuitos (Render + Supabase). |
| **Bonus** | +5 | Buffer offline SD, enlace live idempotente con clave opcional e interfaz bilingue ES / EN. |
