---
name: ciron-ui-personalizacion
description: Usar al crear o modificar pantallas de Ciron en Avalonia, temas, ajustes de personalización, textos de interfaz (español/inglés) o accesibilidad.
---
# Interfaz, personalización y accesibilidad
## Interfaz
- Android: barra de direcciones abajo por defecto; objetivos táctiles >= 48 dp.
- Diseño adaptable: teléfono (< 600 dp), tableta, escritorio.
- El indicador del Escudo se distingue por icono y texto, no solo por color.
## Temas
- FluentTheme con variantes clara/oscura; acento en recursos dinámicos.
- Temas de la comunidad: solo diccionarios de recursos (colores, tamaños, fuentes incluidas).
  Rechazar cualquier archivo con código o referencias a ensamblados.
## Personalización segura
- Zoom y tamaño de texto: escalado de interfaz de Ciron; el perfil uniforme no cambia.
- Modo oscuro de páginas: oscurecer por encima; en nivel Máximo prefers-color-scheme = light.
- Idioma de interfaz independiente del Accept-Language enviado.
- Cada ajuste nuevo: añadir caso a la prueba PV-13.
## Textos
- Todos los textos en Resources/Strings.resx (es) y Strings.en.resx.
- Lenguaje simple, sin jerga: "Este sitio ve una IP de Alemania", no "exit node DE".
## Accesibilidad (WCAG 2.1 AA)
- Contraste >= 4,5:1; AutomationProperties.Name en controles; orden de foco lógico.
- Probar con TalkBack en Android y con teclado en escritorio.
