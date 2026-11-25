# Declaracion Transparente de Uso de Inteligencia Artificial

**Proyecto:** VitiSense Tarija — Plataforma de Monitoreo de Precision, Alerta Temprana Perimetral y Control Interno Vitivinicola  
**Evento:** Hackathon Regional 2026 — Sede Tarija (Sector: Viticultura y Agroturismo)  
**Repositorio:** `viticola-iot-tarija`

---

## 1. Herramientas de IA Generativa Utilizadas en el Desarrollo

En cumplimiento estricto de la Seccion 3 (_Reglas de Verificacion de Codigo y Trabajo_) de la Rubrica Oficial de Evaluacion Hackathon Regional 2026, el equipo declara formalmente el uso de las siguientes herramientas de asistencia para el desarrollo de software:

| Herramienta                  | Rol en el Desarrollo                                                                | Alcance de Uso                                                                                                                                                                          |
| :--------------------------- | :---------------------------------------------------------------------------------- | :-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Antigravity IDE / Gemini** | Asistente de arquitectura, generacion de codigo boilerplate y pruebas automatizadas | Apoyo en estructuracion de controladores REST en .NET 8, componentes Angular Standalone, shaders Three.js, pruebas de regresion visual con Playwright MCP y refactorizacion responsive. |
| **Context7 MCP**             | Consulta de documentacion tecnica oficial                                           | Verificacion de APIs vigentes de .NET 8, Entity Framework Core Npgsql, Angular 22 (Signals/Zoneless) y Three.js.                                                                        |

---

## 2. Decisiones de Ingenieria, Dominio y Hardware Disenadas por el Equipo

Todas las decisiones arquitectonicas, agronomicas, de telecomunicaciones y validacion de campo pertenecen al equipo:

1. **Topologia Fisica y Protocolo ESP-NOW en Cascada (Hardware Real):**
   - Diseno de red en malla dirigida por niveles (`Nivel 3 -> Nivel 2 -> Nivel 1 -> Gateway GW-01`) con sincronizacion por slots TDMA para ahorro energetico con celdas Litio 18650 + paneles solares 5V.
   - Definicion de la trama binaria compacta de 12 bytes (little-endian) y del mecanismo de alerta fuera de ciclo (_flooding out-of-cycle_) con deduplicacion por `MensajeIdUnico` para nodos perimetrales equipados con sensores MQ-2.
   - Arquitectura Plug & Play para edicion de IPs locales, modos `PushDesdeGateway` / `PollingHaciaIp`, rotacion de `X-Gateway-ApiKey` y buffer offline en tarjeta MicroSD (`/api/gateway/ingesta-lote-offline`).

2. **Modelo de Dominio Vitivinicola para el Valle Central de Tarija:**
   - Definicion de parcelas reales de referencia (Tolomosa Norte — Syrah, Uriondo Sur — Tannat, Parcela Lazaretto — Moscatel de Alejandria), umbrales de humedad capacitiva, seguimiento de grados Brix y flujo de control interno (Ordenes de Trabajo -> Ejecucion en 2 toques -> Descuento automatico de almacen en Bs.).
   - Calibracion agronomica del motor predictivo (`IaAgronomicaService.cs`): uso de coeficiente de cultivo ($K_c$) diferenciado por variedad y etapa fenologica (Riego Deficitario Controlado RDI en fase `ListoCosecha`), calculo de VPD (Tetens), evapotranspiracion ETc y fraccion de bulbo humedo en espaldera (~25%).

3. **Separacion Explicita de Modulos con IA vs. Modulos Deterministas:**
   - **Con IA (Edge Local, USD 0 en tokens):** Prediccion multivariable de humedad 24h/48h, indice epidemiologico fungico (_Mildiu_ y _Lobesia botrana_) y control de anomalias Z-Score.
   - **Sin IA (Deterministas):** Contabilidad de inventario (transacciones ACID SQL), enrutamiento ESP-NOW y alertas criticas MQ-2, autenticacion JWT/BCrypt y auditoria relacional.

4. **Gobernanza Etica y Supervision Humana (Human-in-the-Loop):**
   - Ninguna recomendacion del motor predictivo altera riegos ni inventario de forma autonoma; toda accion exige aprobacion explicita firmada con matricula profesional (ej. `ENOL-TJ-402`) antes de generar una Orden de Trabajo para el operario de campo.

---

## 3. Revision y Verificacion Humana del Codigo

Todo el codigo fuente en `backend/` y `frontend/` fue inspeccionado, calibrado y verificado por el equipo mediante compilacion limpia (`dotnet build`, `ng build`), pruebas de endpoints REST con autenticacion JWT/RBAC y verificacion visual automatizada en resolucion de escritorio (`1440x900`) y movil (`390x844`).
