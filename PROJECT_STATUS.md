# PROJECT_STATUS — HelpDesk Remote Management

Última atualização: 2026-12-09

Arquitetura: [docs/remote-management/arquitetura.md](docs/remote-management/arquitetura.md) ·
Decisões: [docs/remote-management/decisoes.md](docs/remote-management/decisoes.md) ·
Agente: [agent/README.md](agent/README.md)

## Fase atual: 2 — Inventário (**implementada e validada**; aguardando aceite)

| # | Item | Status |
|---|---|---|
| 1 | Hostname, domínio, sistema operacional | **Feito** (vindos da Fase 1, exibidos na aba Inventário) |
| 2 | Usuários conectados | **Feito** — sessões WTS (console/remota, ativa/desconectada) |
| 3 | IP e MAC | **Feito** — adaptadores ativos com IPv4/IPv6, gateways, velocidade |
| 4 | CPU, memória | **Feito** — WMI (`Win32_Processor`, `Win32_PhysicalMemory`) |
| 5 | Discos | **Feito** — físicos (`MSFT_PhysicalDisk`, recuo `Win32_DiskDrive`) e volumes com uso |
| 6 | Fabricante, modelo, número de série | **Feito** — `Win32_ComputerSystem`/`Win32_BIOS`, textos genéricos de firmware descartados |
| 7 | Programas instalados | **Feito** — chaves `Uninstall` do registro (máquina 64/32 bits e usuários), sem `Win32_Product` |
| 8 | Envio ao backend | **Feito** — REST com JWT de agente, só quando muda (hash), limite de 2 MB |
| 9 | Exibir no painel web | **Feito e validado** — aba "Inventário" no detalhe do dispositivo, filtro de programas, botão "Atualizar inventário agora" |

Decisões: ADR-013. Banco: 6 tabelas novas, migration `20261210001239_RemoteManagementFase2Inventario` (só criações).

### Validação da Fase 2

Teste de aceite com o agente **instalado como serviço** (script elevado, HTTPS real): **0 falhas**.
- Dados do inventário conferidos com WMI/SO desta máquina (fabricante, modelo, série, CPU, memória, discos, rede, programas).
- "Atualizar inventário agora" → dados novos na tela em ~1–2 s.
- Corpo normal → 204; corpo de 3 MB → 413 no Kestrel real.
- Tela conferida no Edge (desktop e celular 390 px): filtro, botão de atualizar, sem erros no console.
- Desinstalação ao final sem sobras.
## Fase 1 — Fundação (**aceita** em 2026-12-09)

| # | Item | Status |
|---|---|---|
| 1 | Criar solução do Windows Agent | **Feito** — `agent/HelpDesk.Agent.slnx` (Core, Communication, Service, Tests) |
| 2 | Criar serviço Windows | **Feito e validado** — `JpHelpDeskAgent`, LocalSystem, início automático, reinício em falha (instalado nesta máquina) |
| 3 | Configuração do servidor | **Feito** — `agent.json`, https obrigatório, http só localhost em desenvolvimento |
| 4 | Registro do computador | **Feito e validado** (testes + execução real nesta máquina) |
| 5 | Identidade individual por instalação | **Feito** — ECDSA P-256 no CNG, não exportável, chave de máquina |
| 6 | Autenticação | **Feito** — desafio-resposta, JWT de agente de 15 min |
| 7 | Comunicação WSS | **Feito** — SignalR só WebSocket (WSS com TLS); nginx com upgrade |
| 8 | Heartbeat | **Feito** — a cada 30 s + keep-alive 15 s / timeout 30 s |
| 9 | Reconexão automática | **Feito e validado** — espera exponencial 1→60 s com variação; queda real da API testada |
| 10 | Logs locais e remotos | **Feito** — arquivo diário, Event Log, envio de avisos/erros com fila durante quedas |
| 11 | Integrar registro ao backend atual | **Feito** |
| 12 | Tela de inventário no HelpDesk Web | **Feito e validado** — tela "Dispositivos" (lista, online/offline a cada 15 s, detalhes, logs do agente, auditoria, tokens de instalação, revogação) |
| — | Instalador EXE (WiX 7) | **Feito e validado** — `JpHelpDeskAgentSetup.exe` (Burn, tela pt-BR) + `JpHelpDeskAgent.msi`; ADR-009 e ADR-012 |

### Critérios de aceite da Fase 1

| Critério | Status |
|---|---|
| Instalador EXE funciona | **Validado** — instalação e desinstalação silenciosas nesta máquina; recusa endereço `http://` remoto e primeira instalação sem token, sem deixar sobras |
| Serviço inicia automaticamente | **Validado** — instalado com início automático e iniciado pelo instalador; processo morto → Windows reiniciou em ~61 s; computador reiniciado com o agente instalado → serviço subiu sozinho no boot e voltou Online 1 s depois de a API subir |
| Computador consegue se registrar | **Validado** — agente real nesta máquina (Windows 11 Pro 26H2) e testes de contrato |
| Backend reconhece o equipamento | **Validado** |
| Equipamento aparece na interface web | **Validado** — agente real aparece na tela Dispositivos (Edge, dados reais); ao parar o agente, a tela passa a Offline |
| Status online/offline funciona | **Validado** (testes + execução real) |
| Reconexão após interrupção de rede | **Validado** — API derrubada por 20 s, reconexão sozinha (1,2 s → 2,2 s → 4 s → 9,5 s) e logs do período entregues; repetido instalado como serviço (HTTPS/WSS real): reconectou 6 s após a API voltar |
| Credenciais individuais protegidas | **Validado** — instalado: chave no repositório da máquina e exportação falha; pasta só SYSTEM/Administradores; token fora do disco após o registro e ausente de 16 logs e do Visualizador de Eventos; servidor guarda só hash/chave pública |

## Testes

| Suíte | Total | Situação |
|---|---|---|
| Backend (`dotnet test --solution backend/JpHelpDesk.slnx`) | 118 (76 originais + 42 do Remote Management, 8 deles de contrato com o agente real) | todos passando, 8 execuções seguidas |
| Agente (`dotnet test --solution agent/HelpDesk.Agent.slnx`) | 98 | 97 passando, 1 ignorado localmente (ACL exige administrador; roda no CI) |
| Frontend (`npx ng test --watch=false`) | 90 (58 originais + 21 da tela Dispositivos + 11 do inventário) | todos passando |

Testes de mutação: desligar o uso único do desafio, a checagem de revogação, a remoção do token do disco
ou a reconexão faz testes falharem. No frontend, liberar as ações de administrador para o técnico faz teste falhar.
Fase 2: desligar a detecção de mudança (hash) faz teste falhar; no frontend, remover a condição de parada da espera
pelo inventário novo faz 2 testes falharem.

CI: job `Windows Agent` (windows-latest: build, testes e instalador WiX — EXE e MSI como artefatos).

Teste de aceite do instalador (script elevado, HTTPS real, nesta máquina): **0 falhas**. A primeira rodada encontrou
o token em texto puro no log do MSI (entrega pela tabela Registry) — corrigido trocando a forma de entrega (ADR-012).

## Problemas conhecidos / pendências

- Runtime ASP.NET Core local 10.0.12 tem vulnerabilidade conhecida no SignalR — atualizar para 10.0.16+ (ADR-008).
- Sem `UseForwardedHeaders`: atrás do nginx, o IP registrado (auditoria, rate limit) é o do proxy. Corrigir antes de produção.
- Retenção de `LogsAgente` (ADR-006).
- Executável publicado tem 73 MB (self-contained); o instalador comprimido tem 27 MB.
- Acentos da mensagem de recusa saem trocados no log do MSI (página de código do console) — cosmético.
- Instalador só x64 (ARM64 executa o x64 por emulação; pacote nativo ARM64 fica para depois).
- O token de instalação consumido sem que o agente consiga gravar o estado (queda de energia exatamente nesse
  instante) exige um token novo — documentado, aceitável.
- Banco de desenvolvimento local: registros "DESKTOP-VF9B2T8" das validações (os do teste do instalador ficaram revogados);
  os dispositivos de teste do aceite da Fase 2 foram removidos.
- O `TestServer` dos testes de integração não aplica `RequestSizeLimit`: o teste confere o atributo, e o 413 foi
  verificado no Kestrel real.
- Com a API no perfil `https`, o proxy do `ng serve` precisa apontar para `https://localhost:7258` (o perfil redireciona
  http→https e quebra o proxy padrão).
- Se o teste de aceite falhar no meio, o certificado é removido mas o agente fica instalado: rodar a etapa
  `desinstalar` antes de repetir.
- Inventário guarda só a coleta mais recente; histórico fica para a Fase 5 (ADR-013).
- A primeira tentativa do teste com reinício falhou: no boot, o `JpHelpDesk.Agent.exe` não existia mais (o agente
  tinha rodado e encerrado normalmente; o Defender não detectou nada). A causa provável é uma exclusão agendada para
  o boot deixada por uma rodada anterior do teste de aceite. Não foi comprovada, porque os logs daquela rodada já
  tinham sido apagados. Cinco ciclos de instalar/desinstalar com o serviço online não reproduziram o problema, e a
  segunda tentativa, partindo de uma máquina limpa, passou. O teste de reinício agora confere antes do boot que
  nenhuma exclusão pendente atinge o agente. Se o sintoma voltar, inspecionar `PendingFileRenameOperations` logo
  após a desinstalação.

## Próximas etapas

1. Declarar a Fase 2 aceita (responsável do projeto).

## Próximas fases (cada uma depende do aceite da anterior)

3 Terminal remoto · 4 Acesso remoto (WebRTC) · 5 Recursos RMM
