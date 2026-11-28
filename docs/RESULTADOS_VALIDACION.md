# Santa Ana: resultados de implementación y validación

Fecha: 2026-11-28. Rama: `feature/santa-ana-agua-calidad`.
Actualización posterior del diagnóstico Telegram: ver `TELEGRAM_PRUEBA_REAL.md` (312 comprobaciones backend y 10 de diagnóstico UI; bot esperado NovaCore314bot, token real ausente, estado FaltaToken, no conexión real declarada). Las cifras de las secciones originales corresponden a la ampliación Santa Ana.
Sin commit, push ni despliegue externo. Se conservaron los cambios locales previos, incluido `frontend/angular.json`.

## Diagnóstico de fincas (revisión de solo lectura)

| Código real | ID observado, no supuesto por el módulo | Nombre | Estado de finca |
|---|---:|---|---|
| FIN-STA-ANA | 1 | Finca Santa Ana | No registrado: no existe columna de estado |
| FIN-LA-CABANA | 2 | Finca La Cabaña | No registrado: no se puede confirmar mantenimiento |
| FIN-EL-MONTE | 3 | Finca El Monte | No registrado: no se puede confirmar mantenimiento |

La tabla `Fincas` contiene Id, Codigo, Nombre, UbicacionTarija, SuperficieHa, PerfilTopografico, VerticesPoligonoJson y GatewayAsignado. Ni modelo ni API exponen un estado de finca. `EnMantenimiento` pertenece a nodos. El selector web permite acceder a las otras fincas; no equivale a una restricción de mantenimiento del servidor. **Pendiente de revisión humana**, no corregido automáticamente.

Restricciones reales: los endpoints existentes usan roles y filtros por finca/parcela/operario; no existe un bloqueo por estado de finca. El nuevo módulo resuelve `FIN-STA-ANA` y comprueba parcela autorizada en servidor. Un operario sin asignación explícita ya no obtiene acceso implícito a toda la finca. No se trasladaron tareas, parcelas, operarios, lotes ni mediciones operativas.

La revisión consultó `information_schema`, `Fincas` y distribución de orígenes en transacciones `READ ONLY`. Existían 1560 lecturas con origen `Desconocida`; no se reclasificaron como reales.

Antes de la migración se creó backup local:
`%LOCALAPPDATA%\VitiSenseTarija\backups\antes-agua-calidad-20261128-133601.dump` (15 604 827 bytes).
Huella MD5 del conjunto completo de filas de Fincas antes/después: `f2d169215d1bbfc4f5403104ba1d1f8e`.
La huella verifica ausencia de cambios en esas filas, no sustituye el backup.

## Implementado

### Agua y drenaje
- Vista sencilla y móvil de puntos, parcela, valor, unidad, fecha, origen, estado e historial por 1/7/30/90 días (API admite hasta 366; máximo 2000 lecturas por punto).
- Humedad ESP32 reutilizada sin cambiar trama binaria ni endpoints de ingesta. Límites y vigencia configurables con un punto de humedad asociado a `NodoId`; sin configuración, 120 minutos y umbral existente de parcela.
- Puntos manuales de humedad (%), nivel (m), precipitación (mm), caudal de drenaje (L/h), volumen de drenaje (L) y agua aportada (L). Unidades estrictas, cero distinto de ausencia.
- Solo administrador/soporte registran y configuran. Manual no se etiqueta Real; demostración exige `ModoDemo:Habilitado` y se etiqueta Simulada.
- Nivel a litros únicamente con sección constante documentada, área m² y capacidad. No se usa porcentaje de altura como porcentaje de volumen ni se infiere geometría.
- No se integra automáticamente caudal ni se calcula porcentaje de drenaje: faltan series con intervalos y aporte/drenaje comparables. El campo heredado `LluviaMm` se describe también como mm/h en el código; queda pendiente verificar semántica con hardware, no se acumula.

### Equipo y Telegram
- Roles reales: `AdminEnologoBodega`, `SoporteIoTVitiSense`, `OperarioCampo`.
- Formulario de nombre, CI, cargo del catálogo, celular, cuenta y varias parcelas. Registro/edición de persona, celular y asignaciones en una transacción.
- Cuenta y estado Telegram independientes; sin vincular / pendiente / vinculado. Revocación, activación y envío de prueba exclusivamente por encargado o soporte.
- Teléfono internacional normalizado, Bolivia +591 y 8 dígitos empezando en 6/7. Duplicados comprobados globalmente entre operarios, con bloqueo por teléfono para carreras. No se impuso índice único sobre datos históricos sin antes revisar posibles duplicados existentes.
- Contacto propio validado por remitente y teléfono registrado; no crea usuarios ni cambia el número. Invitaciones SHA-256, aleatorias, temporales, consumidas atómicamente y de un solo uso.
- Cambiar celular invalida invitaciones, revoca vínculo y cancela envíos pendientes ligados al vínculo anterior; nueva activación obligatoria. Auditoría de autor y fecha.
- Administración anónima: **401**; operario autenticado: **403**. Esto actualiza el comportamiento anterior que devolvía 403 a anónimos. Perfil solo tiene GET; no hay edición de teléfono/rol por perfil.
- Mensajes por ChatId, no por UsuarioId ni OperarioId. No hay máximo fijo de tres personas.

### Cargos
- Catálogo de ID, nombre, clave normalizada, descripción y activo/inactivo; preserva textos históricos, incorpora ejemplos solicitados sin modificar operarios.
- Búsqueda, alta, desactivación y refresco de selector. Un cargo no asigna roles de seguridad.

### Calidad
- Perfiles separados Mesa/Vino/Singani por variedad y campaña, versiones inmutables; creador, responsable por regla, referencia, método, unidad, rango o condición, frecuencia, vigencia y criticidad.
- Solo `AdminEnologoBodega` aprueba límites; soporte puede preparar versiones y registrar controles, no aprobar perfiles.
- Producción real declarada con evidencia, separada del rendimiento estimado existente. Sublotes por destino y kg, bloqueo transaccional que impide distribuir más que la producción declarada. No se duplica el lote original ni su rendimiento.
- Controles con método, unidad, fecha, responsable y evidencia de informe. Los análisis no se deducen desde humedad ni fotos. Se pueden referenciar informes adjuntos de la bitácora/muestras; el campo evidencia del control es una referencia textual, no un archivo público.
- Evaluación conserva snapshot del perfil/version y los IDs de controles. Ausencia, vencimiento, unidad/método incompatibles o perfil no aprobado: Pendiente. Incumplimiento crítico: Bloqueada.
- Para conformidad interna también deben estar definidos los controles comunes y específicos; no basta un perfil con un único parámetro.
- Comunes: `Suelo y nutricion`, `Agua, riego y drenaje`, `Sanidad`, `Insumos`, `Cosecha y trazabilidad`.
- Mesa: `Madurez`, `Azucar/acidez`, `Apariencia`, `Integridad`. Vino: `Azucar`, `pH`, `Acidez`, `Objetivo enologico`. Singani: `Variedad`, `Procedencia`, `Madurez`.
- Son controles internos, no certificados oficiales ni acreditación de denominación de origen.

### Trabajo y facilidad de uso
- Menú web y Telegram: Mi trabajo, Avisar un problema, Ver mi parcela, Ayuda. Consulta de agua/calidad desde parcela; administración fuera del recorrido del operario.
- Trabajo web con resumen de varios materiales, confirmación y cancelación. Reporte con fotografía opcional. Conservados bitácora, propuestas, autorización y verificación del sistema completo.
- Servicios compartidos `TrabajoService`, `BitacoraService`, `CampoAccess`, `SantaAnaService`. Transacciones, bloqueos de existencias, idempotencia y movimientos compensatorios de devolución.
- Respuestas del bot persistidas en outbox dentro del commit. Confirmar recibido no completa tareas ni cierra incidencias. Completar una labor no produce telemetría ni batería ficticias.
- 3D y HUD se cargan en chunks diferidos, únicamente al elegir la vista completa. Bundle inicial aproximado 373 kB frente a 1.19 MB previo. No se usan X/Z como geografía.

## Probado automáticamente

- Backend + proyecto Checks: compilación .NET 8.0.428, **0 advertencias y 0 errores**.
- Frontend Angular 22.2.6 / TypeScript 6.0.3: `npm run build` correcto, sin warnings. PostgreSQL 19.0.
- **292 comprobaciones correctas** en la última ejecución de `VitiSense.Checks` (282 generales + 10 de fallos/polling). Son aserciones de una suite de integración ejecutable, no 292 casos xUnit descubiertos.
- Base exclusiva `vitisense_validation`, PostgreSQL separado en 127.0.0.1:5434, esquema aleatorio eliminado al terminar. La suite rechaza `vitisense_db` y exige configuración explícita. No ejecutada sobre la base operativa.
- Migraciones del módulo probadas desde tablas ausentes en ese esquema, además de reinicios sin pérdida de cuentas, flujo, notificaciones, agua y evaluaciones.
- Tres identidades en un bot; contactos/invitaciones inválidos; desactivación; cambio de celular; no autorregistro; nonce válido de otro operario no permite consultar tarea ajena; foto ajena 403.
- Recorrido de consultar/empezar/finalizar, problemas, foto, propuesta, autorización, resultado y recepción. Repeticiones no duplican consumos/incidencias/respuestas.
- Red, error de servicio, timeout y retry_after simulados; reintento conserva pendiente, solo éxito marca enviado. Worker polling ejecutado con transporte sin sockets y offset persistente. También se prueba endpoint webhook con secreto correcto/incorrecto, sin activar ambos modos juntos.
- Inventario: 10 − 2 = 8; repetir mantiene 8; consumir 20, negativo o unidad distinta rechaza sin cambios parciales; dos consumos concurrentes de 6 sobre 8 dejan 2 (uno aceptado y otro rechazado); Cancelar no cambia stock.
- Agua sin dato vs cero, volumen calibrado, vigencia ESP32 configurable, demo Simulada, ámbito de parcela y unidad incorrecta.
- Calidad: tres destinos separados, ausencia/vencimiento/unidad incorrecta pendientes, perfil incompatible rechazado, crítico bloqueado, controles completos bajo versión aprobada permiten solo conformidad interna.
- **68 comprobaciones UI correctas**, seis recorridos: `frontend/scripts/check-mobile.cjs`, Edge headless, tres roles, 390×844 y 1440×900. Comprueba navegación agua/calidad, formulario, alta/refresco de cargos, ausencia de admin para operario, sin desbordamiento horizontal y sin errores JS. Se corrigió también el refresco asíncrono de la vista Angular sin Zone.js.

## Referencias oficiales consultadas

Consultadas antes de implementar reglas; no se precargaron rangos regulatorios como si fueran universales:

1. FAO/OMS Codex CXS 255-2007 (enmienda 2011), uva de mesa: https://www.fao.org/input/download/standards/10739/CXS_255e.pdf . Excluye procesamiento industrial; contempla madurez, sanidad y relaciones azúcar/acidez.
2. OIV, madurez mínima de uvas de mesa: https://www.oiv.int/node/3475 . Tiene distinciones por color/variedad; no se confunde automáticamente con el texto Codex.
3. OIV, Código de prácticas enológicas, sección uvas: https://www.oiv.int/standards/international-code-of-oenological-practices/part-ii-oenological-treatments-and-practices/grapes . Sanidad, madurez y objetivo de elaboración, no un pH/Brix universal para todo vino.
4. SENAPI, Ley boliviana 1334: https://www.senapi.gob.bo/normativas/leyes/ley-de-denominacion-de-origen . Procedencia y registro legal no pueden acreditarse únicamente desde esta aplicación.

## Probado con Telegram real

**No ejecutado.** No se enviaron mensajes a personas reales ni se solicitaron secretos por chat. Ver `docs/GUIA_SANTA_ANA.md` para demostración humana con bot exclusivo.

## Pendientes externos y límites explícitos

- Confirmar con encargado si las otras fincas deben tener un estado de mantenimiento y cómo se quiere modelarlo. No se corrigió ni inventó ese estado.
- Token y nombre de bot exclusivo demo en el servidor, conexión a Internet del proceso y participación de tres personas. URL HTTPS accesible desde celulares, no localhost; webhook solo si se decide publicar el endpoint con secreto fuerte.
- Hardware/calibración de depósitos y caudalímetros, semántica de lluvia, intervalos de drenaje y agua aportada comparable. No se declara un cálculo de acumulados/porcentaje de drenaje validado sin esos datos.
- Responsable agronómico/enológico debe definir y aprobar reglas aplicables a variedad, campaña y destino; comprobar normativa vigente/mercado y requisitos legales de singani. No hay perfiles productivos aprobados por defecto.
- Verificar físicamente instrumentos, método/fecha de análisis y documentos de procedencia. Una demostración automática no valida precisión de sensores ni recepción humana en Telegram.
- Mapas muestran solo ubicaciones verificadas existentes. El nuevo módulo no inventa ni registra coordenadas de fincas.

## Archivos principales de esta ampliación

- `backend/VitiSense.Api/SantaAna/{Entities,SantaAnaService,SantaAnaController}.cs`
- `backend/VitiSense.Api/Data/SantaAnaModel.cs`, `VitiSenseDbContext.cs`
- `backend/VitiSense.Api/Migrations/20261128000002_SantaAna.cs`, `20261128000003_AguaNodo.cs`
- `backend/VitiSense.Api/Controllers/CatalogosController.cs`, `Program.cs`
- `backend/VitiSense.Api/Campo/{AccessService,LinkService,CampoControllers,TelegramUpdateHandler,NotificationService,TelegramSimuladoTransport}.cs`
- `backend/VitiSense.Checks/{Program,TelegramFaultChecks}.cs`
- `frontend/src/app/santa-ana/*`, `frontend/src/app/app.ts`, `frontend/scripts/check-mobile.cjs`
- `backend/VitiSense.Api/public/*`: salida generada por Angular.
- Estos se suman a los cambios de Telegram ya presentes al comenzar; consultar `git status --short` para la lista completa sin confundirlos con trabajo eliminado.
