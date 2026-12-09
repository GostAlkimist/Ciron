---
name: ciron-escudo
description: Usar en cualquier cambio del Escudo Espejo de Ciron (red, Tor/Arti, proxy, DNS, WebRTC, perfil uniforme, encabezados, contenedores, rastreadores) o que pueda afectar la privacidad.
---
# Escudo Espejo: reglas de implementación
## Principios
1. Falla cerrado: ante cualquier duda o error, no navegar.
2. Uniformidad, no aleatoriedad: todos los usuarios de Ciron de una plataforma presentan el
   mismo perfil. El ruido de canvas/WebGL/audio usa una semilla por sesión, nunca por visita.
3. Coherencia: User-Agent, plataforma, pantalla, zona horaria e idioma deben ser consistentes
   entre sí y con el perfil publicado en src/Ciron.Shield/Fingerprint/profiles/.
4. Nada sale antes de "Activo" (RF-ESC-01).
## Estados del Escudo
Inactivo -> Conectando -> Activo; cualquier error -> Bloqueado (la UI muestra el motivo).
Solo Activo permite navegar. Implementa la máquina de estados en ShieldStateMachine y cubre
cada transición con pruebas.
## Android
- Proxy: AndroidX WebKit ProxyController, global para la app. Verifica primero
  WebViewFeature.PROXY_OVERRIDE. Solo regla socks5://127.0.0.1:<puerto>, sin salida directa.
  Espera el callback de aplicado antes de pasar a Activo.
- Si falta PROXY_OVERRIDE: estado Bloqueado con mensaje para actualizar Android System WebView.
- Revisa X-Requested-With y Client Hints; documenta el resultado de las pruebas.
## Perfil uniforme
- Script en src/Ciron.Shield/Fingerprint/uniform.js, inyectado al inicio del documento y en
  todos los marcos.
- Define propiedades en los prototipos (Navigator.prototype, Screen.prototype) y conserva
  toString nativo para no delatar la sobrescritura más de lo necesario.
- Cualquier valor nuevo se añade también al archivo de perfil y a la prueba PV-06/PV-07.
## Contenedores y almacenamiento
Cada pestaña tiene su contenedor. Al cerrar la app: borrar cookies, caché, almacenamiento web,
service workers y bases IndexedDB.
## Prohibido
- Registrar URL visitadas en logs (usa el dominio solo en modo depuración y nunca en release).
- Llamar a servicios externos para analizar URL o QR.
- Exponer al resto de la app la IP real o los valores reales del dispositivo.
## Antes de terminar
- [ ] Ejecuta la skill ciron-pruebas-fugas y adjunta el resultado.
- [ ] Actualiza la tabla de pruebas si añadiste una superficie nueva.
