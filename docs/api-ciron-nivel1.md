# API de extensiones de Ciron, nivel 1

Requisitos: RF-EXT-05, RF-EXT-06, RF-EXT-07. Versión de la API: nivel 1 (Ciron 0.1).

Una extensión de Ciron es un subconjunto de WebExtensions Manifest V3 más un bloque `ciron`. La API
se llama `ciron.*`; `chrome.*` es un alias de lo mismo y solo de lo que aparece aquí. Lo que no
aparece no existe: un manifiesto que pide algo fuera de esta lista se rechaza con un mensaje claro.

Hay cinco ejemplos completos en `samples/extensions/`. Para probar uno en el teléfono: Menú →
Extensiones → Modo desarrollador → «Extensiones de ejemplo».

## 1. Manifiesto

```json
{
  "manifest_version": 3,
  "name": "Notas",
  "version": "1.0.0",
  "description": "Guarda notas y textos seleccionados.",
  "ciron": { "min_version": "0.1", "all_urls_reason": "Guarda el texto que selecciones en cualquier página." },
  "permissions": ["storage", "contextMenus"],
  "host_permissions": ["https://*/*"],
  "background": { "service_worker": "fondo.js" },
  "content_scripts": [
    { "matches": ["https://*.example.org/*"], "js": ["contenido.js"], "css": ["estilo.css"], "run_at": "document_end" }
  ],
  "action": { "default_title": "Notas", "default_popup": "popup.html" },
  "declarative_net_request": { "rule_resources": [ { "id": "reglas", "enabled": true, "path": "reglas.json" } ] }
}
```

| Campo | Obligatorio | Notas |
|---|---|---|
| `manifest_version` | sí | Siempre 3. |
| `name`, `version` | sí | |
| `ciron.min_version` | sí | Versión mínima de Ciron. |
| `ciron.all_urls_reason` | si pide todos los sitios | Se muestra al usuario antes de instalar. |
| `permissions` | no | Nivel 1: `storage`, `contextMenus`, `declarativeNetRequest`, `activeTab`, `network`. |
| `host_permissions` | si hay `content_scripts` | Solo `https`. Cada `matches` debe caber dentro. |
| `content_scripts` | no | Claves: `matches`, `js`, `css`, `run_at`. |
| `background.service_worker` | no | Un archivo `.js`. |
| `action` | no | `default_title`, `default_popup` (un `.html` del paquete). |
| `declarative_net_request.rule_resources` | no | Archivos `.json` con reglas estáticas. |

Al instalar, Ciron comprueba además que cada script sea un script completo en modo estricto y que
cada archivo de reglas sea una lista. Si no, el paquete no se instala y se dice qué archivo falla.

## 2. Dónde corre cada parte

| Parte | Dónde corre | Qué tiene |
|---|---|---|
| Script de fondo | Intérprete Jint, dentro de Ciron, sin página | `ciron.storage`, `ciron.runtime`, `ciron.contextMenus`, `ciron.declarativeNetRequest`, `console`, `fetch` |
| Script de contenido | En la página, en un ámbito propio | DOM de la página, `ciron.storage`, `ciron.runtime.sendMessage` |
| Popup | Página local de Ciron en una pestaña propia | `ciron.storage`, `ciron.runtime.sendMessage`, `ciron.runtime.getPageInfo` |

### Script de fondo

- Es JavaScript estándar (ES2023 aproximadamente) en modo estricto. No hay DOM, `window`,
  temporizadores, `eval` ni `new Function`.
- Funciona por eventos. Cada evento tiene límites: 2 segundos, 48 MB de memoria reservada, 200
  niveles de recursión y 5 millones de instrucciones. Si se supera uno, Ciron detiene la extensión,
  la desactiva y avisa al usuario (RF-EXT-06). El usuario puede volver a activarla.
- La zona horaria es UTC y la configuración regional es neutra: el script no conoce las del equipo.
- Se carga de nuevo cada vez que Ciron arranca. El estado que deba durar va en `storage.local`.

### Scripts de contenido

- Se ejecutan después del script del perfil uniforme del Escudo, según `matches` y `run_at`
  (`document_start`, `document_end`, `document_idle`; por defecto `document_idle`), solo en el
  marco principal.
- Corren en modo estricto y en un ámbito propio por extensión: las variables globales que crea la
  extensión (`window.x = …`, o `x = …`) no las ve la página ni otras extensiones, y lo que la
  extensión redefine en `navigator`, `screen` o `window` solo lo ve ella. Los objetos que el Escudo
  protege no se pueden redefinir (`Object.defineProperty(Navigator.prototype, …)` lanza un error).
- El DOM sí es compartido con la página, como en cualquier navegador: lo que la extensión cambia en
  el documento, la página lo puede ver.
- Los archivos `js` de una misma entrada comparten ámbito de función. Para compartir datos entre
  entradas distintas, usa `window.algo = …`.
- Los `css` se aplican como hojas de estilo del documento.
- Límites conocidos de este aislamiento: ver `docs/decisiones/P1.12-aislamiento-scripts.md`.

### Popup

- Es un archivo HTML del paquete. Ciron lo abre en una pestaña propia desde el menú.
- Solo puede usar archivos del paquete con rutas relativas en `<script src>` y
  `<link rel="stylesheet" href>`; Ciron los incluye dentro de la página. No puede cargar nada de
  la red: ni scripts, ni imágenes, ni `fetch`.

## 3. Referencia

Todas las funciones aceptan un callback final o, sin él, devuelven una promesa.

### `ciron.storage.local`

Necesita el permiso `storage`. Datos propios de la extensión, guardados cifrados en el equipo.
Máximo 5 MB por extensión; las claves, 256 caracteres. Se borran al desinstalar o con «Borrar todo».

| Función | Descripción |
|---|---|
| `get(claves?)` | `null` o nada: todo. Texto o lista de textos: esas claves. Objeto: esas claves con valores por defecto. |
| `set(objeto)` | Guarda cada miembro. Falla si se supera el máximo. |
| `remove(clave o lista)` | Borra. |
| `clear()` | Borra todo. |

### `ciron.runtime`

| Miembro | Dónde | Descripción |
|---|---|---|
| `id` | todas | Identificador de la extensión. |
| `getManifest()` | todas | `name`, `version`, `description`, `manifest_version`. |
| `sendMessage(mensaje)` | contenido, popup | Envía un valor JSON al script de fondo y devuelve su respuesta. Máximo 1 MB. |
| `onMessage.addListener(fn)` | fondo | `fn(mensaje, remitente, responder)`. Responde llamando a `responder(valor)`, devolviendo una promesa, o devolviendo `true` y llamando a `responder` más tarde (hasta 15 s). |
| `onInstalled.addListener(fn)` | fondo | `fn({ reason })` con `install`, `update` o `startup`. En Ciron se dispara en cada carga del script. |
| `onStartup.addListener(fn)` | fondo | Cada vez que se carga el script. |
| `getPageInfo()` | popup | Propio de Ciron. Devuelve `{ url, host, title }` de la página desde la que se abrió el popup, o `null` si la extensión no tiene permiso para ese sitio. |
| `lastError` | todas | Con callbacks, el error de la última llamada. |

`remitente` trae `id` y, si el mensaje viene de una página, `origin`, `url` y `tab.url` con el
origen de esa página (no la dirección completa).

Ciron comprueba cada mensaje: que venga del marco principal, de un sitio donde la extensión puede
actuar, y de una extensión activa. En el nivel 1 el fondo no puede iniciar mensajes hacia las páginas.

### `ciron.contextMenus`

Necesita el permiso `contextMenus`. Solo en el script de fondo. Las entradas aparecen en el menú
de Ciron (≡) para la página actual. Máximo 20 por extensión.

| Función | Descripción |
|---|---|
| `create({ id, title, contexts })` | `contexts`: `page` (por defecto), `selection`, `link`, `all`. Devuelve el `id`. |
| `update(id, { title, contexts })`, `remove(id)`, `removeAll()` | |
| `onClicked.addListener(fn)` | `fn(info, tab)`: `info.menuItemId`, `info.selectionText`, `info.pageUrl`; `tab.url`. |

`selectionText`, `pageUrl` y `tab.url` solo se entregan si la extensión tiene permiso para esa página.
Crea las entradas al cargar el script (nivel superior): no se guardan entre arranques.

### `ciron.declarativeNetRequest`

Necesita el permiso `declarativeNetRequest`. Reglas estáticas declaradas en el manifiesto; máximo
2000 por extensión. `getEnabledRulesets()` devuelve los identificadores activos.

```json
[
  { "id": 1, "priority": 1, "action": { "type": "block" },
    "condition": { "urlFilter": "||ads.example.com^", "resourceTypes": ["script", "image"] } },
  { "id": 2, "action": { "type": "redirect", "redirect": { "url": "https://nuevo.example.org/" } },
    "condition": { "urlFilter": "|https://viejo.example.org/|" } }
]
```

- Acciones: `block`, `allow`, `redirect` (con `redirect.url`).
- Condiciones: `urlFilter` (`||` dominio, `|` inicio o fin, `*` comodín, `^` separador),
  `requestDomains`, `excludedRequestDomains`, `initiatorDomains`, `excludedInitiatorDomains`,
  `resourceTypes` (Ciron solo distingue `main_frame` del resto).
- Una regla con una acción o condición fuera de esta lista se ignora.
- Las reglas solo pueden hacer a Ciron más estricto. `allow` únicamente anula las reglas de la misma
  extensión: nunca deja pasar algo que el Escudo bloquea. `redirect` solo actúa sobre la página
  (no sobre recursos), solo hacia `https` y solo entre sitios que la extensión declaró.

### `fetch(url, opciones)` (script de fondo)

Necesita el permiso `network`. Solo `https`, solo a sitios de `host_permissions`, y siempre por la
conexión protegida del Escudo; si no está lista, la petición falla. Sin cookies ni credenciales, sin
seguir redirecciones. Respuesta: `ok`, `status`, `statusText`, `url`, `headers.get()`, `text()`,
`json()`; cuerpo de hasta 2 MB. Cada intento rechazado queda registrado y el usuario lo ve en la
pantalla de extensiones (RF-EXT-08).

## 3.b API interna `ciron.links` (solo extensiones incluidas)

Solo para extensiones que son parte de Ciron y declaran el permiso interno `linkAnalysis` (el
detector de enlaces y QR, RF-QR-06). No está en el catálogo ni se concede en modo desarrollador.

- `ciron.links.inspect(texto)` → hechos sobre un enlace calculados en el equipo (`id` de cada
  hallazgo, mensaje y URL ya limpia). Sin salida a la red.
- `ciron.links.onCheck.addListener(fn)` → Ciron pide el veredicto antes de abrir un enlace o QR; la
  extensión devuelve el nivel, Ciron pone el texto y la URL. Ver `docs/decisiones/P1.13-api-ciron-links.md`.

## 4. Lo que una extensión no puede hacer

- Desactivar el Escudo, cambiar el proxy o la red, ni conocer su estado.
- Leer valores reales del equipo: en las páginas ve el perfil uniforme, igual que el sitio; en el
  fondo no hay datos del equipo.
- Cambiar lo que el sitio lee del perfil uniforme.
- Usar la red sin el permiso `network`, o fuera del túnel.
- Leer datos de otra extensión.

## 5. Herramienta para desarrollar

`tools/Ciron.ExtensionHost`:

```
dotnet run --project tools/Ciron.ExtensionHost -- check mi-extension/        # ¿la aceptaría Ciron?
dotnet run --project tools/Ciron.ExtensionHost -- pack mi-extension/ mi.cxt  # paquete sin firma
```

Un paquete sin firma solo se instala con el modo desarrollador. La firma del catálogo se hace
fuera de Ciron, con una clave que no está en el repositorio.
