var lista = document.getElementById('lista');
var vacio = document.getElementById('vacio');
var texto = document.getElementById('texto');

function pintar(notas) {
  notas = notas || [];
  lista.textContent = '';
  vacio.hidden = notas.length > 0;
  notas.forEach(function (nota) {
    var item = document.createElement('li');
    var parrafo = document.createElement('p');
    parrafo.textContent = nota.texto;
    var detalle = document.createElement('small');
    detalle.textContent = new Date(nota.fecha).toLocaleString() + (nota.origen ? ' · ' + nota.origen : '');
    var borrar = document.createElement('button');
    borrar.type = 'button';
    borrar.textContent = 'Borrar';
    borrar.setAttribute('aria-label', 'Borrar la nota: ' + nota.texto.slice(0, 40));
    borrar.addEventListener('click', function () { ciron.runtime.sendMessage({ op: 'borrar', id: nota.id }).then(pintar); });
    item.appendChild(parrafo);
    item.appendChild(detalle);
    item.appendChild(borrar);
    lista.appendChild(item);
  });
}

document.getElementById('nueva').addEventListener('submit', function (evento) {
  evento.preventDefault();
  if (!texto.value.trim()) { return; }
  ciron.runtime.sendMessage({ op: 'agregar', texto: texto.value }).then(function (notas) { texto.value = ''; pintar(notas); });
});

ciron.runtime.sendMessage({ op: 'listar' }).then(pintar);
