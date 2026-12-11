# Instruções de uso — ZWCadCollab

Guia passo a passo para instalar, configurar e usar o ZWCadCollab: edição colaborativa em tempo real no ZWCAD (ficheiros DWG de arquitetura) numa rede local (LAN), com o Dropbox como camada de persistência.

## 1. O que é

- **Pasta partilhada do Dropbox** guarda os DWG e o estado autoritativo (`_collab/locks.json`, `_collab/ops/`), com versionamento nativo de ficheiros.
- **Relay WebSocket na LAN** (`ZWCollab.Relay`) encaminha operações em tempo real entre clientes ZWCAD (não guarda estado).
- **Plugin C#** carregado no ZWCAD via `NETLOAD` espelha as edições locais como operações JSON identificadas por um `lid` estável (Guid em XData da entidade).

## 2. Requisitos

| Componente | Requisito |
|---|---|
| Sistema operativo | Windows |
| Compilação | .NET 8 SDK (o Developer Pack do .NET Framework 4.8 não é necessário — as reference assemblies vêm do NuGet) |
| ZWCAD | Instalado em cada estação de trabalho |
| Rede | LAN interna; o relay só deve ouvir na LAN |
| Persistência | Pasta de projeto partilhada no Dropbox com a subpasta `_collab/` |

## 3. Compilar a partir do código

```powershell
git clone https://github.com/jmartsdesign/ZWCadCollab.git
cd ZWCadCollab
.\build.ps1        # ou: pwsh ./build.ps1
```

Saídas em `artifacts/`:

- `artifacts/relay/ZWCollab.Relay.exe` — o relay (corre num PC da LAN)
- `artifacts/plugin/ZWCollab.Plugin.dll` — o plugin (carrega no ZWCAD)

Para compilar também o controlador COM opcional: `.\build.ps1 -BuildController`.

Sem ZWCAD instalado na máquina de build, o plugin compila na mesma:

```powershell
dotnet build src/ZWCollab.Plugin -c Release -o artifacts/plugin -p:UseZwcadNuGet=true
```

## 4. Usar os binários já compilados (release)

Em vez de compilar, transfira o ficheiro `zwcollab-v1.0.0-windows.zip` na página de [releases](https://github.com/jmartsdesign/ZWCadCollab/releases) e extraia-o. Depois siga os passos 5–7.

## 5. Configurar e iniciar o relay (um PC da LAN)

1. Defina a variável de ambiente `ZWCOLLAB_TOKEN` com um segredo partilhado, por exemplo:

   ```powershell
   [Environment]::SetEnvironmentVariable("ZWCOLLAB_TOKEN", "o-meu-token-secreto", "Machine")
   ```

2. (Opcional) Ajuste as variáveis de ambiente do relay:

   | Variável | Padrão | Significado |
   |---|---|---|
   | `ZWCOLLAB_URL` | `http://0.0.0.0:8765` | Endereço/porta de escuta |
   | `ZWCOLLAB_LOCK_TTL` | `30` | TTL (segundos) dos bloqueios por handle |
   | `ZWCOLLAB_SWEEP_MS` | `5000` | Intervalo do janitor que liberta bloqueios expirados |

3. Inicie o relay:

   ```powershell
   .\artifacts\relay\ZWCollab.Relay.exe
   ```

   Recomenda-se correr como serviço Windows (por exemplo via NSSM) para arrancar automaticamente e sobreviver a logoff.

> O relay não guarda estado: se reiniciar, os clientes reconectam automaticamente (backoff) e o estado reconstruído a partir do Dropbox.

## 6. Configurar cada estação de trabalho

1. Copie `config/relay.example.json` para `config/relay.json` e preencha:

   ```json
   {
     "url": "ws://192.168.1.10:8765",
     "token": "o-meu-token-secreto"
   }
   ```

   - `url`: `ws://<IP-do-relay>:8765` (endpoint WebSocket é `/ws`)
   - `token`: o mesmo valor de `ZWCOLLAB_TOKEN` do relay

2. Coloque o ficheiro `relay.json` junto do plugin (`artifacts/plugin/relay.json`) ou na pasta `config/` do repositório.

## 7. Carregar o plugin no ZWCAD

1. Abra o ZWCAD com o DWG do projeto (dentro da pasta partilhada do Dropbox).
2. Na linha de comandos: `NETLOAD` → selecione `artifacts/plugin/ZWCollab.Plugin.dll` → Abrir.
3. Ligue-se ao relay:

   ```text
   ZWCOLLAB CONNECT
   ```

   Deve aparecer `Connected to relay ws://...` na linha de comandos.

## 8. Comandos do ZWCOLLAB

Escreva na linha de comandos do ZWCAD:

| Comando | Efeito |
|---|---|
| `ZWCOLLAB STATUS` | Mostra o estado atual: documento, docId, bloqueio de ficheiro detido, ligação ao relay |
| `ZWCOLLAB LOCK` | Tenta adquirir o bloqueio de escrita do ficheiro (nível 1) |
| `ZWCOLLAB UNLOCK` | Liberta o bloqueio de ficheiro detido |
| `ZWCOLLAB CONNECT` | Liga ao relay usando `relay.json` |
| `ZWCOLLAB JOIN` | Entra na sala do documento atual e começa a receber/aplicar operações |

Fluxo típico numa sessão colaborativa:

```text
ZWCOLLAB CONNECT
ZWCOLLAB JOIN
ZWCOLLAB STATUS
```

## 9. Como funciona a colaboração

- **Nível 1 — bloqueio de ficheiro**: `_collab/locks.json` guarda o bloqueio ativo, com heartbeat a cada ~5 s e TTL de 15 s. Um único escritor por DWG; as permissões do Dropbox definem direitos de leitura/escrita. Se um utilizador fechar o ZWCAD sem `UNLOCK`, o bloqueio expira ao fim do TTL e outro pode adquiri-lo.
- **Nível 2 — bloqueios por handle + operações em tempo real**: ao selecionar entidades, o plugin bloqueia os handles correspondentes no relay (TTL configurável, renovado por heartbeat). As edições locais são enviadas como operações JSON ao relay, que as difunde pelos outros clientes da mesma sala de documento. Em paralelo, cada operação é anexada a `_collab/ops/<seq>-<máquina>.json` (nomes únicos, sem cópias em conflito), para que clientes offline as reproduzam ao reconectar.
- **Conflitos**: em edições concorrentes da mesma entidade, prevalece last-writer-wins por timestamp.

## 10. Verificação (dois ZWCAD)

Siga a checklist completa em [tests/checklist.md](../tests/checklist.md) e o passo a passo detalhado em [tests/runbook.md](../tests/runbook.md), incluindo bloqueio de ficheiro, operações em tempo real, bloqueios por handle, reconexão e robustez. Os testes automatizados do relay estão em `tests/ZWCollab.Relay.Tests`.

## 11. Resolução de problemas

| Sintoma | Causa provável | Solução |
|---|---|---|
| `relay.json not found` | O ficheiro não está junto do plugin nem em `config/` | Copie `config/relay.example.json` para `relay.json` e preencha `url` + `token` |
| `Relay unreachable ... Retry in Ns` | Relay parado ou IP/porta errados | Verifique se o relay corre no PC indicado e se a firewall da LAN permite a porta 8765 |
| Erro de autenticação (`auth`) | `token` do `relay.json` diferente de `ZWCOLLAB_TOKEN` | Alinhe os dois valores |
| `deny` ao bloquear um handle | Outro utilizador tem o handle bloqueado | Aguarde o TTL ou peça `UNLOCK` ao colega |
| Operações de um colega não chegam | Não fez `JOIN` na sala do documento | Corra `ZWCOLLAB JOIN` com o mesmo DWG aberto |
