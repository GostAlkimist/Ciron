var sitio = document.getElementById('sitio');
var opciones = document.getElementById('opciones');
var estado = document.getElementById('estado');

ciron.runtime.getPageInfo().then(function (pagina) {
  if (!pagina || !pagina.host) {
    sitio.textContent = 'Abre este panel desde la página del sitio que quieras cambiar.';
    return;
  }
  sitio.textContent = 'Sitio: ' + pagina.host;
  opciones.hidden = false;
  ciron.storage.local.get({ sitios: {} }).then(function (datos) {
    var actual = datos.sitios[pagina.host] || '';
    Array.prototype.forEach.call(document.querySelectorAll('input[name="tema"]'), function (radio) {
      radio.checked = radio.value === actual;
      radio.addEventListener('change', function () {
        if (radio.value) { datos.sitios[pagina.host] = radio.value; } else { delete datos.sitios[pagina.host]; }
        ciron.storage.local.set({ sitios: datos.sitios }).then(function () { estado.textContent = 'Guardado. Vuelve a cargar la página para verlo.'; });
      });
    });
  });
});
