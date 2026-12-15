# PROJECT_STATUS — HelpDesk Remote Management

Última atualização: 2026-12-15

Arquitetura: [docs/remote-management/arquitetura.md](docs/remote-management/arquitetura.md) ·
Decisões: [docs/remote-management/decisoes.md](docs/remote-management/decisoes.md) ·
Agente: [agent/README.md](agent/README.md)

## Fase 5 — Recursos RMM (**aceita** em 2026-12-15; módulo concluído)

Decisões aprovadas (ADR-020): permissão própria "Gerenciamento remoto" + trava `GERENCIAMENTO_REMOTO=1` para agir em
processos e serviços; transferência de arquivos pela API (até 100 MB, sem guardar o arquivo, permissão + trava
`TRANSFERENCIA_ARQUIVOS=1`); alertas no painel abrindo chamado no HelpDesk; métricas de 1 min guardadas 30 dias.

| Parte | Conteúdo | Status |
|---|---|---|
| 5a | Processos e serviços (listar; encerrar processo; iniciar/parar/reiniciar serviço) | Feita |
| 5b | Transferência de arquivos (enviar e baixar) | Feita |
| 5c | Monitoramento contínuo e histórico (CPU, RAM, disco; gráfico; retenção de 30 dias) | Feita |
| 5d | Alertas e chamados automáticos (offline, CPU, RAM, disco, serviço monitorado; regras do ADMIN) | Feita |
| 5e | Auditoria (tela com filtros e exportação CSV) e teste de aceite instalado | Feita |

## Fase 4 — Acesso remoto (WebRTC) (**aceita** em 2026-12-12; Fase 5 liberada)

Decisões aprovadas (ADR-015; parte 2 no ADR-016; parte 3 no ADR-017; parte 4 no ADR-018): SIPSorcery 10.0.22 (licença com cláusula adicional aceita), H.264 do Windows (Media
Foundation), modelo "aceite + barra sempre", coturn com credenciais temporárias, área de trabalho segura incluída.
Entrega em 5 partes, cada uma testada e com commit próprio:

| Parte | Conteúdo | Status |
|---|---|---|
| 1 | SessionHelper: captura DXGI, H.264, Named Pipe protegido | **Feita** — testes com captura, codificação e pipe reais |
| 2 | Sinalização + WebRTC, visualização no navegador, **pedido de aceite e barra visível** (antecipados da parte 3 para nunca haver visualização sem aviso) | **Feita** — testes com WebRTC, pipe e helper reais; teste real no Edge com o agente nesta máquina |
| 3 | Mouse, teclado e cursor: o técnico escolhe "Ver" ou "Ver e controlar" no pedido; a barra ganha "Só ver" | **Feita** — testes com `SendInput`, canal de dados, pipe e helper reais; teste real no Edge (cursor real, digitação numa janela de teste, "Só ver") |
| 4a | Acesso não assistido: trava local `ACESSO_NAO_ASSISTIDO=1` + permissão por técnico (ADMIN concede; retirar encerra a sessão) | **Feita** — testes com o agente real; teste real no Edge (sem diálogo, barra "NÃO ASSISTIDO", retirada da permissão derrubando a sessão) |
| 4b | Área de trabalho segura: tela de login, UAC, Ctrl+Alt+Del (política SAS só com a trava), janelas de administrador | **Feita** — instalado como serviço: helper como SYSTEM, barra também na área segura, digitação numa janela de administrador, UAC respondido "Não" pelo controle remoto, Ctrl+Alt+Del e volta com Esc |
| 4c | Várias sessões (técnico escolhe), sessões RDP, Windows Server (Media Foundation exigido) | **Feita** — sessões reais listadas pelo agente, escolha de ponta a ponta com o agente real, captura GDI real (alternativa para RDP), mensagem do Media Foundation até o técnico. RDP ao vivo não testado aqui (desconectaria o console; fica para a parte 5) |
| 5 | coturn, CI com relay, instalador, teste de aceite instalado | **Feita** — coturn 4.19.2 no compose (perfil `turn`, destinos internos negados); job `relay` no CI com os dois lados só pelo TURN; aceite com o agente instalado (assistido): aceite pelo serviço, controle, "Só ver", desinstalação limpa (ADR-019). RDP ao vivo continua sem teste (precisa de outra máquina) |

## Fase 3 — Terminal remoto (**aceita** em 2026-12-10; Fase 4 liberada)

| # | Item | Status |
|---|---|---|
| 1 | PowerShell | **Feito e validado** — `powershell.exe -EncodedCommand`, comandos avulsos, como SYSTEM |
| 2 | CMD | **Feito e validado** — `cmd.exe /d /s /c`, uma linha; acentos corretos (code page OEM) |
| 3 | Canal autenticado | **Feito** — pedido pelo hub WSS do agente (JWT de agente); resposta aceita só do dispositivo dono, pela conexão que recebeu |
| 4 | Autorização específica | **Feito e validado** — permissão "Terminal remoto" por pessoa (ADMIN concede, inclusive para si) **e** trava local na máquina (`TERMINAL_REMOTO=1`, o servidor não liga) |
| 5 | Registrar técnico, dispositivo, comando, horário, resultado e status | **Feito** — tabelas `ComandosRemotos`/`SaidasComando`, auditoria (`COMANDO_SOLICITADO`/`CANCELADO`/`NEGADO`, permissão concedida/revogada), Event Log e log local na máquina |
| 6 | Timeout | **Feito e validado** — 60 s padrão, 5 a 600 s; encerra o processo e os filhos (Job Object) |
| 7 | Cancelamento | **Feito e validado** — botão "Cancelar" na aba Terminal; encerramento em < 1 s |
| 8 | Tela no HelpDesk Web | **Feito e validado** — aba "Terminal" no detalhe do dispositivo (saída ao vivo, histórico) e permissão na tela Usuários |

Controles: motivo obrigatório, um comando por vez por dispositivo, saída cortada em 1 Mi caracteres, 30 pedidos/min
por pessoa. Decisões e limitações: ADR-014. Banco: 2 tabelas e 2 colunas novas, migration
`20261210104926_RemoteManagementFase3Terminal` (só criações). Projeto novo do agente: `HelpDesk.Agent.Diagnostics`.

### Validação da Fase 3

Teste de aceite com o agente **instalado como serviço** (script elevado, HTTPS real): **36 verificações, 0 falhas**.
- **Permissão:** sem permissão → 403; com permissão → roda como SYSTEM (`S-1-5-18`), 64 bits.
- **CMD:** acentos corretos (`ação`, `Endereço IPv4`), código de saída 3 preservado, stderr separado, várias
  linhas → 400.
- **Timeout e um por vez:** timeout de 5 s → `TEMPO_ESGOTADO` em 5,3 s e o `ping` aberto pelo comando também
  encerrado; segundo comando simultâneo → 409.
- **Cancelamento e saída grande:** cancelamento em 0,6 s; saída de 2,5 M caracteres cortada em 1.048.576.
- **Trava local:** desligada por `terminal-remoto desabilitar` → o painel viu em 16 s e a API recusou; religada →
  voltou.
- **Registros:** Event Log, log local e auditoria registraram os comandos.
- **Instalação padrão:** instalar sem a opção deixa o terminal bloqueado.
- **Tela no Edge (desktop e celular 390 px):**
  - saída ao vivo, linha a linha;
  - "Executar" desabilitado enquanto roda;
  - cancelamento com "cancelado por";
  - ADMIN sem a permissão vê o histórico em modo leitura;
  - tela Usuários com o selo, o botão e a confirmação;
  - sem erros no console.
- **Desinstalação:** ao final, sem sobras.

## Fase 2 — Inventário (**aceita** em 2026-12-09; Fase 3 liberada)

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
| Backend (`dotnet test --solution backend/JpHelpDesk.slnx`) | 291 (76 originais + 215 do Remote Management, incluindo os de contrato com o agente real) | todos passando |
| Agente (`dotnet test --solution agent/HelpDesk.Agent.slnx`) | 344 (inclui processos reais de PowerShell/CMD, captura de tela, codificação H.264, WebRTC entre dois pares, a janela da barra e `SendInput`, todos reais) | 343 passando, 1 ignorado localmente (ACL exige administrador; roda no CI). No CI, os testes de captura e H.264 são ignorados se o runner não tiver tela ou Media Foundation |
| Frontend (`npx ng test --watch=false`) | 133 (58 originais + 21 da tela Dispositivos + 11 do inventário + 16 do terminal + 27 do acesso remoto) | todos passando |

Testes de mutação: desligar o uso único do desafio, a checagem de revogação, a remoção do token do disco
ou a reconexão faz testes falharem. No frontend, liberar as ações de administrador para o técnico faz teste falhar.
Fase 2: desligar a detecção de mudança (hash) faz teste falhar; no frontend, remover a condição de parada da espera
pelo inventário novo faz 2 testes falharem.
Fase 3: desligar a checagem da permissão ou a trava no servidor faz 4 testes falharem; ignorar a trava local no agente
faz 3 falharem (1 do agente e 2 de contrato com o agente real); no frontend, ignorar a permissão ou pedir a saída
sempre desde o início faz 4 testes falharem.
Fase 4 (parte 1): não conferir o PID do cliente do pipe, aceitar o primeiro quadro vazio, ignorar o pedido de
quadro-chave ou desligar a baixa latência do codificador faz testes falharem.
Fase 4 (parte 2): pular o aceite, deixar a barra opcional, aceitar o token na URL em qualquer rota ou não conferir a
conexão do técnico faz testes falharem (a última passava; o teste da "outra aba" foi criado por isso); no frontend,
tirar `video.muted = true` faz teste falhar.
Fase 4 (parte 3): deixar o "soltar" passar pelo limite, transformar canal aberto pelo navegador em entrada, o helper
controlar sem pedido de controle ou o servidor aceitar "Só ver" numa sessão sem controle faz testes falharem; no
frontend, aceitar o canal numa sessão sem controle ou ignorar o "Só ver" faz testes falharem. Uma mutação equivalente
sobreviveu (detalhes no ADR-017).
Fase 4 (parte 4a): tirar qualquer uma das duas chaves (no servidor, no agente ou na tela) ou não encerrar as sessões
ao retirar a permissão faz testes falharem; o agente pular o aceite num pedido assistido com controle passava, e o
teste foi reforçado por causa disso (ADR-018).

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
  os dispositivos de teste dos aceites das Fases 2 e 3 (e os comandos deles) foram removidos.
- O `TestServer` dos testes de integração não aplica `RequestSizeLimit`: o teste confere o atributo, e o 413 foi
  verificado no Kestrel real.
- Com a API no perfil `https`, o proxy do `ng serve` precisa apontar para `https://localhost:7258` (o perfil redireciona
  http→https e quebra o proxy padrão).
- Se o teste de aceite falhar no meio, o certificado é removido mas o agente fica instalado: rodar a etapa
  `desinstalar` antes de repetir.
- Inventário guarda só a coleta mais recente; histórico fica para a Fase 5 (ADR-013).
- Terminal remoto (ADR-014):
  - comandos e saídas ficam no banco em texto puro, sem retenção automática (fica para a Fase 5);
  - executa como SYSTEM (rodar na sessão do usuário é da Fase 4);
  - caracteres fora da code page OEM saem trocados (`?` ou letra sem acento; ex.: "ã" no Windows en-US);
  - há uma janela de microssegundos entre criar o processo e colocá-lo no Job Object.
- Acesso remoto (ADR-016):
  - o início do helper como SYSTEM (`CreateProcessAsUserW`) ainda não rodou de verdade, porque em desenvolvimento o
    agente usa `Process.Start`. Fica para o aceite instalado da parte 5;
  - ~~não há limite de frequência para pedidos~~ — resolvido em 2026-12-15 (ADR-021): no máximo 10 pedidos por
    minuto por técnico e 3 do mesmo técnico ao mesmo computador em 10 minutos;
  - sem TURN configurado, só funciona na mesma rede.
- A primeira tentativa do teste com reinício falhou: no boot, o `JpHelpDesk.Agent.exe` não existia mais (o agente
  tinha rodado e encerrado normalmente; o Defender não detectou nada). A causa provável é uma exclusão agendada para
  o boot deixada por uma rodada anterior do teste de aceite. Não foi comprovada, porque os logs daquela rodada já
  tinham sido apagados. Cinco ciclos de instalar/desinstalar com o serviço online não reproduziram o problema, e a
  segunda tentativa, partindo de uma máquina limpa, passou. O teste de reinício agora confere antes do boot que
  nenhuma exclusão pendente atinge o agente. Se o sintoma voltar, inspecionar `PendingFileRenameOperations` logo
  após a desinstalação.

## Próximas etapas

1. ~~Declarar a Fase 2 aceita~~ — **aceita** pelo responsável do projeto em 2026-12-09.
2. ~~Declarar a Fase 3 aceita~~ — **aceita** pelo responsável do projeto em 2026-12-10 (commit 1ee3332).
3. ~~Declarar a Fase 4 aceita~~ — **aceita** pelo responsável do projeto em 2026-12-12 (commit f50cb26).
4. ~~Declarar a Fase 5 aceita~~ — **aceita** pelo responsável do projeto em 2026-12-15 (commit 22dc51e).

As 5 fases da especificação do HelpDesk Remote Management estão concluídas e aceitas.

## Próximas fases

Nenhuma: a especificação tinha 5 fases, e todas foram aceitas. Pendência conhecida que ficou fora do escopo aceito:
RDP ao vivo sem teste (precisa de outra máquina).

## Melhorias depois das fases

| Data | Melhoria | Status |
|---|---|---|
| 2026-12-15 | Limite de pedidos de acesso remoto: 10 por minuto por técnico e 3 do mesmo técnico ao mesmo computador em 10 minutos, configuráveis (ADR-021) | Feita |
| 2026-12-15 | Botão "Acesso remoto" em cada linha da tela Dispositivos, abrindo os detalhes já nessa aba (antes ficava escondido no ícone de detalhes) | Feita |
