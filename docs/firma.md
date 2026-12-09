# Firma Ed25519 del proyecto y distribución de archivos firmados

Ciron verifica con firma Ed25519 todo lo que descarga: la lista de rastreadores, el índice del
catálogo de extensiones y el manifiesto de actualización (CLAUDE.md regla 8, RNF-SEG-02). La clave
**pública** vive en el código (`src/Ciron.Shield/Signing/CironTrust.cs`); la clave **privada** nunca
entra en el repositorio: se guarda como secreto y se usa con la herramienta `tools/Ciron.Sign`.

## 1. Generar el par de claves

```
dotnet run --project tools/Ciron.Sign -- keygen --out ciron-signing
```

Esto crea `ciron-signing.private.key` y `ciron-signing.public.key` (base64 en bruto, 32 bytes) e
imprime la clave pública. **Guarda `ciron-signing.private.key` fuera del repositorio** (gestor de
contraseñas y/o secreto de GitHub). Si se filtra, genera un par nuevo y rota la clave (paso 2).

> El par que viene embebido hoy en `CironTrust` lo generó el equipo de desarrollo durante la
> configuración. Para producción se recomienda **generar un par nuevo tú mismo** con el comando de
> arriba y reemplazar la clave pública, de modo que la clave privada real nunca haya salido de tu
> control.

## 2. Poner la clave pública en el código

Copia la clave pública (base64) en:

```
src/Ciron.Shield/Signing/CironTrust.cs  →  ProjectPublicKeyBase64
```

Si la dejas en cadena vacía, `IsConfigured` es falso y Ciron usa solo lo que trae de fábrica (no
descarga listas, catálogo ni actualizaciones). Las direcciones (`TrackerListUri`,
`ExtensionCatalogUri`, `UpdateManifestUri`) apuntan a los assets de la última *release* del
repositorio; cámbialas ahí si hospedas en otro sitio (debe ser `https`).

## 3. Firmar un archivo

```
# La clave privada se toma de la variable de entorno o de un archivo fuera del repo.
export CIRON_SIGNING_KEY="$(cat /ruta/segura/ciron-signing.private.key)"

dotnet run --project tools/Ciron.Sign -- sign trackers.txt
dotnet run --project tools/Ciron.Sign -- sign catalogo.json
dotnet run --project tools/Ciron.Sign -- sign actualizacion.json
```

Cada orden escribe `<archivo>.sig` (firma base64 de 64 bytes). Ciron descarga el archivo y su `.sig`
por el túnel y solo lo acepta si la firma es válida.

## 4. Publicar los archivos firmados

Sube cada archivo **y su `.sig`** como assets de la *release* `latest` del repositorio
(`https://github.com/GostAlkimist/Ciron/releases`). Nombres esperados por `CironTrust`:

| Contenido | Archivo | Firma |
|---|---|---|
| Lista de rastreadores | `trackers.txt` | `trackers.txt.sig` |
| Índice del catálogo | `catalogo.json` | `catalogo.json.sig` |
| Manifiesto de actualización | `actualizacion.json` | `actualizacion.json.sig` |

Mientras no existan, Ciron sigue funcionando con la lista de fábrica y sin catálogo (falla cerrado,
regla 2): no es un error.

## 5. Secretos de GitHub

Carga estos secretos en **Settings → Secrets and variables → Actions** del repositorio:

- `CIRON_SIGNING_KEY` — la clave privada Ed25519 (base64), para firmar en CI si se automatiza.
- Firma del APK (RNF-LEG-03, usada por el flujo de *release* en `.github/workflows/ci.yml`):
  - `ANDROID_KEYSTORE_BASE64` — el keystore `.jks` codificado en base64.
  - `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`.

Para crear el keystore del APK (una sola vez, en tu equipo, **no** en el repositorio):

```
keytool -genkeypair -v -keystore ciron-release.jks -alias ciron \
  -keyalg RSA -keysize 4096 -validity 10000
base64 -w0 ciron-release.jks   # pega el resultado en ANDROID_KEYSTORE_BASE64
```

Guarda el `.jks` y sus contraseñas en lugar seguro: si los pierdes no podrás publicar
actualizaciones del APK firmadas con la misma identidad.
