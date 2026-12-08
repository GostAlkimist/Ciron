---
name: ciron-revision-privacidad
description: Usar antes de dar por terminado un cambio o al revisar un pull request de Ciron, para comprobar privacidad, seguridad y cumplimiento de las reglas del proyecto.
---
# Revisión de privacidad y seguridad
Revisa el diff completo y responde cada punto con sí/no y evidencia.
## Privacidad
- [ ] ¿Se añade alguna llamada de red nueva? ¿Pasa por el túnel? ¿Está justificada en el SRS?
- [ ] ¿Algún log, excepción o informe incluye URL, IP, contenido de página o datos del usuario?
- [ ] ¿Se añade alguna dependencia? ¿Hace llamadas a internet o recolecta datos?
- [ ] ¿Algún cambio puede alterar la huella que ven los sitios? ¿Se actualizó PV-06/PV-13?
## Seguridad
- [ ] ¿Los datos nuevos persistentes van cifrados?
- [ ] ¿Las entradas externas (URL, QR, manifiestos, mensajes) se validan?
- [ ] ¿Hay rutas donde un error deje la navegación sin Escudo?
- [ ] ¿Se verifican firmas en todo lo descargado?
## Calidad
- [ ] Pruebas nuevas y existentes pasan; batería PV ejecutada si se tocó el Escudo o extensiones.
- [ ] Commit con IDs del SRS; trazabilidad actualizada.
Resultado: APROBADO, APROBADO CON CAMBIOS (lista) o RECHAZADO (motivo).
