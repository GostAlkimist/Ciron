# Ciron — Paquete de auditoría externa (alcance)

Documento para el auditor externo del Escudo Espejo y del sistema de extensiones
(RNF-SEG-05). Criterio de cierre de la Fase 1.5: informe de auditoría sin hallazgos
críticos abiertos.

Versión del documento: Fase 1.5. Plataforma auditada: Android (Fase 1). Debian y Windows
(Fase 2) comparten el núcleo pero usan otros motores web; quedan fuera de esta auditoría
hasta que se completen.

---

## 1. Qué se audita y qué no

**Dentro del alcance**

- El **Escudo Espejo**: red/Tor, perfil de huella uniforme, encabezados, aislamiento de
  almacenamiento y bloqueo de rastreadores.
- El **sistema de extensiones**: empaquetado y firma, permisos, runtime aislado (Jint),
  scripts de contenido y la API `ciron.*`.
- El **almacenamiento cifrado** y la **gestión de claves** del dispositivo.
- La **verificación de firmas** (extensiones, listas, actualizaciones) y la **cadena de
  actualización**.

**Fuera del alcance en esta fase**

- Motores de escritorio (WebKitGTK, WebView2): Fase 2, aún sin implementar.
- Sincronización de extremo a extremo (RF-SIN-*): Fase 3, sin diseñar ni programar.
- Las **claves privadas** de firma (APK, extensiones, listas): viven fuera del repositorio
  y fuera del alcance del agente; el auditor recibe solo las claves públicas.

---

## 2. Arquitectura

### 2.1 Capas de la solución

```
Ciron.UI  ──►  Ciron.Core, Ciron.Personalization, Ciron.Extensions, Ciron.Shield
Ciron.Core ─►  Ciron.Engine, Ciron.Shield
Ciron.Shield ► Ciron.Engine
Ciron.Extensions ► Ciron.Shield (solo Ed25519Verifier)
Ciron.Android / Ciron.Desktop ► arranque por plataforma
```

Reglas estructurales que el auditor puede dar por invariantes (hay pruebas que fallan si se
rompen):

1. Ninguna vista ni ViewModel usa el control web directamente: todo pasa por
   `IBrowserEngine`. Los adaptadores viven en `src/Ciron.UI/Composition/`.
2. `Ciron.Extensions` solo puede tocar del Escudo la clase `Ed25519Verifier` (verificación de
   firmas). Lo comprueba por reflexión la prueba PV-15 en `Ciron.LeakTests`.
3. El Escudo **falla cerrado**: si la red protegida no está lista o cae, no se navega; nunca
   hay paso automático a conexión directa.

### 2.2 Escudo Espejo (`src/Ciron.Shield`)

Cinco capas, más la máquina de estados que las gobierna:

- `Network/` — Tor vía Arti como **proceso hijo** (CA-07 = proceso). El proxy se fija como
  `socks://127.0.0.1:<puerto>` (forma URI de Chromium = SOCKS5), con `RemoveImplicitRules` y
  sin `AddDirect`: no hay ruta directa. Toda petición se retiene hasta que el Escudo reporta
  **Activo** (`ShieldController`, `ShieldStateMachine`, `ShieldStatus`).
- `Fingerprint/` — perfil uniforme publicado (`profiles/android-v1.json` + `uniform.js`); se
  inyecta **primero**, antes que cualquier script de extensión.
- Encabezados — lo que el Escudo entrega al motor no lleva modelo de dispositivo ni versión de
  paquete (PV-08).
- Almacenamiento — contenedores aislados por pestaña; «Nueva identidad» (RF-ESC-07) los borra.
- `Trackers/` — bloqueo de rastreadores por listas firmadas.
- `Identity/` — «Nueva identidad»: cierra pestañas, borra contenedores y renueva circuitos.
- `Signing/` — `Ed25519Verifier`, único punto de verificación de firmas.
- `Updates/` — verificación de firma de actualizaciones y aviso de WebView.
- `Qr/` — lectura local de QR (sin red).

### 2.3 Sistema de extensiones (`src/Ciron.Extensions`)

- **Empaquetado y firma**: paquetes `.cxt`, firmados Ed25519; `CxtPackage.Read` valida la firma
  y el contenido. Un paquete sin firma de confianza solo carga en «modo desarrollador», que
  muestra un aviso permanente.
- **Permisos**: subconjunto de Manifest V3; se describen en lenguaje claro y se muestran
  **antes** de instalar (RF-EXT-03). Una actualización que pide permisos nuevos queda pendiente
  hasta que el usuario acepta (RF-EXT-12).
- **Runtime aislado**: Jint (intérprete JS en C#), con límites de tiempo, memoria y recursión;
  una extensión que los supera se suspende (RF-EXT-06).
- **Red**: toda petición de una extensión pasa por `ExtensionNetworkGate`, que la deja salir por
  el túnel o la bloquea y la registra (RF-EXT-08). Sin permiso de red, no sale nada (PV-14).
- **Límites duros**: ninguna API de extensión puede desactivar el Escudo, cambiar el proxy ni
  leer valores reales del dispositivo (PV-15).

---

## 3. Modelo de amenazas

Activo a proteger: la **identidad y la actividad de navegación** de la persona usuaria frente a
sitios web, intermediarios de red y extensiones.

| Adversario | Capacidad | Mitigación en Ciron |
|---|---|---|
| Sitio web | Ejecuta JS, lee huella, pone cookies, intenta fugas WebRTC/DNS | Perfil uniforme (PV-06/07), WebRTC y DNS por el túnel (PV-02/03), contenedores aislados (PV-09) |
| Red / ISP | Observa el tráfico de salida | Tor/Arti; falla cerrado (PV-01/04/05); cero texto claro fuera del túnel (RI-COM-01) |
| Rastreadores | Scripts y dominios de terceros | Listas firmadas de bloqueo (PV-10) |
| Extensión maliciosa o comprometida | Corre JS, pide red, intenta tocar el Escudo | Permisos explícitos, runtime aislado, red solo por la puerta, sin acceso al Escudo (PV-14/15), firma Ed25519 (PV-16) |
| Atacante con el dispositivo apagado | Lee el almacenamiento local | AES-256 (SQLCipher), clave en el almacén de claves del sistema (RNF-SEG-01) |
| Cadena de suministro (catálogo/actualización) | Sirve un paquete falso | Firma Ed25519 del índice y de cada paquete, hash SHA-256 por paquete (RNF-SEG-02) |
| El propio Ciron | Podría filtrar datos de uso | Cero telemetría: sin SDK de terceros que llamen a internet (RNF-PRI-01) |

**Supuestos / fuera del modelo**: dispositivo con malware a nivel de sistema o root; ataques
físicos con el dispositivo desbloqueado; el propio Tor comprometido a gran escala; correlación de
tráfico por un adversario global.

---

## 4. Superficies de ataque

1. **Límite página ↔ extensión ↔ Ciron**: cada mensaje se valida por origen y permiso
   (RNF-SEG-04). Revisar `ExtensionRuntime` y la API `ciron.*`.
2. **Carga de paquetes `.cxt`**: verificación de firma y de contenido antes de instalar; probar
   firmas alteradas y manifiestos mal formados.
3. **Catálogo y actualización por el túnel**: descarga, verificación de firma del índice y del
   paquete, y revisión de permisos de la actualización.
4. **Configuración del proxy y arranque de Arti**: comprobar que no existe ninguna ruta directa
   y que un fallo del túnel bloquea la navegación.
5. **Inyección de scripts**: orden (perfil uniforme primero, extensiones después) y aislamiento
   del script de perfil.
6. **Almacenamiento cifrado y claves**: lectura del archivo sin clave; manejo de la clave en el
   almacén del sistema.
7. **Archivo de ajustes exportado** (`.cst`): AES-256-GCM con clave derivada por PBKDF2; probar
   contraseña incorrecta y archivo alterado.

---

## 5. Cómo compilar

Requisitos: .NET 10 SDK. Android necesita además el workload de Android y el NDK (en el
contenedor de desarrollo en la nube Android no compila; se verifica en GitHub Actions).

```
# Todo (incluye Android)
dotnet build Ciron.sln

# Solo núcleo + escritorio + pruebas (sin Android)
dotnet build Ciron.NoAndroid.slnf

# Android, depuración en dispositivo/emulador
dotnet build src/Ciron.Android -t:Run -f net10.0-android
```

El APK de prueba (Release firmado con clave de depuración) lo publica CI como artefacto
`ciron-apk-prueba`.

---

## 6. Cómo ejecutar la batería de pruebas de privacidad (PV)

La regla RNF-PRI-03 exige que **todas** las PV pasen para publicar una versión.

```
# PV automáticas en .NET (incluye PV-07, PV-08, PV-13, PV-14/15/16 y "sin telemetría")
dotnet test --solution Ciron.NoAndroid.slnf

# Solo la batería de fugas
dotnet test --project tests/Ciron.LeakTests

# PV que necesitan un Chromium real (PV-03 WebRTC, PV-06 huella, marcos, PV-15 contenido)
npm install --global playwright@1.63.0
export NODE_PATH="$(npm root --global)"
node tests/leak-pages/compare-fingerprint.mjs   # PV-06
node tests/leak-pages/check-frames.mjs
node tests/leak-pages/check-webrtc.mjs           # PV-03
node tests/leak-pages/check-extensions.mjs       # PV-15
```

Mapa de la batería (obligatorias, skill `ciron-pruebas-fugas`):

| | | | |
|---|---|---|---|
| PV-01 IP visible ≠ real | PV-05 fallo del túnel = bloqueo | PV-09 sin datos tras cerrar | PV-13 personalización no cambia huella |
| PV-02 sin fuga DNS | PV-06 huella uniforme entre equipos | PV-10 ≥ 9/10 rastreadores bloqueados | PV-14 extensión sin red bloqueada |
| PV-03 sin fuga WebRTC | PV-07 perfil coherente | PV-11 URL limpias al navegar/compartir | PV-15 extensión no toca el Escudo |
| PV-04 nada antes de "Activo" | PV-08 sin modelo ni paquete en encabezados | PV-12 QR 20/20 y cero peticiones | PV-16 firma alterada rechazada |

**PV que requieren dispositivo real** (pendientes de ejecutar en el teléfono, no automatizables
en la nube): PV-01, PV-02, PV-04, PV-05 (captura de tráfico del dispositivo), PV-10, PV-11, PV-12
en el aparato. Marcadas con `[Trait("Device","Android")]` cuando existen como prueba.

Verificación manual complementaria: Cover Your Tracks (EFF), BrowserLeaks, ipleak.net; registrar
en `docs/leak-reports/AAAA-MM-DD.md`.

---

## 7. Decisiones de seguridad y su justificación

| Decisión | Justificación | Nota |
|---|---|---|
| Arti como proceso hijo, no FFI (CA-07) | Aísla el fallo y la memoria de Tor del proceso de la app; más fácil de reiniciar en «Nueva identidad» | Decidido en Fase 0 |
| Falla cerrado, sin conexión directa | Una sola fuga anula la protección; se prefiere no navegar | Regla 2 del proyecto |
| HTTPS-only sin respaldo a HTTP en nivel Máximo | Lectura estricta de RF-NAV-03; evita degradar a texto claro | **Más estricto que RI-COM-02**; a confirmar con el equipo |
| Perfil uniforme inyectado antes que las extensiones | Una extensión no debe poder observar ni alterar la huella base | Regla 5 |
| Extensiones solo ven `Ed25519Verifier` del Escudo | Minimiza la superficie; ninguna API puede tocar red/proxy/valores reales | Regla 6, probado por PV-15 |
| AES-256-GCM + PBKDF2-SHA256 (210 000 it.) para el archivo de ajustes | Recomendación OWASP para SHA-256; protegido por contraseña del usuario, no por la clave del dispositivo (es portable) | RF-PER-08 |
| SQLCipher (AES-256) con clave en el almacén del sistema | Datos en reposo cifrados; la clave no vive en el archivo | RNF-SEG-01 |
| Firma Ed25519 de paquetes, listas y actualizaciones | Integridad y origen de todo lo que se instala o actualiza | RNF-SEG-02 |
| Análisis de dependencias en CI, falla con Críticas/Altas | Cadena de suministro | RNF-SEG-03 |
| Cero telemetría; sin SDK de terceros que llamen a internet | Privacidad por diseño | RNF-PRI-01, regla 4 |

---

## 8. Riesgos conocidos y limitaciones

- **Fugas de huella en Web Workers** (detectadas en Fase 0): corregidas (RF-ESC-09). La página
  envuelve `Worker`/`SharedWorker` e inyecta el perfil uniforme en el ámbito del worker antes del
  código del sitio (UA, plataforma, idioma(s), zona horaria UTC, WebGL y canvas/OffscreenCanvas);
  se re-inyecta en workers anidados. Verificado en PV-06 (compare-fingerprint.mjs). **Residual
  pendiente:** Service Workers (persisten y no admiten blob: en `register`) y el viewport de
  diseño/densidad CSS. Punto de atención para el auditor.
- **Cobertura de dispositivo**: las PV de red (IP/DNS/WebRTC de salida) se verifican con
  Chromium en CI y faltan ejecuciones con captura de tráfico en el teléfono real.
- **Catálogo y actualización**: el mecanismo está implementado pero el catálogo sigue
  `NotConfigured` (sin clave Ed25519 ni URL https publicadas), así que la cadena completa de
  actualización firmada no se ha ejercitado de extremo a extremo en producción.
- **Tabla geoip de Tor** no empaquetada todavía.
- **Dependencia de Avalonia.Android 12.2.1 vs AndroidX.WebKit**: fijada a 1.15.0.2 para no
  romper la restauración (NU1608); revisar al actualizar.
- **Borradores legales** (licencia, privacidad, términos) necesitan revisión de un abogado
  (RNF-LEG-02); no son parte de la auditoría de seguridad pero se entregan como contexto.
- **Revisión humana**: un agente de IA escribió gran parte del código; la responsabilidad del
  resultado es del equipo, y el Escudo y las extensiones deben pasar por esta auditoría externa
  antes de la versión estable.

---

## 9. Entregables para el auditor

- Este documento (`docs/auditoria/alcance.md`).
- El repositorio compilable (ver §5) y la batería PV ejecutable (ver §6).
- Informes por prompt en `docs/fase1/` y `docs/fase1_5/`, decisiones en `docs/decisiones/`, y la
  matriz de trazabilidad `docs/trazabilidad.csv` (requisito → prueba → commit).
- Claves **públicas** de firma (cuando el equipo las publique).
- Documentos fuente: `docs/Ciron_SRS.docx` y `docs/Ciron_Dossier_Tecnico.docx`.
