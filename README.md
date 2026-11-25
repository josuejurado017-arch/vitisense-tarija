# VitiSense Tarija

**Plataforma de Monitoreo de Precision en Vinedos, Alerta Temprana Perimetral (ESP32 / ESP-NOW) e Inteligencia Artificial Agronomica para el Valle Central de Tarija (Tolomosa y Uriondo, Bolivia).**

---

## 1. Problema y Contexto Regional (Tarija: Viticultura y Agroturismo)

Los vinedos del Valle Central de Tarija enfrentan tres dolores operativos criticos:
1. **Estres hidrico y riego ineficiente por calendario:** Regar a ciegas desperdicia agua y combustible de bombeo, y el sobre-riego previo a vendimia diluye los grados Brix de variedades de altura (Syrah, Tannat, Moscatel de Alejandria).
2. **Amenaza de incendios perimetrales:** Quemas agricolas cercanas al perimetro de las fincas pueden propagarse sin aviso temprano en zonas rurales sin cobertura celular estable.
3. **Desconexion entre sensores, decisiones agronomicas y almacen:** El control de insumos (fertilizantes, fitosanitarios, repuestos), costos en Bolivianos (Bs.) y labores de operarios suele llevarse en cuadernos aislados sin trazabilidad.

---

## 2. Arquitectura Tecnica

```
[Nodos ESP32 Campo V-01..V-12] --(ESP-NOW Cascada TDMA 12B)--> [Gateway GW-01 + Buffer SD]
                                                                          |
                                                   HTTP POST (Live / Offline Batch + X-Gateway-ApiKey)
                                                                          v
                                                   [Backend Monolitico .NET 8 + EF Core]
                                                   - PostgreSQL / Supabase (fallback local)
                                                   - Motor IA Agronomica Local (Edge, USD 0 tokens)
                                                   - JWT + RBAC (4 Roles) + Auditoria
                                                   - Static Host: /public (Angular 22 + Three.js 3D)
```

### Stack Tecnologico
- **Backend:** .NET 8 Web API, Entity Framework Core (Npgsql), PostgreSQL / Supabase, JWT Bearer + BCrypt.
- **Frontend:** Angular Standalone Components (Signals / Zoneless), Three.js (gemelo digital 3D con malla de calor IDW), i18n nativo ES/EN, diseno industrial responsivo con *bottom sheets* moviles.
- **Hardware IoT:** ESP32 con sensores DS18B20 (temperatura radicular), sensor capacitivo ADC1 (humedad de suelo), MQ-2 perimetral (humo/gas), baterias Litio 18650 + panel solar 5V y Gateway ESP32-S3 con almacenamiento MicroSD para buffer offline.

---

## 3. Ejecucion Rapida (Despliegue Monolitico en 1 Comando)

El frontend Angular se compila directamente dentro de `backend/VitiSense.Api/public`, por lo que basta levantar el backend para servir toda la aplicacion:

```powershell
# 1. (Opcional) Recompilar frontend si se edito frontend/src
npm run build --prefix frontend

# 2. Levantar el sistema completo (API + Frontend 3D + Swagger)
dotnet run --project backend\VitiSense.Api --urls "http://localhost:5000"
```

- **Aplicacion Web 3D y Movil:** `http://localhost:5000`
- **Documentacion OpenAPI / Swagger:** `http://localhost:5000/swagger`
- **Base de Datos:** Conecta automaticamente a Supabase si la variable de entorno `SUPABASE_DB_PASSWORD` esta configurada; en ausencia de conexion o clave, utiliza la base PostgreSQL local (`vitisense_db`) con sembrado automatico de datos realistas.

---

## 4. Modelo Comercial B2B (3 Roles RBAC) y Credenciales de Evaluacion

Todas las cuentas de prueba usan la clave `Tarija2026!` y disponen de acceso rapido de 1 clic en la pantalla de inicio:

| Rol Comercial | Email | Responsable / Matricula | Alcance Funcional |
| :--- | :--- | :--- | :--- |
| `OperarioCampo` | `campo@vitisense.bo` | Ramiro Farfan | Trabajador de vinedo: mapa 3D solo lectura y Ordenes de Trabajo en 2 toques (sin costos ni hardware). |
| `AdminEnologoBodega` | `bodega@vitisense.bo` | Ing. Marcelo Barrenechea (`ENOL-TJ-402`) | Cliente Bodega Tolomosa: aprobacion IA con firma, inventario/costos Bs., lotes Brix, alertas y reporte de fallas a soporte (IPs protegidas). |
| `SoporteIoTVitiSense` | `soporte@vitisense.bo` | Edgar, Cesar y Alejandro (`VS-SUP-2026`) | Proveedor Tecnologico: acceso exclusivo a Gateways/IPs, ApiKeys, CRUD nodos ESP32, buffer SD offline, tramas hex 12B y resolucion de tickets. |

---

## 5. Integracion con Hardware Real ESP32 (Plug & Play)

Desde la pestana **HARDWARE / IPS** el administrador puede editar la IP local (`192.168.1.50`), puerto HTTP, modo de comunicacion (`PushDesdeGateway` o `PollingHaciaIp`), rotar la `X-Gateway-ApiKey` y copiar el snippet C++ autogenerado para el microcontrolador.

### Endpoints de Hardware (Sin expiracion de sesion JWT humana)
- `POST /api/gateway/ingesta-paquete`: Recepcion en vivo de tramas agregadas por slot ESP-NOW.
- `POST /api/gateway/alerta-flooding`: Recepcion prioritaria fuera de ciclo de alertas MQ-2 con deduplicacion O(1) por `MensajeIdUnico`.
- `POST /api/gateway/ingesta-lote-offline`: Sincronizacion por lotes desde la memoria flash/SD del Gateway tras cortes de conectividad rural, ordenando registros por timestamp original de captura.

---

## 6. Cobertura de la Rubrica Hackathon Regional 2026

| Criterio | Puntos | Evidencia en VitiSense Tarija |
| :--- | :---: | :--- |
| **A. Prototipo Funcional e Ingenieria** | 25 | Monolito .NET 8 + PostgreSQL + Gemelo 3D Three.js + flujo completo de inicio a fin (Hardware -> IA -> Firma Enologo -> Ejecucion Operario en 2 toques -> Actualizacion 3D). |
| **B. IA: Pertinencia, Implementacion y Evidencia** | 25 | `IaAgronomicaService.cs` (Regresion OLS + VPD/ETc + RDI Fenologico + Riesgo Fungico + Z-Score) con **Benchmark en vivo** sobre series reales (Umbral Estatico sin IA vs. VitiSense IA) y matriz explicita de modulos con/sin IA. |
| **C. Problema, Impacto y Validacion** | 20 | Enfocado en Tarija (Tolomosa, Uriondo, Lazaretto) con pestana **Impacto / ROI** y calculadora interactiva de ahorro de agua ($m^3$), costos (Bs.) y cultivo protegido. |
| **D. Demo en Vivo y Defensa Tecnica** | 10 | Demo fluida en desktop (`1440x900`) y movil (`390x844`) con 0 errores de consola y Quick-Login por rol. |
| **E. Uso Responsable de Datos e IA** | 10 | Filtro Z-Score anti-anomalias, sin PII en modelos, **Human-in-the-Loop obligatorio** con matricula profesional (`ENOL-TJ-402`) y `DECLARACION_IA.md`. |
| **F. Viabilidad y Sostenibilidad** | 10 | Hardware de bajo costo (USD 26/nodo ESP32), IA Edge local (USD 0 en tokens), mantenimiento documentado y operacion escalable de 1 a N usuarios. |
| **Bonus Extra** | +5 | Operacion Offline / Buffer SD (`/api/gateway/ingesta-lote-offline`) + IA Edge local + **Soporte Bilingue completo ES / EN** en tiempo real. |
