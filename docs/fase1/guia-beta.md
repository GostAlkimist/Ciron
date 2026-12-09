# Guía de prueba para la beta (Fase 1)

Gracias por probar Ciron. Esto es una versión de prueba; cuéntanos qué falla.

## Instalación

1. Descarga el APK que te compartimos (artefacto `ciron-apk-prueba` de CI, o el APK que te enviemos).
2. En Android, permite instalar desde esta fuente cuando te lo pida.
3. Abre Ciron.

## Qué probar

1. **Arranque y Escudo**: al abrir, espera a que el indicador diga "Activo". Fíjate cuánto tarda y si
   el progreso avanza.
2. **Navegación**: abre varias páginas, usa atrás/adelante, abre y cierra pestañas (prueba muchas).
3. **Aislamiento**: inicia sesión en un sitio en una pestaña; en otra pestaña del mismo sitio no
   deberías estar identificado.
4. **QR y enlaces**: escanea un QR; comprueba que avisa de enlaces sospechosos o peligrosos.
5. **Descargas**: descarga un archivo normal y ábrelo; descarga un `.apk` y comprueba que avisa antes
   de abrirlo.
6. **Personalización**: cambia el tema, el buscador y los ajustes por sitio.
7. **Extensiones** (modo desarrollador): instala una de ejemplo y comprueba que puedes desactivarla.
8. **Borrar todo**: úsalo y confirma que no queda nada al reabrir.

## Qué contarnos

- Qué dispositivo y versión de Android usas.
- Qué paso falló y qué esperabas.
- Tiempo hasta "Activo" si lo notaste lento.
- Cualquier página que no cargara o se viera mal.

No necesitamos ningún dato tuyo: Ciron no recoge nada y nosotros tampoco.
