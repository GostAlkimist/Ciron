// A tiny dictionary, only to show messages between a page and the background script.
var pares = [
  ['hola', 'hello'], ['adiós', 'goodbye'], ['gracias', 'thank you'], ['por favor', 'please'], ['sí', 'yes'], ['no', 'no'],
  ['casa', 'house'], ['perro', 'dog'], ['gato', 'cat'], ['libro', 'book'], ['agua', 'water'], ['comida', 'food'], ['amigo', 'friend'],
  ['ciudad', 'city'], ['país', 'country'], ['mundo', 'world'], ['tiempo', 'time'], ['día', 'day'], ['noche', 'night'], ['año', 'year'],
  ['trabajo', 'work'], ['escuela', 'school'], ['familia', 'family'], ['niño', 'child'], ['mujer', 'woman'], ['hombre', 'man'],
  ['grande', 'big'], ['pequeño', 'small'], ['nuevo', 'new'], ['viejo', 'old'], ['bueno', 'good'], ['malo', 'bad'], ['rápido', 'fast'],
  ['lento', 'slow'], ['seguro', 'safe'], ['privado', 'private'], ['libre', 'free'], ['abierto', 'open'], ['cerrado', 'closed'],
  ['navegador', 'browser'], ['página', 'page'], ['enlace', 'link'], ['red', 'network'], ['escudo', 'shield'], ['espejo', 'mirror'],
  ['sigilo', 'stealth'], ['huella', 'fingerprint'], ['rastreador', 'tracker'], ['contraseña', 'password'], ['clave', 'key'],
  ['y', 'and'], ['o', 'or'], ['el', 'the'], ['la', 'the'], ['un', 'a'], ['una', 'a'], ['es', 'is'], ['de', 'of'], ['en', 'in'], ['con', 'with']
];
var aIngles = {};
var aEspanol = {};
pares.forEach(function (par) {
  aIngles[par[0]] = par[1];
  if (!aEspanol[par[1]]) { aEspanol[par[1]] = par[0]; }
});

function traducir(texto) {
  var palabras = String(texto || '').toLowerCase().match(/[a-záéíóúüñ]+/g) || [];
  var espanol = 0;
  var ingles = 0;
  palabras.forEach(function (p) { if (aIngles[p]) { espanol++; } if (aEspanol[p]) { ingles++; } });
  var tabla = espanol >= ingles ? aIngles : aEspanol;
  var conocidas = 0;
  var salida = palabras.map(function (p) { if (tabla[p]) { conocidas++; return tabla[p]; } return '[' + p + ']'; });
  return { texto: salida.join(' '), destino: espanol >= ingles ? 'en' : 'es', conocidas: conocidas, total: palabras.length };
}

ciron.runtime.onMessage.addListener(function (mensaje, remitente, responder) {
  if (mensaje && mensaje.op === 'traducir') {
    responder(traducir(String(mensaje.texto).slice(0, 300)));
  }
});
