# Distribución de la beta (CA-05, RNF-LEG-03)

Estado: **decisión de la persona** para el canal definitivo. Aquí va la preparación y las
recomendaciones.

## Canales

| Canal | Estado | Notas |
|---|---|---|
| APK directo | Listo | CI produce `ciron-apk-release` cuando están los secretos de firma; para la beta basta `ciron-apk-prueba` (firmado con clave de depuración). |
| F-Droid | Metadatos listos | `fastlane/metadata/android/` (en-US, es-ES). Falta la receta de compilación en fdroiddata y resolver la compilación de Arti (Rust) en los servidores de F-Droid (abajo). |
| Google Play | Pendiente de decisión | Requiere revisar las políticas de apps que enrutan tráfico (RNF-LEG-03). |

Recomendación para la beta: **APK directo** (el que ya instala la persona) y preparar F-Droid en
paralelo. Google Play se evalúa después por sus políticas de VPN/tráfico.

## Firma (claves fuera del repositorio)

- La clave de versión **no está en el repositorio ni al alcance del agente** (regla 9.2 de la guía).
- CI firma el APK de versión solo si existen los secretos de GitHub:
  `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`.
  Sin ellos, ese paso se salta y la beta usa el APK de prueba.
- Para crear la clave (una vez, la persona): `keytool -genkeypair -v -keystore ciron-release.keystore
  -alias ciron -keyalg RSA -keysize 4096 -validity 10000`. Guardar el keystore y las contraseñas
  fuera del repositorio y cargarlos como secretos (`base64 -w0 ciron-release.keystore` para el
  secreto del keystore).

## F-Droid: puntos a resolver

- **Arti (Rust)**: F-Droid compila desde el código; hay que darle una receta que compile Arti con el
  NDK (como hace nuestro CI) o declarar el binario como prebuilt permitido. Es el punto principal.
- **Sin dependencias no libres**: todas las dependencias son de código abierto (ver
  `docs/legal/licencia-propuesta.md`); no hay servicios propietarios de Google (sin GMS).
- **Licencia**: declarar la licencia definitiva (CA-02) en los metadatos.

## Google Play y tráfico enrutado (RNF-LEG-03)

Si se publica en Play, revisar antes del envío las políticas de apps que enrutan o anonimizan tráfico
(categoría VPN/privacidad): declaración de uso, política de privacidad enlazada (ver
`docs/legal/politica-privacidad.md`) y que el enrutado sea transparente para la persona. Decisión y
revisión previas al envío.
