# Ciron

Navegador open-source de Arcasoft, centrado en la privacidad. C# (.NET 10) + Avalonia 12.
Android primero (Fase 1); Debian y Windows en la Fase 2.

- Requisitos: [docs/Ciron_SRS.docx](docs/Ciron_SRS.docx) · Plan técnico: [docs/Ciron_Dossier_Tecnico.docx](docs/Ciron_Dossier_Tecnico.docx)
- Trazabilidad: [docs/trazabilidad.csv](docs/trazabilidad.csv)
- Instrucciones para el agente: [CLAUDE.md](CLAUDE.md) y skills en `.claude/skills/`

## Requisitos de compilación

- .NET 10 SDK
- Para Android: `dotnet workload install android`, JDK 17 o 21 y el SDK de Android (API 26 mínima)

## Comandos

```bash
# Toda la solución (incluye Android)
dotnet build Ciron.sln

# Todo menos Android (útil sin el SDK de Android)
dotnet build Ciron.NoAndroid.slnf

# Pruebas
dotnet test --solution Ciron.NoAndroid.slnf

# Escritorio (Debian/Windows)
dotnet run --project src/Ciron.Desktop

# Android: compilar e instalar en el emulador o teléfono conectado
dotnet build src/Ciron.Android -t:Run -f net10.0-android
```

## Licencia

Pendiente de decisión (SRS, Anexo B, CA-02).
