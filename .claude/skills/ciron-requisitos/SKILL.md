---
name: ciron-requisitos
description: Usar al iniciar o cerrar una tarea de Ciron para ubicar los requisitos del SRS, comprobar criterios de aceptación y actualizar la matriz de trazabilidad.
---
# Trazabilidad con el SRS
## Al empezar una tarea
1. Identifica los IDs del SRS afectados (RF, RNF, RI, CU, PV).
2. Copia sus criterios de aceptación en la descripción de la tarea o del PR.
3. Si la tarea no corresponde a ningún requisito, detente y pregunta si debe añadirse al SRS.
## Al terminar
1. Comprueba cada criterio de aceptación y anota cómo se verificó (prueba automática, manual,
   dispositivo).
2. Actualiza docs/trazabilidad.csv: ID, estado (pendiente/en curso/hecho/verificado), prueba,
   commit.
3. Si cambió un supuesto (SUP-xx) o se resolvió una cuestión abierta (CA-xx), registra la
   decisión en docs/decisiones/ con fecha y motivo.
## Estados válidos
pendiente -> en curso -> hecho -> verificado. Solo "verificado" cuenta para cerrar una fase.
