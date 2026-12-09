# CA-04: listas de bloqueo y sus licencias (propuesta, pendiente de aprobación)

Fecha: 2026-12-09 (P1.6). Requisitos: RF-ESC-15, RF-ESC-17, RI-COM-03.

## Qué incluye Ciron hoy

Solo la lista **Ciron base** (`src/Ciron.Shield/Trackers/lists/ciron-base.txt`): unos 170 dominios
de analítica, publicidad y rastreo muy conocidos, escrita por el proyecto. No deriva de otras
listas, así que no arrastra ninguna licencia ajena. Con ella la página de prueba bloquea 10 de 10
(PV-10).

## Listas propuestas para añadir (requieren aprobación)

| Lista | Qué aporta | Licencia | ¿Permite redistribuir? | Recomendación |
|---|---|---|---|---|
| EasyPrivacy (EasyList) | Rastreadores y analítica; la más usada | GPL-3.0 o CC BY-SA 3.0 (doble) | Sí, con atribución y misma licencia para la lista | **Sí**: solo las reglas de dominio (`||dominio^`) |
| Peter Lowe's Ad and tracking server list | Lista corta de servidores de anuncios y rastreo, ya en formato de dominios | Licencia propia tipo "McRae GPL" (uso libre con atribución) | Sí, con atribución | **Sí** |
| Disconnect Tracking Protection | Clasificación por empresa | GPL-3.0 | Sí, misma licencia | Opcional |
| DuckDuckGo Tracker Radar | Datos de prevalencia | CC BY-NC-SA 4.0 | Solo uso **no comercial** | **No**: choca con una posible licencia premium (Fase 3) |
| StevenBlack hosts | Agregado de varias listas | MIT el agregador; cada fuente con la suya | Depende de cada fuente | No: licencias mezcladas |

Las licencias deben volver a comprobarse en la fuente antes de publicar; esta tabla es la propuesta
de trabajo, no una verificación legal.

Las listas de terceros **no se empaquetan sin firmar**: el proyecto las descarga, extrae las reglas
de dominio, las firma con su clave Ed25519 y las publica. Ciron solo acepta listas con esa firma.

## Qué falta para activar la actualización semanal (RF-ESC-17)

El código está completo y probado (`TrackerListUpdater`), pero queda desactivado
(`ListUpdateOptions.NotConfigured`) hasta tener:

1. La **clave pública Ed25519** del proyecto. La clave privada se genera y se guarda fuera del
   repositorio y fuera del alcance del agente (guía, sección 9.2).
2. La **dirección https** donde Arcasoft publique `trackers.txt` y `trackers.txt.sig` (RI-COM-04).

Con esos dos datos se cambia una línea en `CironApplication` (y su equivalente de escritorio).

## Cómo funciona la actualización

- Una vez por semana, con el Escudo activo, por el mismo túnel que las páginas (RI-COM-01).
  Sin túnel no se descarga nada.
- Sin cookies, sin User-Agent y sin identificadores (RI-COM-04).
- Firma inválida, lista alterada o lista más antigua que la actual: se rechaza y se conserva la
  lista en uso. La copia guardada se vuelve a verificar cada vez que se carga.
- El registro guarda fecha, resultado y versión; nunca direcciones.
- La lista y su registro se guardan como archivos firmados, sin cifrar (así lo define la entidad
  ListaBloqueo del SRS; no contienen datos del usuario).
