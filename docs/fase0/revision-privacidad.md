# Revisión de privacidad y seguridad · Fase 0 (P0.2 a P0.4)

Fecha: 2026-12-09 · Skill: ciron-revision-privacidad · Alcance: diff de la PR de la Fase 0 sobre P0.1.

## Privacidad

- [x] **¿Llamadas de red nuevas? ¿Pasan por el túnel? ¿Justificadas?** Sí: Arti se conecta a la red
  Tor (es el túnel, RF-ESC-02). Todo el tráfico del WebView sale por su SOCKS5 sin regla directa
  (`ArtiNetwork.ApplyProxyAsync`). Se desactivaron las métricas del WebView y Safe Browsing
  (`AndroidManifest.xml`), que llamarían a Google fuera del túnel. La descarga de crates de Arti
  ocurre solo en CI.
- [x] **¿Logs con URL, IP, contenido o datos del usuario?** No por parte de Ciron: solo llegan a
  logcat los marcadores fijos `ciron-*`; los mensajes de consola de las páginas se descartan; los
  motivos de bloqueo no incluyen detalles de excepciones. Arti escribe su log en logcat con las
  direcciones ocultas (`safelog`, comprobado en Linux: `[scrubbed]`). **Cambio pedido:** en versiones
  de publicación, bajar el log de Arti a `warn` (P1.3).
- [x] **¿Dependencias nuevas? ¿Llaman a internet o recolectan datos?** Xamarin.AndroidX.WebKit 1.15.0.2
  (Apache-2.0, sin llamadas propias). Arti 2.9.0 (MIT/Apache-2.0) sin las funciones `metrics` ni
  `opentelemetry`. Ninguna de telemetría; `NoTelemetryTests` sigue en verde.
- [x] **¿Cambia la huella que ven los sitios? ¿Se actualizó PV-06/PV-07?** Sí, a propósito (perfil
  uniforme). PV-07 tiene pruebas de datos; PV-06 tiene la comparación emulada y falta en teléfonos.

## Seguridad

- [ ] **¿Los datos persistentes nuevos van cifrados?** **No.** La caché y el estado de Arti
  (`files/arti/`: consenso público y elección de nodos guardia) quedan sin cifrar en la carpeta
  privada de la app. Choca con la regla 7 de CLAUDE.md. **Cambio pedido:** decidir en P0.5 si se
  exceptúa (datos de red, no del usuario) o se cifra en P1.3.
- [x] **¿Se validan las entradas externas?** La barra solo acepta `http(s)` (pasa a `https`); el WebView
  rechaza `intent:`, `file:` y otros esquemas, y no tiene acceso a archivos ni a `content://`.
- [x] **¿Hay rutas donde un error deje la navegación sin Escudo?** No encontradas: cualquier petición
  antes de "Activo" se responde con 403 local; el proxy se aplica antes de arrancar Arti; sin
  `PROXY_OVERRIDE` o sin scripts al inicio del documento el Escudo queda Bloqueado; si Arti cae,
  Bloqueado. Riesgo residual: `ShouldInterceptRequest` no ve WebSocket, pero esas conexiones también
  van por el proxy, que no tiene salida directa.
- [x] **¿Se verifican firmas en lo descargado?** No hay descargas en la app. Arti se compila desde
  crates.io con `--locked` (sumas de verificación de Cargo) y CI publica su SHA-256.

## Calidad

- [x] Pruebas nuevas y existentes pasan (39/39 en `Ciron.NoAndroid.slnf`).
- [x] Commits con IDs del SRS; `docs/trazabilidad.csv` actualizado (estado "en curso").

## Resultado: APROBADO CON CAMBIOS

1. Decidir el cifrado (o la excepción) de la caché y el estado de Arti (regla 7).
2. Log de Arti en `warn` en versiones de publicación.
3. Antes de publicar la Fase 1: cubrir los *workers* con el perfil uniforme (hallazgo 1 de P0.4),
   porque hoy revelan el User-Agent y la zona horaria reales.

## Segunda revisión (2026-12-08)

Una revisión posterior del diff encontró puntos que la primera pasó por alto. Corregidos en esta PR:

- Las cookies, la caché y el almacenamiento web del WebView persistían entre sesiones: ahora se
  borran al iniciar cada sesión, antes de la primera navegación (PV-09).
- `X-Requested-With` vacío (RF-ESC-11) y autocompletado del sistema desactivado.
- Marcos creados con `appendChild`, `innerHTML`, por el analizador HTML o con `sandbox` ya no
  exponen WebRTC ni valores reales (`tests/leak-pages/check-frames.mjs`).
- `Intl.DateTimeFormat.prototype.constructor` ya no revela la zona real; se elimina
  `navigator.connection`; el marcador interno del script ya no es visible para las páginas.
- Si el WebView no admite scripts al inicio del documento, el motivo del bloqueo se muestra en
  lugar de dejar el indicador girando.
- Arti: un reintento ya no deja procesos viejos ni silencia la caída del proceso nuevo.

Quedan para P1.3 (registrados como riesgos en `decision-fase0.md`): zona horaria e idioma a nivel
de app, *workers*, semilla de ruido por sitio, circuito compartido y puerto SOCKS.
