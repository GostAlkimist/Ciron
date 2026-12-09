# Cierre de la Fase 1 de Ciron

Este informe recorre `docs/trazabilidad.csv` y comprueba, para cada requisito de **prioridad M con
fase 1**, su estado y su evidencia, siguiendo los criterios de aceptación de la sección 9.2 del SRS.

## Resumen

- **Implementación**: completa para todos los requisitos M de la Fase 1. Cada prompt tiene su informe
  en `docs/fase1/P1.x-informe.md` y sus decisiones en `docs/decisiones/`.
- **Verificación automática**: la batería de pruebas (unidad + CI, incluidas las pruebas de fugas en
  Chromium PV-03, PV-06, PV-15) está en verde: 508 pruebas. La compilación de Android y de escritorio
  y las pruebas pasan en CI.
- **Verificación en el equipo de referencia y en la beta**: es el paso que falta y que, por la propia
  sección 9.2, no se puede cerrar sin dispositivo ni beta. Queda recogido abajo y en el informe final.

## Criterios de la sección 9.2

| Criterio 9.2 | Estado |
|---|---|
| Todos los requisitos M de Fase 1 implementados y verificados en el equipo de referencia y en un equipo de gama media | Implementados y verificados por unidad/CI; **verificación en dispositivo pendiente** (requiere el teléfono) |
| 100 % de la batería PV superada (PV-01 y PV-02 en Estándar si Máximo pasa a Fase 1.5) | PV automatizables en verde (PV-03/06/15 en CI; PV-09/10/11/12/13/14/16 en unidad). **PV-01, PV-02, PV-07, PV-08 en el teléfono pendientes**; Tor (nivel Máximo) se verifica en Fase 1.5 |
| Metas RNF-REN-01 a 04 cumplidas o ajustadas | RNF-REN-04 cumplida; REN-01/02/03 pendientes de medir en el teléfono (ver `docs/rendimiento-fase1.md`) |
| Beta con ≥50 usuarios, SUS ≥70, ≥99 % de sesiones sin cierre | **Pendiente**: es la beta (RNF-USA-02, RNF-FIA-01) |
| Política de privacidad, términos de uso y documentación de la API nivel 1 publicados | API nivel 1 documentada (`docs/api-ciron-nivel1.md`); política y términos en borrador para revisión jurídica (`docs/legal/`) |

## Requisitos M de Fase 1: estado

**Verificados por unidad/CI** (con comprobación en el teléfono donde el criterio del SRS lo exige):
RI-UI-01, RI-UI-02, RI-UI-03, RI-UI-05, RI-HW-01, RI-HW-02, RI-COM-02, RI-COM-03, RI-COM-04,
RF-NAV-01, RF-NAV-02 (sin el gesto de adelante, ver desviaciones), RF-NAV-03, RF-NAV-04, RF-NAV-06,
RF-NAV-08, RF-PES-01, RF-PES-02, RF-PES-03, RF-ESC-01, RF-ESC-03, RF-ESC-04, RF-ESC-05, RF-ESC-06,
RF-ESC-08, RF-ESC-09, RF-ESC-10, RF-ESC-11, RF-ESC-13, RF-ESC-14, RF-ESC-15, RF-ESC-16, RF-ESC-17,
RF-ESC-18, RF-ESC-19, RF-QR-01, RF-QR-02, RF-QR-03, RF-QR-04, RF-PER-01, RF-PER-02, RF-PER-03,
RF-PER-04, RF-PER-05, RF-PER-07, RF-EXT-01..10, RF-FAV-01, RF-FAV-02, RF-FAV-03, RF-ACT-01, RF-ACT-02,
RNF-REN-04, RNF-SEG-01, RNF-SEG-02, RNF-SEG-03, RNF-SEG-04, RNF-PRI-01, RNF-PRI-02, RNF-PRI-03,
RNF-FIA-02, RNF-FIA-03, RNF-MAN-02, RNF-ENE-02, RNF-LEG-01.

**Verificación solo posible en el teléfono o en la beta** (implementados; criterio del SRS externo):
RNF-REN-01, RNF-REN-02, RNF-REN-03 (medición), RNF-USA-01, RNF-USA-03, RNF-USA-04 (uso/accesibilidad
en dispositivo y grupo focal), RNF-FIA-01 (beta), RNF-PRI-04 y RNF-LEG-02 (revisión jurídica),
RNF-MAN-03 (repositorio público al fijar la licencia), RNF-MAN-01 (medición de cobertura).

## Desviaciones y cambios respecto al SRS

- **RI-COM-02 / RF-NAV-03 (HTTP)**: Ciron carga **solo HTTPS** y no ofrece la opción de continuar en
  HTTP ni siquiera con confirmación (lectura estricta para el nivel Máximo). El SRS admite HTTP con
  confirmación fuera de Máximo. Es una decisión más estricta que el SRS, a favor de la privacidad;
  **a confirmar con la persona** (si se quiere permitir HTTP con confirmación en Estándar/Reducido).
- **RF-NAV-02 (gesto de adelante)**: "adelante" existe como botón; el **gesto** de adelante queda
  pendiente (no afecta a la función). A confirmar si se requiere el gesto para la Fase 1.

## Pasa a la Fase 1.5 (por fase del SRS)

- RF-ESC-02 y RI-COM-01: verificación de la **salida por Tor** con captura de tráfico (nivel Máximo).
- RF-ESC-07 (Nueva identidad), RF-ESC-20 (aviso de huella no uniforme): P1.5.1.
- RF-PER-08 (exportar/importar ajustes), RF-EXT-12 (autoactualización de extensiones): P1.5.2.
- RNF-SEG-05 (auditoría externa): P1.5.3 define el alcance.
- RNF-MAN-01 (cobertura ≥80 %): medir y publicar.

## Fases posteriores (fuera de Fase 1 por el SRS)

- RF-NAV-05 (buscar en la página, S), RF-PES-05 (restaurar sesión, C/2), RF-PER-09/10 (temas de la
  comunidad, perfiles, 2), RF-EXT-11 (API nivel 2, 2), RF-SIN-01..03 (sincronización, 3).

## Decisiones pendientes de la persona (bloquean el cierre formal)

1. Licencia (CA-02) y revisión jurídica de la política de privacidad y los términos (RNF-LEG-02, RNF-PRI-04).
2. Clave pública Ed25519 + URL para listas firmadas (RF-ESC-17) y para actualizaciones (RF-ACT-01).
3. Listas de bloqueo a usar (CA-04) y tabla de países para la IP visible (RF-ESC-18).
4. CA-01 (opción B del proxy global por sitio) y CA-05 (canal de distribución).
5. Clave de firma de versión como secretos de CI.
6. La verificación en el equipo de referencia y la beta (≥50 usuarios), que cierran la sección 9.2.
