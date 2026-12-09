// Notas: keeps a list of notes in storage.local. Nothing leaves the device.
var MAXIMO = 500;

ciron.contextMenus.create({ id: 'seleccion', title: 'Guardar la selección en Notas', contexts: ['selection'] });
ciron.contextMenus.create({ id: 'pagina', title: 'Guardar esta página en Notas', contexts: ['page'] });

function leer() {
  return ciron.storage.local.get({ notas: [], siguiente: 1 });
}

function agregar(texto, origen) {
  texto = String(texto || '').trim().slice(0, 5000);
  if (!texto) { return Promise.resolve(null); }
  return leer().then(function (datos) {
    var nota = { id: datos.siguiente, texto: texto, origen: origen || '', fecha: new Date().toISOString() };
    var notas = [nota].concat(datos.notas).slice(0, MAXIMO);
    return ciron.storage.local.set({ notas: notas, siguiente: datos.siguiente + 1 }).then(function () { return nota; });
  });
}

ciron.contextMenus.onClicked.addListener(function (info, tab) {
  if (info.menuItemId === 'seleccion') {
    agregar(info.selectionText, info.pageUrl);
  } else if (info.menuItemId === 'pagina' && info.pageUrl) {
    agregar(info.pageUrl, info.pageUrl);
  }
});

ciron.runtime.onMessage.addListener(function (mensaje) {
  if (!mensaje || typeof mensaje.op !== 'string') { return undefined; }
  if (mensaje.op === 'listar') {
    return leer().then(function (datos) { return datos.notas; });
  }
  if (mensaje.op === 'agregar') {
    return agregar(mensaje.texto, '').then(function () { return leer(); }).then(function (datos) { return datos.notas; });
  }
  if (mensaje.op === 'borrar') {
    return leer().then(function (datos) {
      var notas = datos.notas.filter(function (n) { return n.id !== mensaje.id; });
      return ciron.storage.local.set({ notas: notas }).then(function () { return notas; });
    });
  }
  return undefined;
});
