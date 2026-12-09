# PROJECT_STATUS — HelpDesk Remote Management

Última atualização: 2026-12-09

Arquitetura: [docs/remote-management/arquitetura.md](docs/remote-management/arquitetura.md) ·
Decisões: [docs/remote-management/decisoes.md](docs/remote-management/decisoes.md)

## Fase atual: 1 — Fundação (em andamento)

| # | Item | Status |
|---|---|---|
| 1 | Criar solução do Windows Agent | Pendente |
| 2 | Criar serviço Windows | Pendente |
| 3 | Configuração do servidor | Pendente (agente) |
| 4 | Registro do computador | **Backend pronto e testado** · agente pendente |
| 5 | Identidade individual por instalação | **Backend pronto (ECDSA P-256)** · geração/armazenamento CNG no agente pendente |
| 6 | Autenticação | **Backend pronto (desafio-resposta + JWT de agente)** · agente pendente |
| 7 | Comunicação WSS | **Hub SignalR pronto**, nginx com upgrade WebSocket · cliente pendente |
| 8 | Heartbeat | **Backend pronto** · agente pendente |
| 9 | Reconexão automática | Pendente (agente) |
| 10 | Logs locais e remotos | Remotos: **backend pronto** · locais e envio: agente pendente |
| 11 | Integrar registro ao backend atual | **Feito** (mesma API, mesmo banco, mesma autenticação) |
| 12 | Tela de inventário no HelpDesk Web | Pendente |

### Critérios de aceite da Fase 1

| Critério | Status |
|---|---|
| Instalador EXE funciona | Pendente — ferramenta do instalador a decidir |
| Serviço inicia automaticamente | Pendente |
| Computador consegue se registrar | Validado contra o backend com cliente de teste; falta o agente real |
| Backend reconhece o equipamento | **Validado** (testes de integração) |
| Equipamento aparece na interface web | Pendente (tela) |
| Status online/offline funciona | **Validado no backend** (conectar/desconectar pelo hub real) |
| Reconexão após interrupção de rede | Pendente (agente) |
| Credenciais individuais protegidas | Backend: só chave pública + hash do token; agente: pendente |

## Testes

- Backend: **98 testes** (76 existentes + 22 do Remote Management), todos passando.
- Teste de mutação: desligar o "uso único" do desafio e a checagem de dispositivo revogado faz 3 testes falharem.

## Problemas conhecidos / pendências

- Runtime ASP.NET Core local 10.0.12 tem vulnerabilidade conhecida no SignalR — atualizar para 10.0.16+ (ADR-008).
- Sem `UseForwardedHeaders`: atrás do nginx, o IP registrado (auditoria, rate limit) é o do proxy. Já acontecia
  com o rate limit de login; corrigir antes de produção.
- Retenção de `LogsAgente` (ADR-006).
- CI: os nomes dos jobs citam "76 testes"; atualizar quando a Fase 1 for concluída.

## Próximas fases (bloqueadas até o aceite da Fase 1)

2 Inventário · 3 Terminal remoto · 4 Acesso remoto (WebRTC) · 5 Recursos RMM
