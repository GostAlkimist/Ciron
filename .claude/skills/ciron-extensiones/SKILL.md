---
name: ciron-extensiones
description: Usar al trabajar en el sistema de extensiones de Ciron: manifest.json (subconjunto de Manifest V3), firmas .cxt, permisos, runtime Jint, scripts de contenido y API ciron.*.
---
# Sistema de extensiones de Ciron
## Modelo
- Formato: subconjunto de WebExtensions Manifest V3 + bloque "ciron".
- Paquete .cxt = zip con manifest.json, scripts, recursos y firma Ed25519 (signature.json).
- API propia ciron.*; alias chrome.* solo para las funciones implementadas.
## Niveles de API
Nivel 1 (Fase 1): content_scripts, storage.local, runtime.sendMessage/onMessage,
declarativeNetRequest (bloquear/redirigir), action (popup), contextMenus.
Nivel 2 (Fase 2): tabs, scripting, alarms, notifications, downloads, storage.sync cifrado.
Todo lo que no esté en la lista: el manifiesto se rechaza con error claro.
## Validación del manifiesto
- Campos obligatorios: manifest_version 3, name, version, ciron.min_version.
- Rechazar permisos desconocidos, "<all_urls>" sin justificación y host_permissions vacíos
  cuando hay content_scripts.
## Ejecución
- Scripts de contenido: mundo aislado, inyectados después de uniform.js.
- Fondo: Jint con límites (tiempo por evento, memoria, profundidad de recursión). Al superarlos,
  suspender la extensión y notificar.
- Red de extensiones: solo con permiso y por el túnel del Escudo; registrar intentos bloqueados.
## Seguridad
- Cada mensaje entre página, contenido, fondo y popup se valida por origen y permiso.
- Ninguna API expone estado real del Escudo más allá del nivel activo.
- Modo desarrollador desactivado por defecto; con él activo, aviso permanente.
## Pruebas mínimas por cambio
Manifiesto válido/ inválido, firma válida/alterada, permiso denegado, PV-14, PV-15, y una de las
extensiones de ejemplo en samples/extensions/.
