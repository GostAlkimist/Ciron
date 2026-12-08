---
name: ciron-android-build
description: Usar para compilar, ejecutar, depurar, firmar o empaquetar Ciron en Android (workload .NET Android, emulador, adb, APK, F-Droid, bibliotecas nativas como Arti).
---
# Compilar y depurar Ciron en Android
## Preparación
- dotnet workload install android
- SDK de Android con API 26 (mínima) y la API objetivo actual; emulador x86_64 y un teléfono real arm64.
- Variable ANDROID_HOME configurada.
## Comandos
- Compilar:      dotnet build src/Ciron.Android -f net10.0-android -c Debug
- Ejecutar:      dotnet build src/Ciron.Android -f net10.0-android -t:Run
- Logs:          adb logcat -s Ciron:V chromium:V *:E
- Release APK:   dotnet publish src/Ciron.Android -f net10.0-android -c Release
                 -p:AndroidPackageFormat=apk -p:AndroidKeyStore=true ... (claves fuera del repo)
## Bibliotecas nativas (Arti)
- Compila Arti para aarch64-linux-android y x86_64-linux-android (cargo + NDK).
- Copia los .so en src/Ciron.Android/libs/<abi>/ y decláralos como AndroidNativeLibrary.
- Fija la versión exacta de Arti en docs/versions.md.
## Manifiesto
Permisos permitidos: INTERNET, CAMERA (solo escáner), POST_NOTIFICATIONS (descargas).
Cualquier otro permiso requiere justificación con ID del SRS.
## Pruebas en dispositivo
- Equipo de referencia: Android 8+, 3 GB RAM. Mide arranque (RNF-REN-01) con
  adb shell am start -W.
- Prueba siempre en un teléfono real antes de cerrar una tarea del Escudo.
## Problemas frecuentes
- WebView desactualizado en el emulador: actualiza la imagen o usa una con Google Play.
- La app no ve el proxy: confirma PROXY_OVERRIDE y el callback de aplicado.
- Nunca subas el keystore ni contraseñas al repositorio.
