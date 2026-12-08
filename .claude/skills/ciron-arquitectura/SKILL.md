---
name: ciron-arquitectura
description: Usar al crear o mover código en la solución Ciron: estructura de proyectos, IBrowserEngine, MVVM con Avalonia, convenciones de nombres y de commits con IDs del SRS.
---
# Arquitectura y convenciones de Ciron
## Cuándo usarla
Al crear proyectos, clases, vistas o servicios nuevos, o al decidir dónde va un código.
## Capas y dependencias permitidas
- Ciron.UI -> Ciron.Core, Ciron.Personalization, Ciron.Extensions, Ciron.Shield (solo interfaces)
- Ciron.Core -> Ciron.Engine (IBrowserEngine), Ciron.Shield
- Ciron.Shield -> Ciron.Engine (solo interfaces)
- Ciron.Android / Ciron.Desktop -> todo; aquí viven las implementaciones de plataforma
- Prohibido: que Ciron.UI conozca NativeWebView, o que Core dependa de Android.
## IBrowserEngine
Toda capacidad nueva del motor (inyectar script, fijar user agent, interceptar petición, borrar
datos) se añade primero a IBrowserEngine y luego a cada implementación. Si una plataforma no
la soporta, la implementación lanza NotSupportedException y el Escudo decide (falla cerrado).
## MVVM
- ViewModels con CommunityToolkit.Mvvm ([ObservableProperty], [RelayCommand]).
- Sin lógica en code-behind salvo lo estrictamente visual.
- Servicios inyectados con Microsoft.Extensions.DependencyInjection.
## Nombres
- Interfaces con I; servicios terminan en Service; opciones en Options.
- Pruebas: <Clase>Tests, métodos Metodo_Condicion_Resultado.
## Commits
Formato: "<tipo>(<módulo>): <resumen> [RF-ESC-03, RNF-SEG-01]"
Tipos: feat, fix, test, docs, refactor, build.
## Lista de verificación
- [ ] El código está en el proyecto correcto según las dependencias permitidas.
- [ ] No hay referencias a tipos de plataforma fuera de Ciron.Android/Ciron.Desktop.
- [ ] Hay pruebas y pasan.
- [ ] El commit cita los IDs de requisitos.
