ATDigital Report
===============

Source repository: https://github.com/dinhkhacquoc2004/ATDigital-Report

Windows desktop reporting and a web report server for PostgreSQL data.
The desktop application runs the reporting engine locally and queries MEAS
directly. It includes six VPL bay dashboards, configurable chart intervals,
half-hour detail tables, Excel export, event annotations and scheduled export.

Build requirements
------------------
Windows x64, .NET 10 SDK. Inno Setup 6 is needed to create the Windows installer.
PostgreSQL credentials are configured on the workstation, never in source code.

Build all projects:
  dotnet build "Projects/ATDigital Report.sln"

Create the self-contained Windows app and installer:
  powershell -NoProfile -ExecutionPolicy Bypass -File build/publish-atdigital-report.ps1 -BuildInstaller

Output:
  %LOCALAPPDATA%\ATDigital Report\publish\ATDigital Report.exe
  %LOCALAPPDATA%\ATDigital Report\installer\ATDigital-Report-Setup.exe

Run the web server:
  dotnet run --project Projects/ATDigital.Report.WebServer --urls http://127.0.0.1:5080

Publish the web server:
  dotnet publish Projects/ATDigital.Report.WebServer -c Release -o artifacts/web

Run desktop integration checks with the supplied MEAS sample database configured:
  "ATDigital Report.exe" --verify --out verification

Project layout
--------------
Projects/ATDigital.Report.Desktop       Main Windows application.
Projects/ATDigital.Report.WebServer     ASP.NET Core web report server.
Projects/ATDigital.Report.WebViewer     Optional desktop viewer for a web URL.
Projects/ATDigital.Report.Designer      Report Designer.
Projects/ATDigital.Report.ServerManager Server and data source administration.
Projects/ATDigital.Report.Runner        Command-line report renderer.
Projects/ATDigital.Report.TaskScheduler Scheduled report runner.
Repository/Reports/VPL                 The two VPL report definitions.

See ATDigital-Report-Guide.txt for installation and use.

Attribution and compatibility
-----------------------------
ATDigital Report is based on the MIT-licensed Seal Report engine by Ariacom.
Original copyright notices and third-party licenses are retained. Engine
namespaces, library assembly names and the .srex/.scfx formats remain compatible
with existing report definitions. See LICENSE and THIRD-PARTY-NOTICES.md.

Only source code and required application assets belong in GitHub. Database
dumps, credentials, generated reports, build directories, IDE state and
coding-assistant prompts/instructions are excluded.

Validation on Windows, 2026-11-17
-------------------------------
Clean source build: 0 errors, 0 warnings.
Unit/integration tests: 170 passed, 0 failed.
Desktop MEAS verification: 32 checks passed, including empty charts and Excel.
Tests use temporary fixtures and require no AI provider credentials or bundled
prompt files. The MEAS verification requires a configured sample database.
