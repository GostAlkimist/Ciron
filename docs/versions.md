# Versiones fijadas

Dependencias nativas o externas cuya versión exacta se fija aquí (skill ciron-android-build).

| Componente | Versión | Origen | Licencia | Uso |
|---|---|---|---|---|
| Arti | 2.9.0 (crates.io, `cargo install --locked`) | https://crates.io/crates/arti | MIT OR Apache-2.0 | Nivel Máximo: Tor como proceso con proxy SOCKS5 en 127.0.0.1 (P0.3, CA-07) |
| BouncyCastle.Cryptography | 2.7.0 (NuGet) | https://www.nuget.org/packages/BouncyCastle.Cryptography | MIT | Verificación de firmas Ed25519 de listas, extensiones y actualizaciones (RF-ESC-17, RI-COM-03). Código gestionado, sin llamadas de red |
| Avalonia.Headless | 12.2.1 (NuGet) | https://www.nuget.org/packages/Avalonia.Headless | MIT | Solo pruebas: carga la interfaz real sin pantalla (tests/Ciron.UI.Tests). No se distribuye con la app |
| Microsoft.Data.Sqlite.Core | 11.0.1 (NuGet) | https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core | MIT | Acceso a la base local. Sin llamadas de red |
| SQLite3MC.PCLRaw.bundle | 2.7.1 (NuGet; SQLite 3.54.1) | https://utelle.github.io/SQLite3MultipleCiphers/ | MIT | Cifrado de la base local con el esquema SQLCipher (AES-256), RNF-SEG-01. Código nativo, sin llamadas de red; mantenido por el autor de SQLite3 Multiple Ciphers |
| ZXing.Net | 0.16.11 (NuGet) | https://www.nuget.org/packages/ZXing.Net | Apache-2.0 | Lectura de códigos QR en el equipo (RF-QR-01). Código gestionado, sin llamadas de red; mantenido (publicación de 2025) |
| Jint | 4.18.2 (NuGet) | https://www.nuget.org/packages/Jint | BSD-2-Clause | Intérprete de JavaScript para los scripts de fondo de las extensiones (RF-EXT-06). Código gestionado, sin llamadas de red; depende de Acornima 1.9.1 (BSD-3-Clause), el analizador de JavaScript; con publicaciones frecuentes |
| Xamarin.AndroidX.WebKit | 1.15.0.2 | NuGet | Apache-2.0 | ProxyController, scripts al inicio del documento, WebViewAssetLoader |

## Arti: cómo se compila

- Lo compila CI (job `arti` de `.github/workflows/ci.yml`) para `aarch64-linux-android` y
  `x86_64-linux-android` con el NDK del ejecutor de GitHub y API mínima 26.
- Funciones: `tokio,rustls-ring,static-sqlite,compression,vanguards,onion-service-client`, sin las
  funciones por defecto. Se excluyen a propósito `native-tls` (OpenSSL no existe en Android),
  `metrics`, `opentelemetry`, `rpc`, `pt-client` y `bridge-client` (puentes: fase posterior, SUP-05).
- Perfil: LTO, `opt-level = "s"`, `codegen-units = 1`, `strip`, `panic = "abort"`, para cumplir
  RNF-REN-05.
- El binario se copia como `src/Ciron.Android/libs/<abi>/libarti.so` (no se sube al repositorio) y
  el resumen del job registra su tamaño y su SHA-256.
