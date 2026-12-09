// Detector de enlaces y QR (RF-QR-02, RF-QR-03, RF-QR-06). Part of Ciron, loaded as an extension.
// ciron.links.inspect() gives the facts about a link, worked out on the device; this script is the
// policy: which finding makes a link safe, suspicious or dangerous. It has no network permission
// and never asks anything from a server (RF-QR-04).

// The level each finding gets on its own.
var niveles = {
  NotALink: 'suspicious',
  TooLong: 'suspicious',
  DangerousScheme: 'dangerous',
  MaliciousDomain: 'dangerous',
  UserInfo: 'dangerous',
  Lookalike: 'dangerous',
  MixedScript: 'dangerous',
  Punycode: 'suspicious',
  Shortener: 'suspicious',
  IpAddress: 'suspicious',
  Http: 'suspicious',
  UnusualPort: 'suspicious',
  TrackingRemoved: 'safe'
};
var orden = { safe: 0, suspicious: 1, dangerous: 2 };

ciron.links.onCheck.addListener(function (pedido) {
  var hechos = ciron.links.inspect(pedido.text);
  var nivel = 'safe';
  var motivos = [];
  hechos.findings.forEach(function (hallazgo) {
    // A finding this script does not know is treated with care, never ignored.
    var propio = niveles[hallazgo.id] || 'suspicious';
    if (orden[propio] > orden[nivel]) { nivel = propio; }
    motivos.push({ finding: hallazgo.id, level: propio });
  });
  return { level: nivel, reasons: motivos };
});
