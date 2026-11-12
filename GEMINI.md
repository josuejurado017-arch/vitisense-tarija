# VitiSense Tarija - Directrices del Sistema

## 1. Identidad del Proyecto
**VitiSense Tarija** es la plataforma de monitoreo de precisión en viñedos y control interno agronómico con sistema de alerta temprana perimetral para el Valle Central de Tarija (Tolomosa y Uriondo, Bolivia), sustentada sobre una red de nodos de campo ESP32 con protocolo de comunicación ESP-NOW en cascada (mesh dirigido hacia el Gateway).

## 2. Principios de Arquitectura Técnica
- **Backend Monolítico Robusto (.NET 8):** API REST estructurada con Entity Framework Core (Npgsql) conectada a base de datos PostgreSQL/Supabase.
- **Topología de Red ESP-NOW en Cascada:**
  - Nivel 0: Gateway central (`GW-01`), receptor de tramas agregadas y puente IP hacia la nube.
  - Niveles 1 a 4: Nodos repetidores y hojas (`V-01` a `V-12`) organizados en ventanas de sincronización por slots temporales.
  - Nodos perimetrales equipados con sensores de gas/humo MQ-2 para alerta temprana de incendios (flooding out-of-cycle).
- **Control Interno Vitivinícola:** Gestión integral de parcelas, insumos agrícolas, operarios, labores de campo (con descuento automático de inventario) y lotes de cosecha (grados Brix y seguimiento fenológico).

## 3. Diseño Spatial Tactical Agrotech (Anti-Plantilla)
- **Experiencia Inmersiva:** Frontend 3D interactivo a pantalla completa (`100vw x 100vh`) utilizando **Three.js**, renderizando el relieve topográfico, las parcelas y la topología de la red de nodos en tiempo real con líneas de enlace dinámicas según RSSI.
- **Estética Visual:** Paneles flotantes tácticos de vidrio esmerilado oscuro (`backdrop-filter: blur(18px)`, fondos semitransparentes `rgba(10, 15, 20, 0.75)`, bordes sutiles y acentos cian/ámbar/esmeralda para telemetría).
- **Tipografía Estratégica:**
  - `JetBrains Mono`: Datos crudos de sensores, tramas binarias, identificadores de trama, RSSI y voltajes.
  - `Plus Jakarta Sans`: Formularios de gestión agronómica, tablas gerenciales, bitácoras de campo y reportes.
- **Prohibición Expresa:** Queda estrictamente prohibido utilizar plantillas blancas genéricas o dashboards comerciales planos estándar.

## 4. Autonomía, Calidad y Verificación
- **Context7 MCP:** Emplear activamente Context7 para validar especificaciones y APIs actualizadas de .NET 8, Angular y Three.js.
- **Playwright MCP:** Ejecutar pruebas de navegación y validación visual en vivo para garantizar cero errores en la consola del navegador y máxima fluidez en el renderizado 3D.
