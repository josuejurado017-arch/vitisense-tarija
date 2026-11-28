# Asistente IA (consulta guiada)

## Uso

Con una cuenta de bodega o soporte, abre **Asistente IA** y selecciona una parcela
en el mapa o en el selector del panel. También toma la parcela del nodo seleccionado.
El panel muestra la propuesta de riego y los factores del análisis existente.
Las cuatro preguntas generan respuestas locales, sin llamadas adicionales.
Cambiar la parcela o cerrar el panel borra la conversación; no se guarda en servidor
ni en almacenamiento del navegador. No hay proveedores externos nuevos.

Se conserva el permiso de `/api/ia/analisis-actual`: los operarios ven un aviso de
acceso restringido, sin intentar consultar el endpoint. Solo se usa el GET existente;
no se llama a endpoints de decisiones, órdenes, consumos ni simulación.
El propio endpoint existente puede actualizar sus registros de análisis como ya hacía;
el asistente no añade escrituras ni modifica ese comportamiento.

## Verificación sin desplegar (PowerShell, desde frontend)

```powershell
npm.cmd test -- --watch=false
npm.cmd exec -- ng build --output-path "$env:TEMP\opencode\vitisense-assistant-build"
```

Prueba de navegador aislada con Edge y una instalación existente de playwright-core
(no requiere ni modifica la base de datos):

```powershell
$env:VITISENSE_ASSISTANT_BUILD="$env:TEMP\opencode\vitisense-assistant-build\browser"
$env:VITISENSE_PLAYWRIGHT='RUTA_A_PLAYWRIGHT_CORE'
node scripts/check-assistant.cjs
```

Comprueba apertura/cierre, preguntas sin solicitudes extra, parcela, errores,
reintento, datos ausentes y límites del panel en celular y escritorio con fixtures.
Las pruebas unitarias cubren además permisos, ceros válidos, doble reintento y
respuestas tardías de una parcela anterior.

## Límites

- No es chat libre: las respuestas proceden del análisis agronómico actual.
- Sin predicción o nodos analizados: **No hay datos suficientes**.
- Solo identifica ausencias explícitas de los campos consultados; no garantiza
  vigencia ni completitud de sensores. Muestra fecha y calidad informadas por el motor.
- La prueba visual usa respuestas simuladas; queda la validación manual con los
  sensores/datos reales de cada instalación. No se ejecutó contra producción.
