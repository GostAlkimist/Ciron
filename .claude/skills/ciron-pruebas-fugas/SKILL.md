---
name: ciron-pruebas-fugas
description: Usar para escribir, ejecutar o ampliar la batería de pruebas de privacidad de Ciron (PV-01 a PV-16): IP, DNS, WebRTC, huella, encabezados, persistencia, rastreadores, QR, extensiones.
---
# Batería de pruebas de fugas (PV)
## Dónde viven
- tests/Ciron.LeakTests: pruebas automáticas con un servidor de prueba local que registra
  encabezados, IP de origen, cookies y lo que reporta el JavaScript de la página.
- tests/leak-pages/: páginas HTML de prueba (huella, WebRTC, rastreadores, cookies).
## Pruebas obligatorias
PV-01 IP visible distinta de la real          PV-09 sin datos tras cerrar
PV-02 sin fuga de DNS                          PV-10 >= 9/10 rastreadores bloqueados
PV-03 sin fuga WebRTC                          PV-11 URL limpias al navegar y compartir
PV-04 nada antes de "Activo"                   PV-12 QR: 20/20 y cero peticiones
PV-05 falla del túnel = navegación bloqueada   PV-13 personalización no cambia huella
PV-06 huella uniforme entre equipos            PV-14 extensión sin permiso de red bloqueada
PV-07 perfil coherente                         PV-15 extensión no puede tocar el Escudo
PV-08 sin modelo ni paquete en encabezados     PV-16 firma alterada rechazada
## Cómo escribir una prueba
1. Nombre: PV<NN>_<Descripcion>.
2. Arrange: inicia Ciron (o el motor) con el perfil y nivel indicados.
3. Act: navega a la página de prueba local.
4. Assert: compara con el valor esperado del perfil publicado, nunca con valores "a ojo".
5. Si la prueba necesita dispositivo real, márcala [Trait("Device","Android")].
## Verificación manual complementaria
Cover Your Tracks (EFF), BrowserLeaks, ipleak.net. Registra fecha, versión de Ciron, versión de
WebView, equipo y resultado en docs/leak-reports/AAAA-MM-DD.md.
## Regla
Una versión no se publica si alguna PV falla (RNF-PRI-03).
