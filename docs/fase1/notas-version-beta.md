# Ciron — Notas de la versión (beta de la Fase 1)

Primera versión de prueba para Android. No es una versión publicable.

## Novedades

- **Navegación** con pestañas aisladas, historial efímero y páginas de error propias. Ciron es
  **siempre privado** (equivalente a incógnito permanente): no hay un modo "normal" aparte.
- **Pantalla de privacidad**: al dejar Ciron en segundo plano, la vista en "Recientes" se oculta y
  no se permiten capturas ni grabación de pantalla (Android FLAG_SECURE).
- **Escudo Espejo**: red por Tor (nivel Máximo), Estándar y Reducido; huella uniforme; encabezados de
  privacidad; contenedores por pestaña; bloqueo de rastreadores. Falla cerrado: si el Escudo no está
  activo, no se navega.
- **Personalización**: temas, buscador, ajustes por sitio, ahorro de datos, oscurecer páginas, modo
  lectura. La personalización nunca cambia lo que ven los sitios.
- **Almacenamiento cifrado** de favoritos, historial (desactivado por defecto) y ajustes; "Borrar
  todo".
- **Extensiones**: carga, firmas, permisos, motor de fondo y API nivel 1; cinco extensiones de
  ejemplo (modo desarrollador).
- **Detector de enlaces y QR** como extensión interna, desactivable.
- **Descargas** por el túnel, con aviso antes de abrir instaladores (.apk, .exe, .deb).
- **Aviso** si el WebView del sistema está desactualizado, con enlace para actualizarlo.

## Conocido / pendiente

- Rendimiento y batería: medición en el equipo de referencia pendiente (ver
  `docs/rendimiento-fase1.md`).
- Licencia (CA-02), política de privacidad y términos de uso: borradores listos, pendientes de
  decisión y revisión jurídica.
- Firma de versión y canal de distribución: ver `docs/distribucion-fase1.md`.
