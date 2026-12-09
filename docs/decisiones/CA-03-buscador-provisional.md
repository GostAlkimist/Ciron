# CA-03: buscador por defecto (provisional)

- Estado: **provisional**, pendiente de decisión de la persona responsable (SRS Anexo B, CA-03).
- Fecha: 2026-12-09 (P1.1).

## Qué se hizo

Para poder cumplir RF-NAV-01 ("clima cali" abre una búsqueda) hace falta un buscador configurado.
Mientras CA-03 siga abierta, el código usa `SearchEngine.ProvisionalDefault`:
DuckDuckGo, plantilla `https://duckduckgo.com/?q=%s`.

## Por qué este valor provisional

- No exige cuenta ni clave de API y funciona a través de Tor sin bloquear con CAPTCHA de forma habitual.
- Solo es una plantilla de URL: no se añade ningún SDK ni se llama a ningún servicio fuera de la
  navegación que pide el usuario (regla 4 de CLAUDE.md).

## Cómo se cambia

Es un único valor en `src/Ciron.Core/Navigation/SearchEngine.cs`. La plantilla debe ser https y
contener `%s` (`SearchEngine.IsValidTemplate`). La elección de buscador por el usuario llega con
RF-PER (P1.6); esta decisión solo fija el valor inicial.

## Notas de P1.1 relacionadas con el SRS

- RF-NAV-03: toda dirección http (escrita, enlazada o por redirección) se pide por https y ningún recurso http sale en claro. No hay vuelta automática
  a http si el sitio no admite https: se muestra la página de error propia. Es la lectura estricta
  del nivel Máximo; un posible "permitir http en este sitio" corresponde a los niveles por sitio (P1.5).
- RF-NAV-02: atrás funciona con botón y con el gesto del sistema; adelante, recargar y detener
  funcionan con botón. El gesto de "adelante" no existe en Android como gesto del sistema y queda
  pendiente de diseño en la interfaz (P1.7).
