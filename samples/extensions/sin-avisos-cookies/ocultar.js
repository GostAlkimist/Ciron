// Many consent notices lock the scroll of the page; give it back once the notice is hidden.
var clases = ['didomi-popup-open', 'sp-message-open', 'cookie-consent-open', 'modal-open-cookie', 'ot-overflow-hidden', 'qc-cmp2-open'];

function liberar() {
  [document.documentElement, document.body].forEach(function (nodo) {
    if (!nodo) { return; }
    clases.forEach(function (clase) { nodo.classList.remove(clase); });
    if (nodo.style.overflow === 'hidden') { nodo.style.overflow = ''; }
    if (nodo.style.position === 'fixed') { nodo.style.position = ''; }
  });
}

liberar();
setTimeout(liberar, 1500);
setTimeout(liberar, 4000);
