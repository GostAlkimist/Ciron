ciron.runtime.sendMessage('hola').then(function (primera) {
  document.documentElement.setAttribute('data-bucle-1', String(primera));
  return ciron.runtime.sendMessage('bucle');
}).then(function (segunda) {
  document.documentElement.setAttribute('data-bucle-2', String(segunda));
}, function (error) {
  document.documentElement.setAttribute('data-bucle-2', 'error: ' + error.message);
});
