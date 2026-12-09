# Rendimiento de la Fase 1

Metas del SRS (equipo de referencia) y cómo se comprueban. Las metas que dependen del hardware se
miden en el teléfono; aquí quedan el método, la instrumentación y los resultados que sí se pueden
comprobar de forma automática.

## Metas y estado

| ID | Meta | Cómo se comprueba | Estado |
|----|------|-------------------|--------|
| RNF-REN-01 | Arranque en frío hasta la barra de direcciones usable ≤ 2 s (sin esperar a Tor) | Cronómetro en el teléfono; la interfaz y la barra se muestran antes de que el Escudo esté activo | Pendiente de medir en el teléfono |
| RNF-REN-02 | Tiempo hasta Escudo activo en Máximo, mediana ≤ 15 s en 4G; progreso visible cada ≤ 1 s | `ShieldController.TimeToActive` mide el tiempo; la máquina de estados publica el progreso | Instrumentado; mediana pendiente de medir en 4G |
| RNF-REN-03 | Memoria con 5 pestañas ≤ 350 MB | Perfil de memoria de Android Studio con 5 sitios comunes | Pendiente de medir en el teléfono |
| RNF-REN-04 | Sobrecarga del filtrado de rastreadores ≤ 1 ms de mediana por consulta | `TrackerOverheadTests`: 200 000 consultas sobre una lista de 10 000 dominios | **Cumplido** (muy por debajo de 1 ms; búsqueda por tabla/sufijo) |
| RNF-REN-05 | APK ≤ 40 MB por arquitectura, Arti incluido | Tamaño del artefacto de CI por ABI (arm64-v8a, x86_64) | Pendiente de medir sobre el APK de CI |
| RNF-USA-03 | Interfaz conforme a WCAG 2.1 AA (contraste ≥ 4,5:1; TalkBack y teclado) | Escáner de accesibilidad de Android + TalkBack; revisión de contraste | Nombres, tamaños mínimos (48 dp) y foco cuidados en el código; auditoría en el teléfono pendiente |
| RNF-ENE-01 | Batería comparable al navegador del sistema (≤ 15 % en Estándar; Máximo medido) | Herramientas de batería de Android en un recorrido de prueba | Pendiente de medir en el teléfono |
| RNF-ENE-02 | Sin trabajo en segundo plano al no estar en uso | No hay temporizadores ni sondeos; todo es por eventos. Arti se detiene al cerrar. Comprobación con las herramientas de batería tras cerrar | Diseño por eventos; comprobación en el teléfono pendiente |

## Notas de diseño que ayudan al rendimiento y la batería

- **Arranque**: la interfaz no espera a Tor. La barra de direcciones es usable mientras el Escudo se
  conecta; la navegación se retiene hasta "Activo" (RF-ESC-01), pero la interfaz no se bloquea.
- **Sin trabajo en segundo plano** (RNF-ENE-02): Ciron no tiene temporizadores de sondeo. La
  actualización de listas es semanal y solo al arrancar o a petición. No hay servicios en primer
  plano ni tareas programadas. Arti es un proceso hijo que se detiene al cerrar Ciron.
- **Filtrado de rastreadores** (RNF-REN-04): la lista se consulta con una tabla de dominios y
  coincidencia por sufijo, sin expresiones regulares por petición. Medido muy por debajo de 1 ms.
- **Accesibilidad** (RNF-USA-03): cada control interactivo tiene `AutomationProperties.Name`, área
  táctil mínima de 48 dp y descripción; los textos están en español e inglés. El contraste y el
  recorrido con TalkBack se auditan en el teléfono.

## Pendiente de medir en el teléfono (para el informe final)

1. Arranque en frío hasta la barra (RNF-REN-01).
2. Mediana del tiempo hasta "Activo" en 4G y que el progreso avance cada segundo (RNF-REN-02).
3. Memoria con 5 pestañas (RNF-REN-03).
4. Tamaño del APK por arquitectura desde el artefacto de CI (RNF-REN-05).
5. Escáner de accesibilidad + TalkBack; contraste (RNF-USA-03).
6. Batería frente al navegador del sistema; sin actividad tras cerrar (RNF-ENE-01, RNF-ENE-02).
