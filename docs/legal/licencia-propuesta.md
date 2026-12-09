# CA-02 — Licencia de Ciron

Estado: **DECIDIDO — MPL 2.0** (2026-12-09, decisión de la persona). El archivo `LICENSE` en la
raíz del repositorio contiene el texto oficial de la Mozilla Public License 2.0. Falta solo la
revisión jurídica final antes de hacer público el repositorio (RNF-LEG-02). Abajo queda el
análisis que sustentó la decisión y el inventario de dependencias.

## Recomendación: MPL 2.0 (Mozilla Public License 2.0)

Razones:
- **Compatible con todas las dependencias** (ver inventario abajo): todas son permisivas
  (MIT, Apache-2.0, BSD-2/3). MPL 2.0 las admite sin fricción.
- **Copyleft por archivo**: obliga a compartir las mejoras de los archivos de Ciron, pero permite que
  extensiones y componentes de otros se combinen sin volverse MPL. Encaja con el sistema de
  extensiones de Ciron.
- Es la licencia del propio Firefox, un navegador; hay precedente claro para un navegador con WebView.

Alternativa: **GPLv3** si se prefiere copyleft fuerte (también es compatible con estas dependencias
permisivas). Descartada como predeterminada porque obligaría a que toda la app derivada fuera GPL,
lo que complica el ecosistema de extensiones y la publicación en algunas tiendas.

## Cómo se añade una vez aprobada

1. Colocar el texto canónico de la licencia elegida en `LICENSE` en la raíz
   (MPL 2.0: https://www.mozilla.org/MPL/2.0/; GPLv3: https://www.gnu.org/licenses/gpl-3.0.txt).
2. Añadir el encabezado de licencia a los archivos fuente si la licencia lo pide (MPL recomienda el
   encabezado corto de 3 líneas).
3. Declarar la licencia en los metadatos de F-Droid y en la ficha de la tienda.

No se incluye aquí el texto completo para no fijar una licencia antes de la decisión.

## Inventario de licencias (RNF-LEG-01)

El inventario detallado por dependencia está en `docs/versions.md`. Resumen:

| Dependencia | Licencia | ¿Compatible con MPL 2.0 / GPLv3? |
|---|---|---|
| Avalonia (y módulos) | MIT | Sí / Sí |
| CommunityToolkit.Mvvm | MIT | Sí / Sí |
| Microsoft.Extensions.DependencyInjection | MIT | Sí / Sí |
| Xamarin.AndroidX.* | Apache-2.0 | Sí / Sí |
| BouncyCastle.Cryptography | MIT | Sí / Sí |
| Microsoft.Data.Sqlite.Core | MIT | Sí / Sí |
| SQLite3MC.PCLRaw.bundle (SQLite + SQLite3 Multiple Ciphers) | MIT / dominio público | Sí / Sí |
| ZXing.Net | Apache-2.0 | Sí / Sí |
| Jint (+ Acornima) | BSD-2 / BSD-3 | Sí / Sí |
| Arti | MIT OR Apache-2.0 | Sí / Sí |

Conclusión: no hay ninguna dependencia copyleft ni incompatible. Tanto MPL 2.0 como GPLv3 son viables;
se recomienda MPL 2.0. El inventario se revisa en cada versión (criterio de aceptación RNF-LEG-01).
