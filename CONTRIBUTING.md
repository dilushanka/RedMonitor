# Contributing to RedMonitor

Thank you for your interest in contributing to RedMonitor!

## Development Setup

1. Install Windows 10 (1809+) or Windows 11 (x64) and the .NET 10 SDK (version specified in `global.json`).
2. Clone the repository and run:
   ```powershell
   dotnet restore RedMonitor.slnx
   dotnet build RedMonitor.slnx --no-restore
   dotnet test RedMonitor.slnx --no-build
   ```

## Coding Standards

- Follow `.editorconfig` formatting and C# nullable reference type conventions.
- Keep `RedMonitor.Core` free of platform-specific P/Invoke or UI dependencies.
- Never suppress compiler warnings without justification (`TreatWarningsAsErrors` is enabled).
- Add unit or integration tests for all new functionality.
- Never commit credentials, private keys, or signing certificates.
