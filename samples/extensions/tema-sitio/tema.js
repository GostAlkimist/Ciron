// Tema de sitio: applies the colours saved for this site.
var temas = {
  sepia: { fondo: '#f4ecd8', texto: '#3b2f1e', enlace: '#7a4b12' },
  oscuro: { fondo: '#121214', texto: '#e8e8e8', enlace: '#8ab4f8' },
  contraste: { fondo: '#000000', texto: '#ffffff', enlace: '#ffff00' }
};

ciron.storage.local.get({ sitios: {} }).then(function (datos) {
  var tema = temas[datos.sitios[location.hostname]];
  if (!tema) { return; }
  var hoja = new CSSStyleSheet();
  hoja.replaceSync(
    'html, body { background: ' + tema.fondo + ' !important; color: ' + tema.texto + ' !important; }' +
    'body * { background-color: transparent !important; color: ' + tema.texto + ' !important; border-color: ' + tema.texto + ' !important; }' +
    'a, a * { color: ' + tema.enlace + ' !important; }' +
    'input, textarea, select, button { background-color: ' + tema.fondo + ' !important; }');
  document.adoptedStyleSheets = document.adoptedStyleSheets.concat([hoja]);
});
