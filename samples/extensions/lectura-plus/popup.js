var campos = { activo: document.getElementById('activo'), letra: document.getElementById('letra'), ancho: document.getElementById('ancho'), tema: document.getElementById('tema') };
var estado = document.getElementById('estado');

function mostrar(ajustes) {
  campos.activo.checked = ajustes.activo;
  campos.letra.value = ajustes.letra;
  campos.ancho.value = ajustes.ancho;
  campos.tema.value = ajustes.tema;
  document.getElementById('letraValor').textContent = ajustes.letra + ' %';
  document.getElementById('anchoValor').textContent = ajustes.ancho;
}

function guardar() {
  var ajustes = { activo: campos.activo.checked, letra: Number(campos.letra.value), ancho: Number(campos.ancho.value), tema: campos.tema.value };
  mostrar(ajustes);
  ciron.storage.local.set(ajustes).then(function () { estado.textContent = 'Guardado. Vuelve a cargar la página para verlo.'; });
}

Object.keys(campos).forEach(function (nombre) { campos[nombre].addEventListener('change', guardar); });
ciron.storage.local.get({ activo: false, letra: 115, ancho: 40, tema: 'claro' }).then(mostrar);
