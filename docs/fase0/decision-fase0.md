# Decisiones de cierre de la Fase 0

Estado: **Aprobado por el responsable el 2026-12-08** (plan B y Arti como proceso) · Fecha: 2026-12-09 ·
Fuentes: `P0.2-informe.md`, `P0.3-informe.md`, `P0.4-informe.md`, `revision-privacidad.md`

> El responsable probó el APK en su teléfono y confirmó que funciona (Escudo activo con Tor,
> check.torproject.org, script de inicio y página de huella). No se registraron las cifras de
> tiempo y memoria: siguen marcadas **Pendiente** y se miden en P1.3.

## 1. Control web y Arti

| Tema | Decisión propuesta | Motivo |
|---|---|---|
| Control web en Android (SUP-01) | **Plan B**: motor propio `AndroidWebViewEngine` sobre `android.webkit.WebView` + AndroidX WebKit, detrás de `IBrowserEngine`. | El paquete NuGet de NativeWebView no incluye el motor Android, y su backend Android no inyecta scripts al inicio del documento, no aplica proxy ni intercepta peticiones (P0.2 §1). |
| Control web en Debian y Windows | NativeWebView sigue como candidato; se reevalúa al inicio de la Fase 2. | Ahí sí implementa scripts al inicio del documento y proxy por instancia. |
| Arti: proceso o FFI (CA-07) | **Proceso** (`arti proxy` con SOCKS5 en 127.0.0.1). | Es la vía que recomienda el proyecto Arti para otros lenguajes; aísla un posible `exit(1)` de Arti (P0.3 §1). |
| Nivel Máximo: Fase 1 o 1.5 (SUP-02) | **Fase 1.** Tor funciona en el teléfono del responsable y el tamaño cumple (≈ 25 MB por arquitectura). Queda medir la mediana (≤ 15 s) y pasar PV-02 y PV-03 en teléfono durante P1.3; si no se cumplen, pasa a la 1.5. Si no, Fase 1.5 (contingencia de SUP-02). | Mediciones **pendientes** (P0.3 §4). |

## 2. Perfil uniforme de Android (CA-06)

Valores propuestos (`src/Ciron.Shield/Fingerprint/profiles/android-v1.json`):

- User-Agent: `Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{mayor del WebView}.0.0.0 Mobile Safari/537.36`
- `navigator.platform`: `Linux armv8l`; Client Hints: Android 10.0.0, móvil, modelo `K`.
- Pantallas: 360×800 @3, 393×873 @2,75, 412×915 @2,625.
- 4 núcleos, 4 GB, zona horaria UTC, idioma `es`.
- WebGL: `WebKit` / `WebKit WebGL`, sin modelo de GPU.

Dos puntos abiertos; mientras no se decida otra cosa se aplica la recomendación:

1. **Marca en Client Hints** (`brands`): mostrar "Google Chrome" (se confunde con Chrome, que es la
   multitud más grande) o solo "Chromium" (más honesto, multitud menor). Recomendación: Chrome.
2. **Idioma**: fijar `es` para todos, o seguir el idioma de la interfaz de Ciron (es/en). Fijar `es`
   da una sola multitud, pero un usuario en inglés recibirá sitios en español.

## 3. Metas de rendimiento (RNF-REN-01 a 05)

| ID | Meta del SRS | Medición | Propuesta |
|---|---|---|---|
| RNF-REN-01 | Arranque en frío ≤ 2 s | **Pendiente** (`adb shell am start -W`) | Mantener |
| RNF-REN-02 | Escudo Máximo activo, mediana ≤ 15 s en 4G | **Pendiente** (10 repeticiones; la app muestra "listo en X s") | Mantener; medir aparte el primer arranque (descarga del consenso) |
| RNF-REN-03 | ≤ 350 MB con 5 pestañas | **Pendiente**; aún no hay pestañas (P1.1) | Mantener y medir en P1.1 incluyendo el proceso de Arti |
| RNF-REN-04 | ≤ 1 ms por consulta de lista | No aplica todavía (sin filtro de rastreadores) | Mantener |
| RNF-REN-05 | APK ≤ 40 MB por arquitectura | arm64-v8a ≈ 24,4 MB, x86_64 ≈ 25,7 MB con Arti incluido (Arti: 8,1 y 9,0 MB). APK universal: 46,9 MB. | **Confirmada.** Publicar un APK por arquitectura (el universal pasa de 40 MB) |

## 4. Cambios propuestos al SRS

| Dónde | Texto actual | Texto propuesto |
|---|---|---|
| 2.1, tabla de módulos (Ciron.Engine) | "IBrowserEngine sobre NativeWebView (Android WebView, WebKitGTK, WebView2)." | "IBrowserEngine sobre el control web del sistema: control propio sobre Android WebView y AndroidX WebKit en Android; NativeWebView (WebKitGTK, WebView2) en evaluación para la Fase 2." |
| 2.7, SUP-01 | "NativeWebView funciona de forma estable en Android dentro de Avalonia." | Marcar como **no se cumple; se aplica el plan B** (control propio), con referencia a `docs/fase0/P0.2-informe.md`. |
| 3.3, dependencia "Motor web de la plataforma" | "NativeWebView a través de IBrowserEngine" | "Android System WebView a través de IBrowserEngine (AndroidX WebKit 1.15 o superior)" |
| 3.3, dependencia Arti | "Proceso o biblioteca nativa con proxy SOCKS5 en 127.0.0.1" | "Proceso hijo (`arti proxy`) con proxy SOCKS5 en 127.0.0.1, empaquetado como biblioteca nativa del APK" |
| RF-ESC-09, criterio | "Dos equipos distintos con Ciron producen la misma huella…" | Añadir: "…también dentro de Web Workers. El tamaño de la ventana de diseño y la densidad usada por CSS no se normalizan; se documentan en 'Qué protege y qué no protege Ciron'." |
| RF-ESC-10 | "…un User-Agent uniforme y un Accept-Language fijo." | Añadir: "Client Hints (`Sec-CH-UA*` y `navigator.userAgentData`) coherentes con el User-Agent." |
| Anexo B, CA-06 y CA-07 | Abiertas | Cerradas con las decisiones de este documento (fecha de aprobación). |
| Sección 7 (modelo de datos): "Todo lo persistente se almacena cifrado"; CLAUDE.md regla 7 | "Todo lo persistente se almacena cifrado" | Decidir: **excepción** para la caché pública de Arti (consenso y descriptores), pero **cifrar** su estado (nodos guardia) en P1.3. Recomendación: esta opción. |

## 5. Riesgos nuevos

| Riesgo | Impacto | Mitigación |
|---|---|---|
| Ciron mantiene su propio motor Android (sin NativeWebView) | Más código propio | Es pequeño (unas 300 líneas) y usa APIs oficiales de AndroidX; pruebas en P1. |
| Android 12+ puede matar procesos hijos en segundo plano ("phantom process killer") | Arti se detiene con la app en segundo plano | El Escudo pasa a Bloqueado (falla cerrado); P1.3 reinicia Arti al volver y muestra el progreso. Medir en el equipo de referencia. |
| Arti puede cerrarse si el consenso lo declara obsoleto | Sin Tor hasta actualizar | Proceso aislado; actualizaciones de Arti en cada versión de Ciron (`docs/versions.md`). |
| Web Workers revelan el UA y la zona horaria reales | Rompe la uniformidad (PV-06) | Corregir en P1.3 antes de publicar. |
| WebView sin `DOCUMENT_START_SCRIPT` o `PROXY_OVERRIDE` en equipos sin Google Play | Ciron no navega en esos equipos | Aviso claro (RF-ACT-02); evaluar en P1 el porcentaje de equipos afectados. |
| Contenedores por pestaña (RF-PES-02): `CookieManager` es global | Pestañas no aisladas | Evaluar en P1.1 la API de perfiles múltiples de AndroidX WebKit (`MULTI_PROFILE`); si no basta, proponer alternativas antes de implementar. |
| `ShouldInterceptRequest` no permite cambiar encabezados de peticiones de red | RF-ESC-12 (Referer) más difícil | Evaluar en P1.3 políticas de Referer por `<meta>` inyectado y ajustes de WebView. |

| WebRTC solo se elimina desde JavaScript; el WebView no tiene un interruptor a nivel de motor | Un marco sin parche podría revelar la IP real por UDP (RF-ESC-06) | El script parchea cada marco al insertarlo (`check-frames.mjs`); PV-03 en teléfono es obligatoria antes de publicar. |
| Zona horaria e idioma solo se fijan en JavaScript | `Temporal`, el constructor de `Date`, `Intl.NumberFormat` y los *workers* aún muestran valores reales | P1.3: fijar zona e idioma a nivel de la app y envolver lo que falte. |
| El ruido de canvas es el mismo en todos los sitios durante una sesión | Sirve para enlazar visitas dentro de la sesión | Decidir en P1.3 si la semilla se deriva también del sitio (hoy la skill ciron-escudo pide una por sesión). |
| Todos los sitios comparten el mismo circuito de Tor (Chromium no envía credenciales SOCKS) | Un nodo de salida ve todos los sitios de la sesión | Evaluar la función `rpc` de Arti para "Nueva identidad" (RF-ESC-07). |
| El puerto SOCKS se elige antes de que Arti lo abra | Otra app local podría ocuparlo | P1.3: comprobar que quien escucha es Arti. |
| Datos del WebView (cookies, caché) sin cifrar en disco | Choca con la regla 7 | Ya se borran al iniciar cada sesión; P1.1 define los contenedores y el borrado al cerrar. |

## Aprobación

- [x] Aprobado por el responsable el 2026-12-08: confirmó las pruebas en su teléfono y pidió continuar
  con el proyecto. Los dos puntos abiertos de la sección 2 y la excepción de cifrado de la sección 4
  siguen la recomendación hasta que el responsable diga otra cosa.
