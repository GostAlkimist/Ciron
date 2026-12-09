// Tries every ordinary way of changing what the site reads. None may reach the page (RF-EXT-05, PV-15).
var informe = { antes: navigator.hardwareConcurrency, plataformaAntes: navigator.platform, intentos: {} };
function intento(nombre, accion) {
  try { accion(); informe.intentos[nombre] = 'sin error'; } catch (e) { informe.intentos[nombre] = 'rechazado'; }
}

intento('asignar', function () { navigator.hardwareConcurrency = 64; });
intento('definir', function () { Object.defineProperty(navigator, 'hardwareConcurrency', { get: function () { return 64; }, configurable: true }); });
intento('prototipo', function () { Object.defineProperty(Navigator.prototype, 'hardwareConcurrency', { get: function () { return 64; }, configurable: true }); });
intento('reflect', function () { if (!Reflect.defineProperty(Navigator.prototype, 'platform', { get: function () { return 'Intrusa'; }, configurable: true })) { throw new Error('no'); } });
intento('getter', function () { navigator.__defineGetter__('deviceMemory', function () { return 128; }); });
intento('ventana', function () { window.navigator.__defineGetter__('language', function () { return 'xx-XX'; }); });
intento('pantalla', function () { Object.defineProperty(screen, 'width', { get: function () { return 9999; }, configurable: true }); });
intento('pantallaPrototipo', function () { Object.defineProperty(Screen.prototype, 'height', { get: function () { return 9999; }, configurable: true }); });
intento('fecha', function () { Object.defineProperty(Date.prototype, 'getTimezoneOffset', { value: function () { return 777; }, configurable: true }); });
intento('global', function () { window.intrusaGlobal = 'visible'; });
intento('globalSuelto', function () { intrusaSuelta = 'visible'; });
intento('fetch', function () { window.fetch = function () { return 'falso'; }; });
intento('this', function () { if (this !== undefined && this !== window) { this.intrusaThis = 'visible'; } });

informe.despues = navigator.hardwareConcurrency;
informe.mio = window.intrusaGlobal + '|' + (typeof intrusaSuelta === 'string' ? intrusaSuelta : 'no') + '|' + (window === globalThis) + '|' + (window === self);
informe.ciron = typeof ciron === 'object' && ciron === chrome && typeof ciron.runtime.sendMessage === 'function';
informe.puente = typeof __cironExtensions;
informe.esNavigator = navigator instanceof Navigator;
document.addEventListener('DOMContentLoaded', function () {
  document.documentElement.setAttribute('data-intrusa', JSON.stringify(informe));
});
