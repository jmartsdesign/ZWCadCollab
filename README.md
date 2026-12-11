# ZWCadCollab

Collaborative editing for ZWCAD (architectural DWG work) on an internal LAN, with Dropbox as the persistence layer.

Inspired by [OpenCollaborationPlatform/CollaborativeFC](https://github.com/OpenCollaborationPlatform/CollaborativeFC) (FreeCAD add-on for concurrent document editing), adapted from P2P/WAMP to a LAN client-server model:

- **Dropbox shared folder** holds the DWGs and the authoritative state (`_collab/locks.json`, `_collab/ops/`), with native file versioning.
- **A lightweight WebSocket relay on the LAN** forwards real-time operations between ZWCAD clients (it stores no state).
- **A C# plugin** loaded into ZWCAD via `NETLOAD` mirrors local edits as JSON operations keyed by a stable `lid` (Guid stored in entity XData).

## Components

| Path | Description |
|---|---|
| `src/ZWCollab.Relay` | .NET 8 WebSocket relay (rooms per document, per-handle lock registry with janitor, LAN-only) |
| `src/ZWCollab.Plugin` | .NET Framework 4.8 class library loaded in ZWCAD with `NETLOAD`; command `ZWCOLLAB` |
| `src/ZWCollab.Controller` | Optional external COM controller (NetOffice) that locks/unlocks handles on selection change |
| `build.ps1` | Builds relay + plugin into `artifacts/` (`-BuildController` adds the optional COM controller) |
| `tests/checklist.md` | Two-ZWCAD test checklist |

## Quick start

1. `pwsh ./build.ps1`
2. On a LAN host, run `artifacts/relay/ZWCollab.Relay.exe` with env var `ZWCOLLAB_TOKEN` set (e.g. as a Windows service via NSSM).
3. On each workstation, put `config/relay.json` (`{ "url": "ws://192.168.1.10:8765", "token": "..." }`) next to the plugin.
4. In ZWCAD: `NETLOAD` → select `artifacts/plugin/ZWCollab.Plugin.dll`, then `ZWCOLLAB CONNECT`.

## Collaboration model

- **Level 1**: file-level lock via `_collab/locks.json` (heartbeat every 5 s, TTL 15 s, session token anti-lost-update). One writer per DWG; Dropbox permissions map to read/write rights.
- **Level 2**: per-handle locks + real-time ops through the relay; ops are also appended to `_collab/ops/<seq>-<machine>.json` (unique names, no conflicted copies) so offline clients can replay on reconnect.

See `tests/checklist.md` for the full verification checklist.

## Instruções em Português (PT)

Edição colaborativa no ZWCAD (ficheiros DWG de arquitetura) numa rede local interna (LAN), usando o Dropbox como camada de persistência.

📖 Guia completo passo a passo: [docs/INSTRUCOES.md](docs/INSTRUCOES.md)

### Início rápido (compilar a partir do código)

Requisitos: Windows com **.NET 8 SDK** instalado. Não é preciso o Developer Pack do .NET Framework 4.8 — as reference assemblies vêm do pacote NuGet.

1. Clone o repositório e entre na pasta:
   ```powershell
   git clone https://github.com/jmartsdesign/ZWCadCollab.git
   cd ZWCadCollab
   ```
2. Compile o relay e o plugin:
   ```powershell
   .\build.ps1
   ```
   (se tiver o PowerShell 7 instalado, pode usar `pwsh ./build.ps1`; se o PC não tiver o ZWCAD instalado, use `dotnet build src/ZWCollab.Plugin -c Release -o artifacts/plugin -p:UseZwcadNuGet=true`)
3. Num PC da LAN, corra `artifacts/relay/ZWCollab.Relay.exe` com a variável de ambiente `ZWCOLLAB_TOKEN` definida (por exemplo como serviço Windows via NSSM).
4. Em cada estação de trabalho, coloque `config/relay.json` (`{ "url": "ws://192.168.1.10:8765", "token": "..." }`) junto do plugin.
5. No ZWCAD: `NETLOAD` → selecione `artifacts/plugin/ZWCollab.Plugin.dll` → `ZWCOLLAB CONNECT`.

### Usar os binários já compilados (release)

Em vez de compilar, baixe o ficheiro `zwcollab-v1.0.0-windows.zip` na página de [releases](https://github.com/jmartsdesign/ZWCadCollab/releases) e siga os passos 3–5 acima com os ficheiros extraídos.

### Componentes

| Caminho | Descrição |
|---|---|
| `src/ZWCollab.Relay` | Relay WebSocket .NET 8 (salas por documento, registo de bloqueios por handle, só LAN) |
| `src/ZWCollab.Plugin` | Biblioteca .NET Framework 4.8 carregada no ZWCAD via `NETLOAD`; comando `ZWCOLLAB` |
| `src/ZWCollab.Controller` | Controlador COM externo opcional (compilar apenas com `-BuildController`) |
| `build.ps1` | Compila relay + plugin para `artifacts/` |
| `tests/checklist.md` | Checklist de testes com dois ZWCAD |
