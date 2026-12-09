// Lectura plus: applies the reading settings chosen in the popup.
var temas = {
  claro: { fondo: '#fbfbf8', texto: '#1b1b1b', enlace: '#0b57d0' },
  sepia: { fondo: '#f4ecd8', texto: '#3b2f1e', enlace: '#7a4b12' },
  oscuro: { fondo: '#16161a', texto: '#e6e6e6', enlace: '#8ab4f8' }
};

function aplicar(ajustes) {
  if (!ajustes.activo) { return; }
  var tema = temas[ajustes.tema] || temas.claro;
  var hoja = new CSSStyleSheet();
  hoja.replaceSync(
    'html, body { background: ' + tema.fondo + ' !important; color: ' + tema.texto + ' !important; }' +
    'body { max-width: ' + ajustes.ancho + 'em !important; margin-left: auto !important; margin-right: auto !important;' +
    ' font-size: ' + ajustes.letra + '% !important; line-height: 1.6 !important; padding: 0 1em !important; }' +
    'p, li, blockquote, h1, h2, h3, h4, td, th, span, div { color: ' + tema.texto + ' !important; background-color: transparent !important; }' +
    'a { color: ' + tema.enlace + ' !important; }' +
    'img, video { max-width: 100% !important; height: auto !important; }' +
    'aside, nav, [role="complementary"], [class*="sidebar"], [class*="newsletter"] { display: none !important; }');
  document.adoptedStyleSheets = document.adoptedStyleSheets.concat([hoja]);
  document.documentElement.setAttribute('data-lectura-plus', ajustes.tema);
}

ciron.storage.local.get({ activo: false, letra: 115, ancho: 40, tema: 'claro' }).then(aplicar);
