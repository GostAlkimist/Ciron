// Shows a "Traducir" button when there is selected text and asks the background script for the translation.
var boton = null;
var burbuja = null;

function quitar(nodo) { if (nodo && nodo.parentNode) { nodo.parentNode.removeChild(nodo); } }

function mostrarBurbuja(resultado) {
  quitar(boton); boton = null;
  quitar(burbuja);
  burbuja = document.createElement('div');
  burbuja.className = 'ciron-traductor-burbuja';
  burbuja.setAttribute('role', 'status');
  burbuja.textContent = resultado && resultado.total > 0
    ? resultado.texto + '  (' + resultado.conocidas + ' de ' + resultado.total + ' palabras conocidas)'
    : 'No hay nada que traducir.';
  burbuja.addEventListener('click', function () { quitar(burbuja); burbuja = null; });
  document.documentElement.appendChild(burbuja);
}

function alSeleccionar() {
  var texto = String(window.getSelection ? window.getSelection() : '').trim();
  if (!texto || texto.length > 300) { quitar(boton); boton = null; return; }
  if (!boton) {
    boton = document.createElement('button');
    boton.type = 'button';
    boton.className = 'ciron-traductor-boton';
    boton.textContent = 'Traducir la selección (prueba)';
    document.documentElement.appendChild(boton);
  }
  boton.onclick = function () {
    ciron.runtime.sendMessage({ op: 'traducir', texto: texto }).then(mostrarBurbuja, function () { mostrarBurbuja(null); });
  };
}

document.addEventListener('selectionchange', alSeleccionar);
