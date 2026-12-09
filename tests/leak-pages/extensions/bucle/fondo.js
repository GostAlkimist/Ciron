ciron.runtime.onMessage.addListener(function (mensaje, remitente, responder) {
  if (mensaje === 'bucle') { for (;;) { } }
  responder('vivo');
});
