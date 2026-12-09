# Ciron — instrucciones del proyecto para el agente

Ciron es el navegador open-source de Arcasoft. C# (.NET 10) + Avalonia 12.
Plataformas: Android (Fase 1, prioridad), Debian y Windows (Fase 2).
Documentos fuente: docs/Ciron_Dossier_Tecnico.docx y docs/Ciron_SRS.docx.
Los requisitos tienen ID (RF-xxx-NN, RNF-xxx-NN, RI-xxx-NN); úsalos siempre.

## Estructura
- src/Ciron.Core            pestañas, navegación, descargas
- src/Ciron.Engine          IBrowserEngine sobre NativeWebView
- src/Ciron.Shield          Escudo Espejo (Network, Fingerprint, Headers, Storage, Trackers, Qr)
- src/Ciron.Personalization temas, buscadores, ajustes por sitio
- src/Ciron.Extensions      cargador, firmas, permisos, API ciron.*, Jint
- src/Ciron.UI              vistas y ViewModels Avalonia (MVVM, CommunityToolkit.Mvvm)
- src/Ciron.Android         arranque Android (net10.0-android)
- src/Ciron.Desktop         arranque Debian/Windows (net10.0)
- tests/                    xUnit, Avalonia.Headless, Ciron.LeakTests

## Reglas que no se rompen
1. Ninguna vista ni ViewModel usa el control web directamente: todo pasa por IBrowserEngine.
2. El Escudo falla cerrado: si la red protegida no está lista o cae, NO se navega. Nunca hay
   paso automático a conexión directa.
3. Ninguna petición web sale antes de que el Escudo reporte "Activo".
4. Cero telemetría, analítica o identificadores persistentes. No añadas SDK de terceros que
   llamen a internet.
5. El script del perfil uniforme se inyecta primero; los scripts de extensiones, después.
6. Ninguna API de extensiones puede desactivar el Escudo, cambiar el proxy ni leer valores reales.
7. Todo dato persistente va cifrado (SQLCipher, clave en el almacén de claves del sistema).
8. Las listas, extensiones y actualizaciones se verifican con firma Ed25519.
9. La personalización nunca cambia lo que ven los sitios.

## Comandos
- Compilar todo:        dotnet build Ciron.sln
- Pruebas:              dotnet test
- Android (depurar):    dotnet build src/Ciron.Android -t:Run -f net10.0-android
- Escritorio:           dotnet run --project src/Ciron.Desktop

## Forma de trabajar
- Antes de programar, lee el requisito del SRS y la skill que corresponda.
- Cambios pequeños, con pruebas. Menciona los IDs de requisitos en el mensaje de commit.
- Si una API de un paquete no está clara, consulta su documentación o su código fuente; no
  inventes nombres de métodos.
- Si una decisión contradice el SRS, detente y pregunta.
- Interfaz y textos de usuario en español e inglés (archivos .resx). Código y comentarios en inglés
  o español, pero consistente por archivo.
