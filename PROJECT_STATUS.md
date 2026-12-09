# PROJECT_STATUS — HelpDesk Remote Management

Última atualização: 2026-12-09

Arquitetura: [docs/remote-management/arquitetura.md](docs/remote-management/arquitetura.md) ·
Decisões: [docs/remote-management/decisoes.md](docs/remote-management/decisoes.md) ·
Agente: [agent/README.md](agent/README.md)

## Fase atual: 1 — Fundação (em andamento — NÃO concluída)

| # | Item | Status |
|---|---|---|
| 1 | Criar solução do Windows Agent | **Feito** — `agent/HelpDesk.Agent.slnx` (Core, Communication, Service, Tests) |
| 2 | Criar serviço Windows | **Feito** (host `UseWindowsService`, nome `JpHelpDeskAgent`) · instalação como serviço: pendente (instalador) |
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
| — | Instalador EXE (WiX 7) | **Pendente** — aguarda aceite da EULA OSMF pelo responsável (ADR-009) |

### Critérios de aceite da Fase 1

| Critério | Status |
|---|---|
| Instalador EXE funciona | Pendente (WiX 7 escolhido; aguardando aceite da EULA) |
| Serviço inicia automaticamente | Pendente (depende do instalador: tipo de início automático + recuperação) |
| Computador consegue se registrar | **Validado** — agente real nesta máquina (Windows 11 Pro 26H2) e testes de contrato |
| Backend reconhece o equipamento | **Validado** |
| Equipamento aparece na interface web | **Validado** — agente real aparece na tela Dispositivos (Edge, dados reais); ao parar o agente, a tela passa a Offline |
| Status online/offline funciona | **Validado** (testes + execução real) |
| Reconexão após interrupção de rede | **Validado** — API derrubada por 20 s, reconexão sozinha (1,2 s → 2,2 s → 4 s → 9,5 s) e logs do período entregues; falta repetir instalado como serviço |
| Credenciais individuais protegidas | **Validado em teste** (chave não exportável; token removido do disco; só hash/chave pública no servidor); falta conferir a chave de máquina instalada como serviço |

## Testes

| Suíte | Total | Situação |
|---|---|---|
| Backend (`dotnet test --solution backend/JpHelpDesk.slnx`) | 103 (76 originais + 22 Remote Management + 5 contrato com o agente real) | todos passando, 5 execuções seguidas |
| Agente (`dotnet test --solution agent/HelpDesk.Agent.slnx`) | 50 | 49 passando, 1 ignorado localmente (ACL exige administrador; roda no CI) |
| Frontend (`npx ng test --watch=false`) | 79 (58 originais + 21 da tela Dispositivos) | todos passando |

Testes de mutação: desligar o uso único do desafio, a checagem de revogação, a remoção do token do disco
ou a reconexão faz testes falharem. No frontend, liberar as ações de administrador para o técnico faz teste falhar.

CI: novo job `Windows Agent` (windows-latest: build, testes e publish self-contained win-x64 como artefato).

## Problemas conhecidos / pendências

- Runtime ASP.NET Core local 10.0.12 tem vulnerabilidade conhecida no SignalR — atualizar para 10.0.16+ (ADR-008).
- Sem `UseForwardedHeaders`: atrás do nginx, o IP registrado (auditoria, rate limit) é o do proxy. Corrigir antes de produção.
- Retenção de `LogsAgente` (ADR-006).
- Executável publicado tem 73 MB (self-contained, arquivo único). Avaliar compressão no instalador.
- O token de instalação consumido sem que o agente consiga gravar o estado (queda de energia exatamente nesse
  instante) exige um token novo — documentado, aceitável.
- Banco de desenvolvimento local: contém o dispositivo "DESKTOP-VF9B2T8" registrado na validação manual.

## Próximas etapas da Fase 1

1. Instalador WiX 7 (bundle EXE + MSI): serviço automático como LocalSystem, recuperação em falha, `agent.json`
   com URL/token, ACL da pasta, fonte do Event Log, desinstalação limpa (incluindo a chave).
2. Teste de aceite instalado como serviço nesta máquina (exige UAC): instalar, reiniciar, derrubar a rede, revogar.

## Próximas fases (bloqueadas até o aceite da Fase 1)

2 Inventário · 3 Terminal remoto · 4 Acesso remoto (WebRTC) · 5 Recursos RMM
