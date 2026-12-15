# Remote Management — Decisões técnicas (ADRs resumidos)

Cada decisão: contexto → decisão → consequências. Datas em AAAA-MM-DD.

## ADR-001 — Canal WSS com SignalR (2026-12-09)

**Contexto:** o agente precisa de um canal persistente, autenticado e bidirecional, e o backend é ASP.NET Core.
**Decisão:** SignalR sobre WebSocket (somente WebSocket: sem fallback para long polling/SSE), hub `/hubs/agentes`.
Com TLS na frente (nginx/ingress) o transporte é WSS.
**Consequências:** sem pacote novo no servidor (o SignalR faz parte do ASP.NET Core); o cliente .NET oficial já traz
reconexão, keep-alive e serialização. Em várias instâncias da API será necessário um backplane
(Redis ou Azure SignalR Service) — hoje há uma instância.

## ADR-002 — Identidade por instalação com ECDSA P-256 não exportável (2026-12-09)

**Contexto:** cada instalação precisa de credencial própria, protegida, e um vazamento do servidor não pode
permitir se passar por agentes.
**Decisão:** o agente gera um par de chaves ECDSA P-256 no CNG (repositório de chaves **da máquina**,
`NCRYPT_MACHINE_KEY_FLAG`, política de exportação = nenhuma; ACL do arquivo da chave restrita a SYSTEM/Administradores).
O servidor guarda só a chave pública. Autenticação por desafio-resposta: nonce de 256 bits, uso único,
60 s, assinado sobre uma mensagem com prefixo de versão e o ID do dispositivo.
**Alternativas descartadas:** segredo compartilhado protegido por DPAPI (o servidor teria de guardar algo
que permite autenticar); certificado mTLS (exige PKI e complica proxies que terminam TLS).
**Consequências:** quem copia os arquivos do agente para outra máquina não leva a chave. Futuramente,
quando houver TPM, dá para usar o Microsoft Platform Crypto Provider com a mesma API.

## ADR-003 — Token JWT de agente separado do token de usuário (2026-12-09)

**Decisão:** esquema de autenticação próprio (`Agente`), audiência `JpHelpDesk.Agente`, validade de 15 min e
chave de assinatura **derivada** (HKDF-SHA256 com contexto próprio) da `Jwt:ChaveSecreta` existente.
A política `Agente` avalia somente esse esquema.
**Consequências:** nenhum segredo novo para configurar; token de agente não abre endpoints de usuário e
vice-versa (testado). `OnTokenValidated` consulta se o dispositivo segue ativo, como já acontece com usuários.

## ADR-004 — Token de instalação (2026-12-09)

**Decisão:** criado por ADMIN, 256 bits aleatórios com prefixo `jpa_`, mostrado uma única vez, guardado como
SHA-256, com validade (1–720 h) e limite de usos (1–1000). O consumo do uso é um `UPDATE … WHERE Usos < UsosMaximos`
atômico. Respostas de erro genéricas (não revelam se o token existe, expirou ou esgotou).

## ADR-005 — Status online/offline (2026-12-09)

**Decisão:** "online" = existe conexão ativa no hub (rastreador em memória). Keep-alive do servidor 15 s e
timeout de cliente 30 s: com a rede da máquina caída, o status muda em até ~30 s. `UltimoContatoEm` é gravado
na conexão e a cada heartbeat (30 s) para histórico.
**Consequências:** reinício da API zera o rastreador, mas os agentes reconectam sozinhos. Escala horizontal
exige backplane (ADR-001). A tela web consulta por *polling*; push para o navegador fica para quando houver
necessidade real (Fase 4).

## ADR-006 — Logs locais e remotos (2026-12-09)

**Decisão:** o agente grava log completo em arquivo local (rotação, ACL para SYSTEM/Administradores) e no
Windows Event Log; somente `Warning`+ vai para o servidor (`EnviarLogs`, máx. 50 por chamada, mensagens truncadas
em 2000 caracteres), armazenado em `LogsAgente`.
**Pendência:** política de retenção (limpeza periódica) antes de uso em produção.

## ADR-007 — Mesmo banco, tabelas novas (2026-12-09)

**Decisão:** sem banco paralelo. Quatro tabelas no banco do HelpDesk, migration só aditiva.
A auditoria não tem FK para `Dispositivos` para sobreviver a qualquer limpeza futura.

## ADR-009 — Instalador com WiX Toolset: versão e licença (2026-12-09)

**Contexto:** o instalador EXE é critério de aceite da Fase 1; a ferramenta escolhida pelo responsável do projeto é o WiX.
**Avaliação (NuGet e github.com/wixtoolset/wix, consultados em 2026-12-09):**

| Versão | Situação | Licença |
|---|---|---|
| **7.0.1** | estável mais recente (`WixToolset.Sdk`, extensões Util/Bal/NetFx 7.0.1) | código MS-RL + EULA OSMF, aceite explícito obrigatório (`AcceptEula=wix7`) |
| 6.0.2 | linha anterior | código MS-RL + EULA OSMF (introduzida no v6) |
| 5.x | sem OSMF | código MS-RL; linha antiga, sem correções novas |

- **Código-fonte:** continua sob **MS-RL** (licença open source aprovada pela OSI).
- **EULA OSMF (Open Source Maintenance Fee):** cobre os **binários pré-compilados**. A taxa vale para quem usa o WiX em
  **atividade geradora de receita** e tem **faturamento anual ≥ US$ 10.000**; abaixo disso, isento. Não é taxa de licença
  do código. Pagamento via GitHub Sponsors do projeto.
- **Aceite:** propriedade `<AcceptEula>wix7</AcceptEula>` no `.wixproj` (CI) ou `wix eula accept wix7` na máquina.

**Decisão:** WiX **7.0.1** via MSBuild SDK (`WixToolset.Sdk`): sem instalar nada no Windows, build reproduzível no CI.
Pacote: **MSI** (serviço, ACLs, política de recuperação, desinstalação limpa) dentro de um **bundle EXE** (Burn),
que é o formato pedido. **Aceite:** a EULA OSMF foi aceita pelo responsável do projeto em 2026-12-09 (uso de
portfólio, sem receita); `AcceptEula=wix7` nos dois `.wixproj`. Se o projeto passar a gerar receita acima do limite, a taxa se aplica.

## ADR-010 — Ciclo de vida do agente (2026-12-09)

**Decisões:**
- O `AgenteRuntime` nunca termina por erro: falhas de rede e 5xx/429 → nova tentativa com espera exponencial
  (1 s → 60 s, ±20% aleatório para evitar todos os agentes reconectando juntos); conexão que durou mais de 1 min zera a contagem.
- Reconexão própria (laço em volta de `StartAsync`) em vez de `WithAutomaticReconnect`: cobre também a **primeira**
  conexão e renova o token de acesso a cada tentativa.
- Recusas que dependem de pessoas (token de instalação inválido, dados recusados) → espera de 5 min, relendo `agent.json`.
- Chave já registrada (409, estado local perdido) → nova chave e novo registro.
- **Revogado (403)** → para de tentar e fica ocioso, sem encerrar o serviço (evita o Windows reiniciá-lo em loop).
- Token de instalação: removido do `agent.json` logo após o registro (estado gravado antes, de forma atômica).
- Endereço do servidor: **https obrigatório**; `http` só para localhost com `PermitirHttpLocal` (desenvolvimento).
  Certificado validado pelo Windows, sem exceções.
- Modo desenvolvimento (`DOTNET_ENVIRONMENT=Development`): chave no perfil do usuário e pasta sem ACL, para rodar
  sem elevação. O `appsettings.Development.json` não é publicado.
- Logs: arquivo diário (UTF-8 com BOM, 10 MB por arquivo, 14 dias), Event Log (avisos+, quando roda como serviço) e
  envio ao servidor (avisos+, fila de 1000 em memória entregue após a reconexão).

## ADR-011 — Revogação concorrente com a conexão (2026-12-09)

**Contexto:** o cliente SignalR considera a conexão aberta no handshake; o `OnConnectedAsync` do servidor termina depois.
Uma revogação nesse intervalo não encontrava a conexão para derrubar (ela só cairia no próximo heartbeat).
**Decisão:** o hub registra a conexão e **em seguida** confere se o dispositivo continua ativo; se não, encerra.

## ADR-008 — Correção de dependências vulneráveis (2026-12-09)

**Contexto:** o restore apontou `Microsoft.AspNetCore.SignalR.Common 10.0.12` (alta, GHSA-334f-vvp4-7g6p) e
`System.Security.Cryptography.Pkcs 9.0.11` (alta/moderada; transitiva do SqlClient e já presente antes deste módulo).
**Decisão:** todos os pacotes Microsoft do backend atualizados para 10.0.16 (patch); `dotnet list package --vulnerable`
sem achados. O **runtime** ASP.NET Core instalado na máquina de desenvolvimento continua 10.0.12 e deve ser atualizado;
a imagem Docker `aspnet:10.0` já pega o patch mais recente a cada build.

**Atualização (2026-12-12):** o CI do backend passou a falhar (avisos tratados como erro) com
`Microsoft.Bcl.Cryptography 10.0.2` (alta, GHSA-jhxf-6qff-p2jg / CVE-2026-128145, negação de serviço), transitiva do
IdentityModel 8.19.2 (JwtBearer e SqlClient). Ela foi fixada em 10.0.16 por referência direta na API. A mesma falha
atinge o runtime ≤ 10.0.15. O agente é publicado self-contained, e o instalador levava o runtime do SDK (10.0.12).
Por isso o `RuntimeFrameworkVersion` da publicação foi fixado em 10.0.16. Testes e desenvolvimento seguem com o runtime
instalado.

## ADR-012 — Instalador: entrega do token e ciclo de instalação (2026-12-09)

**Contexto:** o instalador precisa levar o endereço do servidor e o token de instalação até o `agent.json` da pasta
protegida, sem deixar o token em log, registro ou disco fora dela.
**Descartado:**
- *Tabela Registry do MSI (chave com ACL) + serviço movendo para o `agent.json`*: implementado e reprovado no teste de aceite —
  o Windows Installer grava o valor em texto puro no log (`RegAddValue`), mesmo com `MsiHiddenProperties`, e o Burn
  sempre gera esse log em `%TEMP%`. Um token de vários usos ficaria legível ali até expirar. `IniFile`/`XmlFile` têm o mesmo problema.
- *Custom action DLL própria*: mais código nativo/gerenciado para manter, sem ganho sobre a opção escolhida.

**Decisão:**
- `JpHelpDesk.Agent.exe validar --servidor <url>` — *custom action* deferida (`WixQuietExec`, saída registrada no log do MSI):
  confere o endereço (https obrigatório). Endereço inválido **desfaz a instalação** com o motivo no log.
- `JpHelpDesk.Agent.exe configurar --servidor <url> --token <token>` — deferida, como SYSTEM, antes de `StartServices`,
  com `WixSilentExec` (não registra linha de comando nem saída), `HideTarget` e propriedade oculta. Aplica a ACL da
  pasta e grava o `agent.json`. O token só aparece na linha de comando desse processo de SYSTEM por milissegundos —
  ler a linha de comando de um processo de SYSTEM exige ser administrador, que já pode ler o `agent.json`.
- Primeira instalação sem `SERVIDOR_URL` e `TOKEN_REGISTRO` é recusada (condição de lançamento). Atualização e reparo
  não precisam deles e mantêm o `agent.json`.
- Rollback de instalação nova apaga a pasta de dados criada; em atualização nunca (a identidade seria perdida).
- Desinstalação (não atualização) executa `remover-dados`: apaga a chave CNG e a pasta de dados. O dispositivo segue
  cadastrado no servidor até ser revogado — sem a chave, não autentica.
- Serviço `JpHelpDeskAgent`: LocalSystem, início automático, reinício após 60 s nas 3 falhas (zera em 1 dia).
  Fonte do Event Log registrada/removida pelo MSI.
- Bundle EXE (Burn, WixStdBA): tema próprio em pt-BR com os campos "Endereço do HelpDesk" e "Token de instalação";
  variável `TOKEN_REGISTRO` oculta (mascarada no log do Burn). Modo silencioso para implantação em massa e Server Core.

**Validação (teste de aceite nesta máquina, instalado como serviço, HTTPS real):** 0 falhas — recusa de `http://`
remoto sem sobras; recusa de primeira instalação sem token; serviço automático como LocalSystem; recuperação (processo
morto, Windows reiniciou em ~61 s); chave de máquina não exportável; pasta só SYSTEM/Administradores; token ausente de
16 logs e do Visualizador de Eventos; reconexão após queda da API; revogação; desinstalação sem sobras.

## ADR-013 — Inventário (Fase 2) (2026-12-09)

**Contexto:** o painel precisa mostrar hostname, usuários, rede, domínio, sistema, CPU, memória, discos, fabricante,
modelo, número de série e programas instalados, sem pesar na máquina gerenciada nem no banco.

**Decisões:**
- **Coleta** no projeto `HelpDesk.Agent.Inventory`, com o pacote `System.Management` (WMI): `Win32_ComputerSystem`,
  `Win32_BIOS`, `Win32_Processor`, `Win32_PhysicalMemory`, `MSFT_PhysicalDisk` (com recuo para `Win32_DiskDrive`).
  Usuários pela API WTS, volumes por `DriveInfo`, rede por `NetworkInterface`. Cada parte falha sozinha: um erro de WMI
  não impede o envio do resto. Textos genéricos de firmware ("To be filled by O.E.M.", "Default string"…) viram vazio.
- **Programas instalados pelas chaves `Uninstall` do registro** (HKLM 64/32 bits e perfis carregados em HKU), **nunca
  `Win32_Product`**: essa classe é lenta e dispara a verificação/reparo de todos os MSI da máquina. Ficam de fora
  componentes de sistema (`SystemComponent=1`), atualizações (`ParentKeyName`, `ReleaseType`, nomes `KBnnnnnn`).
- **Rede**: entra todo adaptador ativo com IP utilizável (APIPA fora). Não se filtra "virtual" pelo nome — VPN e
  Hyper-V são informação útil para o técnico. O índice de zona IPv6 (`%16`) é removido no agente e no servidor.
- **Envio por REST** (`POST /api/agentes/inventario`, JWT de agente), não pelo hub: o SignalR limita mensagens a 32 KB
  e o inventário com milhares de programas passa disso. Limite de 2 MB no corpo (`RequestSizeLimit` → 413) e limites
  de quantidade validados (ex.: 3000 programas).
- **Quando enviar**: na primeira conexão; depois a cada 6 h **somente se mudou** (hash SHA-256 que ignora o horário da
  coleta e arredonda o espaço livre para GiB, para não reenviar por oscilação de poucos MB). Pedido do técnico sempre envia.
  Falha no envio não derruba o canal WSS; nova tentativa em 5 min.
- **Pedido do técnico**: mensagem fixa e sem parâmetros `SolicitarInventario` do servidor para o agente
  (`POST /api/dispositivos/{id}/inventario/solicitacoes` → 202; offline → 409; revogado → 400). Auditada como
  `INVENTARIO_SOLICITADO`. Nenhum conteúdo vindo do servidor é executado.
- **Banco: só a coleta mais recente** (um registro por dispositivo; listas como *owned types* em tabelas próprias,
  apagadas em cascata). Histórico de mudanças fica para a Fase 5 (RMM), onde terá uso real (alertas, relatórios).

**Validação (agente instalado como serviço, HTTPS real):** 0 falhas — dados conferidos com WMI/SO desta máquina; pedido
do técnico trouxe dados novos em ~1–2 s; corpo normal → 204, corpo de 3 MB → 413 no Kestrel real.

## ADR-014 — Terminal remoto (Fase 3) (2026-12-10)

**Contexto:** o técnico precisa rodar PowerShell e CMD no computador gerenciado por um canal autenticado, com
autorização específica, registro de técnico, dispositivo, comando, horário, resultado e status, e com timeout e
cancelamento. A regra do módulo proíbe execução irrestrita e mecanismos ocultos de acesso.

**Decisões (aprovadas pelo João em 2026-12-10):**
- **Duas chaves, independentes:**
  - **Permissão por pessoa:** "Terminal remoto" (`Usuarios.TerminalRemoto`). É concedida só pelo ADMIN
    (`PUT /api/usuarios/{id}/terminal-remoto`), vem desligada e vale também para administradores. Só ADMIN e TÉCNICO
    podem recebê-la. Conceder e revogar ficam na auditoria (`PERMISSAO_TERMINAL_CONCEDIDA`/`REVOGADA`). A API relê a
    permissão no banco a cada comando, então revogar vale na hora. Uma tentativa sem permissão também é auditada
    (`COMANDO_NEGADO`). O ADMIN sem a permissão vê o histórico, mas não executa.
  - **Trava local na máquina:** `"terminalRemoto": true` no `agent.json`. É ligada por quem administra o computador,
    na instalação (`TERMINAL_REMOTO=1` ou a caixa no instalador EXE) ou depois, com
    `JpHelpDesk.Agent.exe terminal-remoto habilitar|desabilitar|status` (prompt elevado). Vem **desligada**.
    **O servidor não consegue ligá-la:** o agente lê o arquivo a cada comando e recusa (`RECUSADO`) se estiver
    desligada, mesmo que o servidor mande. O estado vai ao painel na identificação e no heartbeat
    (`Dispositivos.TerminalRemotoHabilitado`), e a API já recusa (400) sem incomodar o agente.
- **Comandos avulsos, não sessão interativa:** cada pedido é um processo novo:
  - `powershell.exe -NoLogo -NoProfile -NonInteractive -OutputFormat Text -EncodedCommand`;
  - `cmd.exe /d /s /c "…"`, por caminho completo em System32.
  
  A entrada padrão é fechada na hora, então um comando que pede confirmação termina em vez de travar. No CMD o comando
  tem uma linha só (use `&` para encadear). Não há sessão aberta nem estado entre comandos.
- **Texto livre, com controles:**
  - motivo obrigatório (5 a 500 caracteres);
  - comando de até 8000 caracteres;
  - timeout de 60 s por padrão, de 5 a 600 s;
  - saída cortada em 1 Mi caracteres (`SaidaTruncada`);
  - **um comando por vez por dispositivo**, garantido por um índice único filtrado
    `[Status] IN ('PENDENTE','EXECUTANDO')`;
  - 30 pedidos por minuto por pessoa (rate limit `comandos`).
- **Canal:**
  - o pedido sai do servidor pelo hub WSS já autenticado (`ExecutarComando`/`CancelarComando`) e é enviado à conexão
    mais recente do agente;
  - o agente devolve início, saída e fim pelo mesmo hub (`IniciarComando`, `EnviarSaidaComando`, `FinalizarComando`);
  - a saída vai em lotes a cada 250 ms, com no máximo 8000 caracteres por trecho (limite de 64 KB por mensagem);
  - o servidor só aceita mensagens do dispositivo dono do comando, pela conexão que o recebeu, ignora sequências
    repetidas e aplica o limite de saída de novo;
  - o painel consulta a saída nova a cada 1 s (`GET …/comandos/{id}?aPartirDe=n`).
- **Processo isolado num Job Object** com `KILL_ON_JOB_CLOSE`. No timeout, no cancelamento ou na queda do canal, o
  agente encerra o processo **e tudo que ele abriu** (o teste de aceite confirmou que um `ping` aberto pelo comando
  também morre).
- **Estados finais e quem decide:**

  | Situação | Estado | Quem decide |
  |---|---|---|
  | Terminou sozinho, com o código de saída | `CONCLUIDO` | agente |
  | Não conseguiu iniciar o processo | `FALHOU` | agente |
  | Passou do tempo limite | `TEMPO_ESGOTADO` | agente |
  | O técnico cancelou | `CANCELADO` | agente |
  | Trava local desligada ou pedido inválido | `RECUSADO` | agente |
  | O agente desconectou com o comando em andamento | `INTERROMPIDO` (ou `CANCELADO`, se já havia pedido de cancelamento) | servidor |
  | Sem resposta até timeout + 2 min | `INTERROMPIDO` | servidor |
- **Registro em três lugares:**
  - banco (`ComandosRemotos` + `SaidasComando`: técnico, dispositivo, shell, comando, motivo, timeout, horários,
    status, código, saída);
  - auditoria (`COMANDO_SOLICITADO`, `COMANDO_CANCELADO`, `COMANDO_NEGADO`);
  - na própria máquina: log local e **Event Log** (Application, fonte "JP Help Desk Agent") com o id, o shell e o
    comando (até 500 caracteres) no início e o status no fim. Assim, quem administra o computador vê o que foi
    executado sem depender do servidor.
- **Codificação da saída:** sem console (`CreateNoWindow`), o CMD, o PowerShell 5.1 e as ferramentas nativas
  (`ipconfig`, `ping`…) escrevem na **code page OEM** (850 no Windows pt-BR). O agente decodifica com `GetOEMCP()`.
  Forçar UTF-8 (`chcp 65001`, `[Console]::OutputEncoding`) não funciona sem console e embaralhava a saída das
  ferramentas nativas.

**Limitações conhecidas (aceitas):**
- **Executa como SYSTEM** (a conta do serviço). É poder total na máquina. Isso é avisado na tela e na confirmação ao
  conceder a permissão, e é a razão das duas chaves. Rodar na sessão do usuário fica para a Fase 4 (SessionHelper).
- Caracteres fora da code page OEM saem trocados na saída: por `?` ou pela letra sem acento. Isso vale para emoji
  e ideogramas e, num Windows en-US (code page 437), também para "ã" e "õ".
- Comando e saída ficam no banco **em texto puro**. Não digite senhas em comandos. A política de retenção (apagar
  após N dias) fica para a Fase 5.
- Entre a criação do processo e a entrada dele no Job Object há uma janela de microssegundos. Um filho criado
  exatamente nesse intervalo escaparia do encerramento em grupo. Criar o processo suspenso exigiria `CreateProcess`
  próprio em vez de `Process.Start`, o que não compensa nesta fase.
- O console mostra a saída em ordem de chegada, sem cores nem interatividade (não é um terminal VT).

**Validação (agente instalado como serviço, HTTPS real):** 36 verificações, 0 falhas.
- **Permissão e chaves:** sem permissão → 403; concedida → executa como `S-1-5-18` (SYSTEM) em 64 bits.
- **CMD:** acentos corretos (`ação`, `Endereço IPv4`); código de saída 3 preservado; stderr no fluxo de erro;
  várias linhas → 400.
- **Timeout e cancelamento:** timeout de 5 s → `TEMPO_ESGOTADO` em 5,3 s e o processo neto encerrado; segundo comando
  simultâneo → 409; cancelamento em 0,6 s.
- **Saída grande:** 2,5 M caracteres → cortada em 1.048.576 (132 trechos).
- **Trava local:** desligada pelo comando → o painel viu em 16 s e a API recusou (400); religada → voltou.
- **Registros:** Event Log, log local e auditoria registraram tudo.
- **Instalação padrão:** sem a opção, a instalação deixa a trava desligada.
- **Testes de mutação:** desligar a checagem da permissão, a trava no servidor ou a trava no agente faz os testes
  automatizados falharem.

## ADR-015 — Acesso remoto (Fase 4): bibliotecas, modelo de acesso e SessionHelper (2026-12-10)

**Contexto:** a Fase 4 pede acesso remoto por WebRTC (STUN/TURN, sinalização, captura, vídeo, mouse e teclado),
assistido e não assistido, com várias sessões de usuário e Windows Server. O serviço roda na sessão 0, que não tem
tela, então a captura e a entrada precisam de um processo dentro da sessão do usuário.

**Decisões (aprovadas pelo responsável do projeto):**
- **WebRTC no agente: SIPSorcery 10.0.21.** As versões 10.0.2 a 10.0.13 têm vulnerabilidades de severidade alta, por
  isso o mínimo aceito é a 10.0.14.
  - **Licença:** BSD-3 com uma "Additional Use Restriction" (cláusula sobre Israel/BDS). Ela foi lida e aceita
    conscientemente pelo responsável do projeto; registrar aqui é obrigatório para quem redistribuir o agente.
  - O pacote `SIPSorceryMedia.Encoders` está descontinuado. O vídeo usa o codificador **H.264 do próprio Windows**
    (Media Foundation). ~~O VP8 em resolução reduzida fica como alternativa quando o Media Foundation não existir.~~
    **Substituído pelo ADR-018 (4c):** não há VP8; o Media Foundation é exigido, e sem ele o técnico recebe como
    instalar (`Install-WindowsFeature Server-Media-Foundation` no Windows Server, Media Feature Pack no Windows N).
  - O SIPSorcery aceita **qualquer certificado** em `turns:` (TURN sobre TLS). Por isso só usamos `turn:` (UDP/TCP).
    A mídia já é cifrada de ponta a ponta por DTLS-SRTP; o TURN só retransmite pacotes cifrados.
- **Modelo de acesso: "aceite + barra sempre".**
  - Assistido: o usuário da máquina vê "Permitir/Negar" e o pedido é negado sozinho após 60 s. Qualquer técnico pode
    pedir.
  - Não assistido: exige a trava local `ACESSO_NAO_ASSISTIDO=1` (definida na instalação, o servidor não liga) **e**
    a permissão por pessoa concedida por ADMIN (mesmo padrão das duas chaves do terminal, ADR-014).
  - Nos dois modos há uma barra visível com o nome do técnico e o botão "Encerrar". Não existe modo oculto.
- **TURN:** coturn no `docker-compose.yml`, com credenciais temporárias HMAC (10 min) emitidas pela API. Localmente
  os testes usam conexão direta (Docker não está instalado nesta máquina). O relay é testado no GitHub Actions,
  forçando `iceTransportPolicy: relay`.
- **Área de trabalho segura incluída:** tela de login, UAC e Ctrl+Alt+Del. Para isso o serviço inicia o helper como
  SYSTEM na sessão do usuário, e o helper troca para a área de trabalho Winlogon quando ela estiver ativa.

**SessionHelper (parte 1):**
- **Não é um segundo executável.** O serviço relança o próprio binário com `JpHelpDesk.Agent.exe sessao-helper
  <pipe>` na sessão alvo. Isso evita um segundo runtime self-contained (~70 MB) e mantém uma única assinatura.
  O subcomando é tratado antes de montar o host do serviço.
- **O helper nunca acessa a rede.** Ele só captura, codifica e conversa com o serviço por Named Pipe; o WebRTC
  fica no serviço.
- **Named Pipe protegido:**
  - nome aleatório `JpHelpDesk.Helper.<32 hex>`;
  - `CurrentUserOnly`, que restringe a ACL ao mesmo usuário (SYSTEM) e confere o dono do lado do cliente;
  - `FirstPipeInstance` e no máximo 1 instância, para que ninguém crie o pipe antes;
  - o serviço confere o **PID do cliente** (`GetNamedPipeClientProcessId`) contra o processo que ele mesmo criou e
    desconecta qualquer outro;
  - mensagens `[tipo 1 byte][tamanho 4 bytes LE][conteúdo]`, com no máximo 8 MiB e tipos conhecidos; qualquer
    outra coisa encerra o canal.
- **Captura: DXGI Desktop Duplication** (Vortice.Direct3D11/DXGI 3.8.3, MIT, que depende do SharpGen.Runtime
  2.4.2-beta, MIT). Detalhes que custaram testes:
  - o primeiro quadro vem com `LastPresentTime = 0` e imagem vazia, e é descartado;
  - sem *DPI awareness*, o tamanho vem em pixels lógicos (1280×720 numa tela 1920×1080). O helper chama
    `SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2)` e usa o tamanho de `ModeDescription`;
  - `DXGI_ERROR_ACCESS_LOST` (troca de resolução, área de trabalho segura) recria a duplicação.
- **Codificação: H.264 do Media Foundation** (MFT síncrono, Vortice.MediaFoundation 3.8.3):
  - perfil Baseline, sem quadros B, baixa latência, CBR, GOP = 10 s, quadro-chave sob demanda;
  - **as propriedades do `ICodecAPI` precisam ser definidas antes dos tipos de mídia.** Na ordem inversa o
    codificador segura ~8 quadros (meio segundo a 15 fps);
  - saída Annex B; SPS/PPS são acrescentados a todo quadro-chave que não os traga, para o navegador poder entrar
    no meio da transmissão;
  - BGRA→NV12 em BT.601 (faixa limitada), com redução por fator inteiro e tamanho par.
- **Ritmo:** o helper só codifica quando a tela mudou ou quando um quadro-chave foi pedido. Parâmetros limitados:
  largura 320–3840, 1–30 fps, 100–20.000 kbps.

**Limitações conhecidas (parte 1):**
- O ponteiro do mouse não aparece na imagem (fica para a parte 3, com o controle).
- Um monitor por vez; rotação de tela ainda não tratada.
- Sem codificador por hardware (usa o MFT de software que acompanha o Windows).

**Validação (parte 1):**
- Testes automatizados com captura real da tela, codificação H.264 real (decodificada de volta e conferida pelo
  brilho médio), pipe real e PID errado recusado.
- Testes de mutação: deixar de conferir o PID do cliente, aceitar o quadro vazio, ignorar o pedido de quadro-chave
  ou desligar a baixa latência fazem testes falharem.

## ADR-016 — Acesso remoto (Fase 4, parte 2): sinalização, WebRTC, aceite e barra (2026-12-11)

**Contexto:** a parte 2 liga o vídeo do helper (parte 1) ao navegador do técnico. Pelo plano original, o pedido de
aceite e a barra visível ficariam para a parte 3. Isso deixaria a `main` com um acesso que mostra a tela sem
perguntar nada, o que contraria a regra "sem acesso oculto".

**Decisões:**
- **O aceite e a barra vieram para a parte 2.** A parte 3 fica só com mouse, teclado e cursor. Nenhum commit tem
  visualização sem aceite e sem barra.
- **SIPSorcery 10.0.22.** É a versão corrente na data, sob a mesma licença aceita no ADR-015.
  - Trilha só de envio, H.264 payload 96, `packetization-mode=1`, `profile-level-id=42e01f`.
  - O pedido de quadro-chave do navegador (RTCP PLI/FIR) vira `PedirQuadroChave` no helper.
  - URLs `turns:` são descartadas no agente, porque o SIPSorcery não valida o certificado. Só `stun:` e `turn:`.
- **Aceite: `WTSSendMessage`** na sessão do console (`WTSGetActiveConsoleSessionId`).
  - Botões Sim/Não, com **Não** como padrão, janela sempre por cima e 60 s de limite. Fim do tempo = negado.
  - O texto traz o nome do técnico, o motivo, "VER a tela" e como encerrar.
  - Sem usuário logado, o pedido é recusado.
  - O agente nunca responde por conta própria. Não existe configuração que pule o aceite (o não assistido é da parte 4).
- **Barra (no helper):** janela Win32 própria (sem WinForms), sempre por cima, re-afirmada a cada 2 s, que ignora
  `WM_CLOSE`/Alt+F4.
  - Mostra "Acesso remoto: <técnico> está vendo esta tela" e o botão "Encerrar".
  - **Sem barra, sem transmissão:** a barra abre antes do primeiro quadro, e se ela falhar o helper sai com código 4.
  - O clique em "Encerrar" volta ao serviço pelo pipe (`EncerradoPeloUsuario`), e o serviço avisa o servidor.
- **Início do helper:**
  - Como serviço (SYSTEM): `DuplicateTokenEx` → `SetTokenInformation(TokenSessionId)` → `CreateProcessAsUserW` em
    `winsta0\default`.
  - Em desenvolvimento (não SYSTEM): `Process.Start` na própria sessão.
  - O helper tem 15 s para dizer "Olá" pelo pipe, e a conexão de vídeo tem 30 s para ficar `connected`.
- **Sinalização: hub próprio para o técnico, `/hubs/acesso-remoto`** (separado do `/hubs/agentes`).
  - Política `Equipe` (ADMIN/TÉCNICO), só WebSocket, `CloseOnAuthenticationExpiration`.
  - O WebSocket do navegador não manda cabeçalho, então o JWT vai em `?access_token=`. Isso é aceito **só nesse
    caminho**; em qualquer outra rota, o token na URL é ignorado, porque URLs acabam em logs.
- **Quem fala com a sessão:**
  - Só o técnico que pediu, **pela mesma conexão**: outra aba do mesmo técnico não injeta sinais nem encerra.
  - Só o agente do dispositivo da sessão.
  - O navegador não manda oferta, e o agente não manda resposta.
  - O status não volta para trás.
  - Um técnico que fecha a tela ou um agente que cai deixa a sessão `INTERROMPIDA`, e o outro lado é avisado.
  - Uma sessão abandonada (pendente além de 120 s, ou com o agente desconectado) é dada como interrompida no pedido
    seguinte.
- **Uma sessão em andamento por computador:** garantida por índice único filtrado
  (`IX_SessoesRemotas_DispositivoId_EmAndamento`).
- **TURN:** credenciais no formato "TURN REST API" do coturn: usuário `"<expira>:<sessão>"`, senha
  `Base64(HMAC-SHA1(segredo, usuário))`.
  - O SHA-1 é exigência do coturn, não escolha nossa. A credencial vale 10 min, e o segredo nunca sai do servidor.
  - Sem configuração (`AcessoRemoto:Stun`/`Turn`), só há candidatos locais, o que basta na mesma rede.
- **Auditoria:** `SESSAO_REMOTA_SOLICITADA`, `_ACEITA`, `_RECUSADA` e `_ENCERRADA`, com técnico, dispositivo, motivo,
  usuário local e mensagem final. A tabela `SessoesRemotas` guarda o histórico, mostrado na aba "Acesso remoto".
- **Navegador:** `@microsoft/signalr` 10.0.11 (MIT, mesma versão do servidor), carregado sob demanda. Não entra no
  pacote inicial.
  - O navegador responde à oferta do agente.
  - Candidatos que chegam antes da oferta ficam guardados.

**O que o teste real (Edge + API + agente em desenvolvimento) encontrou:**
- **O vídeo chegava e era decodificado** (1920×1080, 0 pacotes perdidos), **mas ficava parado**.
  - O Angular cria o `<video>` com `setAttribute`, e o atributo `muted` assim **não liga a propriedade `muted`**.
  - O navegador então trata o vídeo como "com som" e bloqueia o autoplay.
  - Correção: `video.muted = true` e `play()` explícito, com teste que falha sem a correção.
  - Os testes unitários não pegavam o problema, porque o jsdom não tem autoplay.
- Os candidatos mDNS (`*.local`) do navegador funcionaram com o SIPSorcery na mesma máquina.
- **Automação do diálogo de aceite:** o diálogo do `WTSSendMessage` pertence ao `csrss`.
  - O UIAutomation lê o texto, mas não expõe os botões como clicáveis.
  - `BM_CLICK` por Win32, a partir de um processo do usuário logado, funciona: foi assim que o teste respondeu.
  - Consequência: um programa que já roda como o usuário consegue "clicar Sim" por ele. Isso não abre brecha nova,
    porque um programa assim já vê a tela e controla o mouse desse usuário. A barra visível continua sendo a garantia
    de que o usuário percebe o acesso.

**Limitações conhecidas (parte 2):**
- Só visualização: mouse, teclado e cursor são da parte 3.
- O caminho como SYSTEM (`CreateProcessAsUserW`) **ainda não foi executado**: em desenvolvimento o agente não é
  SYSTEM e usa `Process.Start`. O teste real fica para o aceite instalado (parte 5), junto com o coturn.
- Não há limite de frequência para pedidos: depois de uma recusa, o técnico pode pedir de novo na hora. Cada pedido
  fica na auditoria.
- Sem TURN configurado, só funciona na mesma rede (ou com rota direta).

**Validação (parte 2):**
- Testes do agente:
  - WebRTC real entre dois pares SIPSorcery, com quadros H.264 reais e PLI;
  - o coordenador com o pipe e o helper reais;
  - a barra como janela Win32 real.
- Backend: integração com técnico e agente pelos hubs reais, mais um teste de contrato com o agente real.
- Testes de mutação:
  - pular o aceite, deixar a barra opcional, aceitar o token na URL em qualquer rota ou não conferir a conexão do
    técnico fazem testes falharem;
  - a última mutação passava na primeira rodada; o teste da "outra aba" foi acrescentado por causa disso;
  - no frontend, tirar `video.muted = true` faz teste falhar.
- Teste real no Edge, com o agente em desenvolvimento nesta máquina, em três desfechos: o técnico encerra, o usuário
  encerra na barra e o usuário nega.
  - Em todos: vídeo 1920×1080 avançando, barra com o nome do técnico (aparece também na imagem transmitida),
    histórico com a mensagem final certa, e nenhum processo ou janela sobrando.

## ADR-017 — Acesso remoto (Fase 4, parte 3): mouse, teclado e cursor (2026-12-12)

**Contexto:** a parte 3 deixa o técnico usar o mouse e o teclado do computador. Era preciso decidir como o usuário
autoriza o controle, por onde passam os eventos e como evitar tecla presa ou inundação de eventos.

**Decisões:**
- **O técnico escolhe no pedido** "Ver" ou "Ver e controlar" (escolha do responsável do projeto).
  - O diálogo de aceite diz qual dos dois ("VER a tela" / "VER E CONTROLAR (mouse e teclado)").
  - A barra diz "está vendo" ou "está **CONTROLANDO** esta tela".
  - Com controle, a barra ganha **"Só ver"**: o usuário tira o mouse e o teclado do técnico sem encerrar a sessão.
    O helper solta tudo, para de aplicar eventos e avisa o serviço (`ControleRetirado`); o servidor grava
    `ControleRetiradoEm`, audita `SESSAO_REMOTA_CONTROLE_RETIRADO` e avisa o técnico. Não há como pedir de volta: é
    preciso uma sessão nova, com novo aceite.
  - O pedido grava `Controle` na sessão, e a auditoria de pedido e aceite diz o modo.
- **Canal de dados WebRTC "entrada", aberto pelo agente** e só quando a sessão pediu controle.
  - Os eventos vão direto do navegador ao agente (DTLS), sem passar pela API.
  - Canais abertos pelo navegador são fechados e registrados em log; suas mensagens nunca viram entrada. O navegador
    também só aceita o canal "entrada" de uma sessão com controle.
  - Limitação do SIPSorcery 10.0.22: o fechamento de um canal criado pelo outro lado não chega ao navegador (o canal
    fica aberto lá, mas nada do que chega por ele é usado).
- **Protocolo:** JSON pequeno (até 256 caracteres), conferido campo a campo no agente (`ProtocoloEntrada`); o que
  estiver fora do formato é descartado (o primeiro descarte vai para o log).
  - Mover `{"t":"m","x","y"}` (0–1 sobre a imagem); botão `{"t":"b","b":0|1|2,"d","x","y"}`; roda
    `{"t":"w","d":±1..1200,"h"}` (convenção do Windows, positivo = cima/direita); tecla `{"t":"k","c":<KeyboardEvent.code>,"d"}`;
    soltar tudo `{"t":"r"}`.
  - Para o helper, cada evento vira 8 bytes (`EventoEntrada`, mensagem `Entrada` do pipe), conferidos de novo lá.
- **Teclado por scancode**, a partir de `KeyboardEvent.code` (tecla física): o layout que vale é o do computador
  remoto, inclusive ABNT2 (`IntlRo`, `NumpadComma`, `IntlBackslash`).
  - `SendInput` com `KEYEVENTF_SCANCODE` (+ `EXTENDEDKEY` nas teclas estendidas). Mouse com
    `ABSOLUTE | VIRTUALDESK`, mapeado para o monitor transmitido.
  - Fora da tabela: Pause e Ctrl+Alt+Del (a SAS não pode ser injetada por `SendInput`; fica para a parte 4, com a área
    de trabalho segura).
- **Nada fica apertado:** o helper guarda as teclas e os botões apertados e solta tudo ao receber "soltar tudo", no
  "Só ver", no fim da sessão e se o canal fechar. O navegador manda "soltar tudo" quando o vídeo perde o foco.
- **Ordem e limite:** uma fila com um único leitor mantém a ordem (o `SemaphoreSlim` não garante FIFO).
  - Balde de fichas de **250 eventos/s** por sessão; fila de 512, descartando o excedente.
  - Eventos de **soltar** passam sempre, mesmo acima do limite: descartá-los deixaria tecla presa.
  - Movimento do mouse no navegador: no máximo um por quadro (`requestAnimationFrame`), com o último ponto.
- **Cursor no vídeo:** a captura DXGI não inclui o cursor. O helper usa `PointerPosition` e `GetFramePointerShape`
  (monocromático, colorido e colorido com máscara) e desenha o cursor no quadro antes de codificar, restaurando a
  região sob o cursor anterior a partir da imagem original. Mudança só do cursor também gera quadro.
- **No navegador:** coordenadas descontam as faixas pretas do `object-fit: contain`; o vídeo recebe foco no clique.
  - Teclas, roda e menu de contexto têm o padrão do navegador cancelado só enquanto há controle. Esc não fecha o diálogo.
  - Em tela cheia, o Keyboard Lock (Chrome/Edge) deixa Alt+Tab, a tecla Windows e Esc irem para o computador.

**Limitações conhecidas (parte 3):**
- Janelas **elevadas** (administrador) e a área de trabalho segura (UAC, Ctrl+Alt+Del) não recebem a entrada: o UIPI
  bloqueia `SendInput` de um processo comum. O helper roda como o usuário; isso fica para a parte 4.
- Só o monitor 0 é transmitido e controlado (várias telas são da parte 4).
- Teclas sem `code` físico (algumas teclas virtuais de teclados de tela) são ignoradas.

**Validação (parte 3):**
- Agente: tradução do protocolo e da tabela de teclas, mapeamento do mouse para o monitor, `SendInput` real movendo o
  cursor, desenho dos três tipos de cursor, barra real com "Só ver", helper com pipe real (sem controle ignora,
  "Só ver", fim solta tudo, evento inválido encerra o helper), canal "entrada" real entre dois pares SIPSorcery.
- Backend: o modo chega ao agente e ao histórico; "Só ver" registra uma vez só, só com sessão ativa e com controle.
- Testes de mutação (todos pegos): soltar passando pelo limite, canal aberto pelo navegador virando entrada, helper
  controlando sem pedido de controle, servidor aceitando "Só ver" numa sessão sem controle; no frontend, aceitar o
  canal numa sessão sem controle e ignorar o "Só ver".
  - Uma mutação sobreviveu e é equivalente: repassar a fila de entrada mesmo sem controle. Sem controle, a sessão
    não aceita nada na fila (`Ativo = false`) e o helper ignora entrada; a condição só evita uma tarefa ociosa.
- Teste real no Edge, com o agente em desenvolvimento nesta máquina:
  - o diálogo disse "VER E CONTROLAR" e a barra "CONTROLANDO", com "Só ver";
  - o mouse do técnico em 30%×40% da imagem levou o cursor real a (576, 432) num monitor 1920×1080 (exato);
  - um clique pela imagem numa **janela de teste** criada pelo script, seguido de Shift+O, I, espaço, 4, 2, escreveu
    "Oi 42" nela;
  - o cursor aparece desenhado na imagem que o técnico vê;
  - depois do "Só ver": o cursor real não se mexeu e nenhuma tecla chegou, o vídeo continuou, a barra voltou a
    "está vendo" sem o botão, e o histórico mostrou "controle retirado pelo usuário";
  - o desfecho só de ver (parte 2) foi repetido: sem "Só ver" na barra e sem captura de mouse e teclado.

## ADR-018 — Acesso remoto (Fase 4, parte 4): não assistido, área de trabalho segura, sessões e Windows Server (2026-12-12)

**Contexto:** a parte 4 fecha o acesso remoto da especificação: acesso não assistido (com autorização prévia da
organização), tela de login, UAC e Ctrl+Alt+Del, várias sessões de usuário e o Windows Server. Ela é entregue em três
blocos com commit próprio: **4a** não assistido, **4b** área de trabalho segura, **4c** sessões e Windows Server.

**Decisões do responsável do projeto (2026-12-12):**
- **Ctrl+Alt+Del:** o instalador liga a política `SoftwareSASGeneration` (valor 1, só serviços) **somente** quando
  `ACESSO_NAO_ASSISTIDO=1`, e a desliga ao desinstalar ou ao desligar a trava. Sem a trava, o computador fica como está (4b).
- **Windows Server sem Media Foundation:** o recurso passa a ser exigido, com mensagem clara ao técnico
  (`Install-WindowsFeature Server-Media-Foundation`). Isso substitui a alternativa VP8 do ADR-015, cujo pacote
  (`SIPSorceryMedia.Encoders`) foi descontinuado (4c).
- **Várias sessões:** o técnico escolhe a sessão numa lista (usuário, console ou RDP, ativa ou desconectada); com uma
  só, ela é escolhida sozinha. O aceite e a barra aparecem na sessão escolhida (4c).
- **Teste como SYSTEM:** autorizado instalar o agente como serviço nesta máquina (com UAC aprovado pelo responsável),
  provocar um pedido de UAC e respondê-lo "Não" pelo controle remoto, e desinstalar no fim (4b).

**4a — Acesso não assistido (decisões técnicas, seguindo o ADR-015 e o padrão do terminal, ADR-014):**
- **Duas chaves**, as duas obrigatórias:
  - **trava local** `AcessoNaoAssistido` no `agent.json` (pasta só SYSTEM/Administradores), ligada pelo instalador
    (`ACESSO_NAO_ASSISTIDO=1`, caixa no EXE) ou por `JpHelpDesk.Agent.exe acesso-nao-assistido habilitar|desabilitar|status`.
    O agente a informa a cada conexão e no heartbeat seguinte a uma mudança (`Dispositivos.AcessoNaoAssistidoHabilitado`),
    e **a confere de novo em cada pedido**: com ela bloqueada, recusa mesmo que o servidor mande;
  - **permissão por pessoa** `Usuarios.AcessoNaoAssistido`, concedida por um ADMIN a ADMIN ou TÉCNICO (desligada por
    padrão, apagada se a pessoa vira USUARIO). **Retirar a permissão encerra na hora** as sessões não assistidas
    dela em andamento.
- **Sem pergunta, mas nunca oculto:** a barra aparece igual, com "Acesso remoto NÃO ASSISTIDO (sem pedir licença)",
  "Só ver" (com controle) e "Encerrar". O pedido escolhe "ver" ou "ver e controlar" como no assistido.
- **Modo na sessão:** `SessoesRemotas.Modo = NAO_ASSISTIDO`, sem `AceitaEm`; auditoria `SESSAO_REMOTA_INICIADA_SEM_ACEITE`
  (com quem estava na tela) no lugar de `_ACEITA`, e `PERMISSAO_ACESSO_NAO_ASSISTIDO_CONCEDIDA`/`_REVOGADA`.
- **No navegador:** a opção "Sem pedir licença" só aparece para quem tem a permissão, e só em computador com a trava
  liberada; a API confere as duas coisas de qualquer forma.
- Sem usuário logado (tela de login): ver a 4b.

**Limitações conhecidas (4a):**
- Desligar a trava local no meio de uma sessão não derruba a sessão já aberta (vale para os pedidos seguintes); quem
  está na máquina pode encerrar pela barra, e retirar a permissão do técnico encerra na hora.
- As propriedades novas do instalador foram compiladas, mas a instalação real com `ACESSO_NAO_ASSISTIDO=1` acontece
  no teste elevado da 4b.

**Validação (4a):**
- Agente: recusa com a trava bloqueada (sem perguntar nem abrir o helper), não pergunta com ela liberada, a barra
  real diz "NÃO ASSISTIDO", pedido assistido pergunta mesmo com a trava liberada (com e sem controle), instalador e
  comando gravam a trava sem mexer na do terminal.
- Backend: permissão (ADMIN concede/retira, USUARIO recusado, técnico não se concede, rebaixar apaga), as duas chaves
  no pedido, fluxo sem `AGUARDANDO_ACEITE` e com auditoria, retirada encerrando a sessão; contrato com o agente real
  (a trava chega ao painel no heartbeat, e um pedido não assistido com controle chega com os dois campos).
- Testes de mutação (todos pegos no fim): servidor sem conferir a permissão, servidor sem conferir a trava do
  computador, retirar a permissão sem encerrar sessões, agente sem conferir a trava local, opção na tela sem a trava,
  pedido sem conferir a permissão na tela.
  - Uma mutação **passou na primeira rodada**: o agente pular o aceite também em pedido assistido **com controle**.
    Os testes de controle davam "Sim" automático e não conferiam a pergunta. O teste passou a cobrir os dois casos,
    e a mutação agora é pega.
- Teste real no Edge, com o agente em desenvolvimento nesta máquina (trava ligada pelo comando novo, permissão dada
  pela API):
  - o detalhe do computador mostrou "Acesso não assistido: Liberado"; a opção apareceu com o aviso;
  - **nenhum diálogo de aceite** apareceu; a barra disse "Acesso remoto NÃO ASSISTIDO (sem pedir licença): Técnico de
    Suporte está CONTROLANDO esta tela", com "Só ver" e "Encerrar";
  - o ADMIN retirou a permissão pela API no meio da sessão: o técnico viu "Encerrada: Administrador retirou a
    permissão...", a barra sumiu da tela, e a auditoria e o histórico registraram tudo;
  - depois, com a trava desligada, o teste do controle assistido (parte 3) passou de novo inteiro.

**4b — Área de trabalho segura (decisões técnicas):**
- **O helper segue a área de trabalho de entrada.** Captura DXGI, `SendInput` e janelas valem para a área de trabalho
  da *thread*. Antes de cada captura e de cada evento de entrada, a thread vai para a área de trabalho que está na tela
  (`OpenInputDesktop` + `SetThreadDesktop`): `Default` ou `Winlogon` (tela de login, bloqueio, Ctrl+Alt+Del e
  UAC seguro). Se ela mudou, a duplicação DXGI é recriada. Só o SYSTEM abre a Winlogon; fora do serviço nada muda e a
  captura avisa que a área segura só é vista com o agente instalado.
- **Janelas de administrador:** como SYSTEM, o UIPI não bloqueia o `SendInput` do helper.
- **A barra em toda área de trabalho:** a primeira é criada na do processo (sem ela, nada é transmitido). A cada 0,5 s,
  se a área de trabalho de entrada é nova, uma barra a mais é criada lá e fica até o fim. "Encerrar" e "Só ver" valem
  uma vez em qualquer barra, e "Só ver" atualiza todas. A thread de uma barra em outra área de trabalho é MTA: no STA o
  COM cria uma janela oculta e o `SetThreadDesktop` falha (erro 170).
- **Tela de login sem ninguém conectado:** só no não assistido e só como SYSTEM, na sessão do console. O usuário local
  aparece como "(tela de login: ninguém conectado)". O assistido continua recusado (não há a quem perguntar).
- **Ctrl+Alt+Del:** mensagem `{"t":"cad"}` do botão "Ctrl+Alt+Del", que só aparece com controle e com a trava do
  computador. Vai pela fila de entrada (na ordem), mas é tratado **no serviço** com `SendSAS`: o `SendInput` não
  gera a sequência e o helper recusa esse tipo de evento. O agente exige controle ativo e a trava liberada, aceita no
  máximo um a cada 2 s e registra no log.
- **Política `SoftwareSASGeneration`:** ligar acrescenta "serviços" ao que houver (0→1, 2→3); desligar tira só isso
  (1→apaga, 3→2). É ligada pelo `configurar` do MSI com `ACESSO_NAO_ASSISTIDO=1` e pelo comando
  `acesso-nao-assistido habilitar`; desligada por `desabilitar`, por `ACESSO_NAO_ASSISTIDO=0` e na desinstalação
  (só se a trava estava liberada). Em desenvolvimento (pasta não protegida) a política não é tocada.

**Limitações conhecidas (4b):**
- Se um administrador já tinha ligado "serviços" na política por conta própria, desligar a trava (ou desinstalar) também
  o desliga.
- Uma mutação quase equivalente sobreviveu: conferir o controle de novo na fila antes do Ctrl+Alt+Del. Sem controle, a
  entrada já é descartada ao chegar; a conferência só cobre a corrida estreita entre um Ctrl+Alt+Del já na fila e o
  "Só ver".
- A tela de login **sem ninguém conectado** foi coberta só por testes automáticos (deslogar o usuário não foi feito no
  teste real); a área de trabalho Winlogon em si foi testada de verdade (UAC e Ctrl+Alt+Del).

**Validação (4b):**
- Agente: tela de login só no não assistido como SYSTEM; Ctrl+Alt+Del pelo serviço (uma vez, nunca ao helper, recusado
  com a trava bloqueada ou depois do "Só ver"); barra em várias áreas de trabalho (falsas) e barra real criada numa
  área de trabalho aberta; troca real de área de trabalho; política no registro (numa chave temporária do usuário),
  comando e desinstalação. Frontend: o botão só aparece com controle e trava, e manda `{"t":"cad"}`.
- Mutações pegas: Ctrl+Alt+Del sem a trava, sem o intervalo, indo ao helper; tela de login no assistido ou sem SYSTEM;
  barras sem propagar o "Só ver" ou encerrando duas vezes; política apagando a acessibilidade, desinstalação desligando
  sempre, comando sem desligar; no frontend, o botão sem a trava ou sem controle.
- Teste real com o agente **instalado como serviço** (MSI/EXE em Release com `ACESSO_NAO_ASSISTIDO=1`):
  - instalação, trava, política (ausente→1), painel e serviço como LocalSystem;
  - o helper abriu como SYSTEM pelo `CreateProcessAsUser` (primeira vez de verdade) e a barra disse "NÃO ASSISTIDO …
    CONTROLANDO";
  - o teclado remoto escreveu "Adm 7" numa **janela de teste aberta como administrador**;
  - `desabilitar` tirou a política e `habilitar` a recolocou; a desinstalação deixou a política como antes (ausente),
    sem sobras, e o dispositivo de teste foi revogado.
  - **Ctrl+Alt+Del:** o botão abriu a tela de segurança do Windows; o quadro que o técnico recebeu mostra a tela
    Winlogon ("Bloquear, Trocar usuário… Cancelar") **com a barra por cima**; o Esc remoto a fechou; o Visualizador de
    Eventos registrou "enviou Ctrl+Alt+Del".
  - **UAC:** nesta máquina o UAC eleva sem perguntar (`ConsentPromptBehaviorAdmin=0`, `PromptOnSecureDesktop=0`). O
    responsável aprovou ligá-lo só durante o teste (5/1, restaurado a 0/0 no fim). Um `cmd` comum pediu elevação; o
    pedido apareceu na área de trabalho segura, com a barra por cima, no quadro do técnico; o clique remoto no "Não"
    (pela imagem) cancelou o pedido em 0,5 s, e uma marca gravada só pelo processo elevado confirmou que nada foi
    elevado. Uma rodada anterior, sem essa marca, registrou o pedido como aceito; a causa não foi determinada (o cursor
    estava sobre o "Não") e a rodada com a marca, que é a prova direta, passou.
  - No fim de cada rodada: desinstalado sem sobras, política e UAC de volta ao que eram, dispositivo revogado.

**4c — Sessões do Windows e Windows Server (decisões técnicas):**
- **Lista de sessões:** o agente lista as sessões com `WTSEnumerateSessionsW` (sem a 0; ativas, conectadas e
  desconectadas; a do console mesmo sem usuário, que é a tela de login; as outras só com usuário). Cada uma vai com o
  número no Windows, `DOMINIO\usuário`, tipo `CONSOLE` ou `RDP` e estado `ATIVA` ou `DESCONECTADA`. A lista segue na
  identificação de cada conexão e de novo no heartbeat quando muda. São no máximo 64.
- **No servidor, só em memória:** a lista fica em `ConexoesAgentes`, junto com o status online. É um dado do momento,
  por isso não tem migração. Vale só a lista da conexão aberta e ela some quando a última conexão cai ou o dispositivo
  é derrubado. A identificação recusa lista com mais de 64 itens, número < 1, tipo ou estado desconhecido, usuário
  com mais de 256 caracteres ou sessão repetida. `DispositivoResponse.sessoesWindows` mostra a lista.
- **Escolha:** `IniciarSessao` aceita `sessaoWindows`.
  - O servidor confere que a sessão está na lista e está ativa, repassa o número ao agente e a auditoria registra
    "(sessão N do Windows, RDP, usuário)".
  - **O agente confere de novo**, porque a lista pode ter mudado. Ele recusa sessão que sumiu, sessão desconectada
    (não há tela nem quem responda) e outra sessão quando não roda como SYSTEM.
  - Sessão sem usuário só serve no não assistido como SYSTEM (tela de login, 4b).
  - O aceite, o helper e a barra vão para a sessão escolhida.
- **Sem escolha** (uma sessão só, ou agente antigo):
  - vale a tela física com usuário;
  - senão, a única sessão ativa com usuário (servidor só com RDP);
  - senão, a tela de login (não assistido);
  - com duas ou mais sessões com usuário e ninguém na tela física, o agente pede para escolher.
- **Na tela:** a lista aparece só com duas ou mais sessões.
  - As desconectadas ficam desabilitadas, com "(desconectada — sem tela)".
  - Começa pela tela física com alguém, depois por outra sessão com alguém, por último pela tela de login.
- **Ctrl+Alt+Del só no console:** o `SendSAS` age na tela física. Numa sessão RDP o pedido é ignorado e fica no log.
  Quem está na sessão RDP usa Ctrl+Alt+End no próprio cliente.
- **Captura GDI em sessão RDP:** a Duplicação da Área de Trabalho (DXGI) não existe em sessão remota. Quando a sessão é
  remota (`SM_REMOTESESSION`) e o DXGI não lista monitores ou não abre, o helper usa `BitBlt` numa DIB de 32 bits,
  desenha o cursor com `DrawIconEx` e só manda quadro quando a imagem muda. Os monitores vêm de `EnumDisplayMonitors`.
  No console nada muda.
- **Media Foundation obrigatório** (substitui a alternativa VP8 do ADR-015). Sem ele, o helper avisa com o que fazer e
  a mensagem chega ao técnico como motivo da falha (antes era genérica):
  - no Windows Server: `Install-WindowsFeature Server-Media-Foundation` e reiniciar;
  - no Windows N/KN: o Media Feature Pack.
  - A falta da DLL também cai nessa mensagem.

**Limitações conhecidas (4c):**
- **RDP não foi testado ao vivo:** abrir uma sessão RDP nesta máquina (loopback) desconectaria o console de quem a usa.
  A escolha da sessão foi testada de ponta a ponta com sessões informadas pelo agente. A enumeração real e a captura
  GDI real foram testadas no console. A primeira sessão RDP de verdade fica para o teste do instalador na parte 5.
- A lista da tela é a do momento em que o detalhe foi aberto. Se mudou, o servidor ou o agente recusam com uma
  mensagem para atualizar.
- Captura GDI é mais lenta que a DXGI (cópia completa a cada quadro); serve para o suporte, não para vídeo.
- Ctrl+Alt+Del não funciona em sessão RDP (limite do Windows: o SAS remoto é do cliente RDP).

**Validação (4c):**
- Agente:
  - sessão RDP escolhida recebe pergunta, helper e usuário local;
  - recusas sem perguntar (sessão que sumiu, desconectada ou fora do alcance sem SYSTEM);
  - sessão sem usuário só no não assistido como SYSTEM;
  - ordem de escolha sem pedido; duas sessões com usuário pedem escolha;
  - Ctrl+Alt+Del ignorado em RDP;
  - erro do helper (sem Media Foundation) vira a mensagem final;
  - testes reais: `WTSEnumerateSessions` lista a sessão atual com o usuário; a captura GDI lista os mesmos monitores
    do DXGI e captura a tela; no console continua o DXGI.
- Backend:
  - a lista aparece no dispositivo, é substituída na nova identificação e some quando o agente cai;
  - identificação inválida é recusada (seis casos e os limites que ainda valem);
  - a sessão escolhida chega ao agente e à auditoria; sem escolha, chega vazia;
  - inexistente, desconectada ou inválida é recusada sem criar sessão;
  - teste com o agente real: a sessão que entra depois chega no heartbeat e a escolha volta ao runtime;
  - `ConexoesAgentes` só aceita a lista da conexão aberta e a limpa.
- Frontend: sem lista com uma sessão; lista com desabilitada e console pré-escolhido; envio da escolhida; preferência
  por sessão com usuário; botão desabilitado só com desconectadas.
- Mutações:
  - Pegas no agente: sem conferir o alcance, a desconectada ou a sessão sem usuário; Ctrl+Alt+Del sem conferir o
    console; erro do helper ignorado; "única sessão" com mais de uma ou fora do alcance; mensagem de Server trocada.
  - Pegas no backend: sem conferir a desconectada; sem repassar ao agente; limites de número, quantidade, usuário e
    repetição; sem limpar ao desconectar; lista aceita de conexão que caiu. Esta última **passou na primeira rodada**:
    o teste não tinha uma conexão antiga informando enquanto outra seguia aberta. O caso foi acrescentado e a mutação
    agora é pega.
  - Pegas no frontend: desconectada habilitada, sem preferência por sessão com usuário, escolha enviada com uma sessão
    só, pedir sem sessão ativa.
  - Uma equivalente sobreviveu: a guarda "offline não mostra sessões" em `DispositivoResponse`. `ConexoesAgentes` já
    limpa a lista quando o dispositivo cai, então a guarda é só defesa extra.
  - Uma mutação não compila, porque o compilador já obriga a conferência: tirar a checagem de nulo da sessão escolhida.
- Achado no próprio teste de mutação: o script restaurava o arquivo com a data antiga, e o build incremental reusava o
  binário mutante. Isso só afetava a rodada seguinte à última mutação. O script passou a atualizar a data, e as suítes
  completas foram rodadas de novo depois.

## ADR-019 — Acesso remoto (Fase 4, parte 5): coturn, relay no CI e aceite instalado (2026-12-12)

**Contexto:** a parte 5 fecha a Fase 4. Três peças faltavam:
- o TURN que o ADR-015 previu, para quando o navegador e o computador não se alcançam direto;
- a prova de que o relay funciona;
- o teste de aceite com o agente instalado no modo assistido.

O Docker não está instalado nesta máquina, então o relay só pode ser provado no GitHub Actions.

**coturn no docker-compose:**
- `coturn/coturn:4.19.2` no perfil opcional `turn` (`docker compose --profile turn up -d`). O `docker compose up` comum
  não muda.
- **Rede do host**, como o coturn recomenda, porque uma faixa grande de portas pelo NAT do Docker fica lenta. Por isso
  roda só em Linux. Portas: 3478 UDP/TCP e 49160-49260 UDP.
- **Variáveis:** `TURN_IP` (endereço que os dois lados alcançam) e `TURN_SEGREDO` (32+ caracteres). Sem elas, o
  contêiner não sobe.
  - A API monta `stun:`/`turn:` (UDP e TCP) a partir delas.
  - Sem elas, a API não oferece TURN. Entradas em branco são ignoradas pelo `ServidoresIce`.
- **Segredo fora da linha de comando:** ele vai para um arquivo só do processo (umask 077) e é lido com `-c`. A linha
  de comando aparece para outros usuários do host.
- **Endurecimento:**
  - só `use-auth-secret` (credencial de 10 min da API);
  - `--no-tls` (o agente não usa `turns:`, ADR-015);
  - `--no-tcp-relay`, `--no-multicast-peers`, cotas por usuário e total, sem a versão no `SOFTWARE`;
  - **destinos internos negados** (0/8, 10/8, 100.64/10, 127/8, 169.254/16, 172.16/12, 192.168/16, ::1, fc00::/7 e
    fe80::/10), com exceção do próprio `TURN_IP`. Assim o relay só liga clientes e não vira porta para a rede
    interna; a exceção deixa os dois lados se falarem relay com relay.
  - Na 4.19, DTLS e a CLI de administração já vêm desligados (as opções `--no-dtls` e `--no-cli` foram removidas).

**Relay no CI (job `relay`, Linux):**
- O código WebRTC do agente (SIPSorcery) não depende do Windows. O projeto de testes do agente é compilado com
  `EnableWindowsTargeting` e roda só `RelayTurnTests` contra o coturn **do próprio compose**.
- **Os dois lados só com candidatos do relay.** O agente usa um construtor interno de `ConexaoWebRtc` com
  `iceTransportPolicy = relay`, que a produção não usa. O "navegador" do teste é um peer SIPSorcery também forçado ao
  relay.
- **Testes:**
  - vídeo (H.264 Annex B sintético) do agente ao navegador e mensagem de entrada pelo canal de dados no sentido
    contrário, com todos os candidatos `typ relay`;
  - credencial com segredo errado e credencial vencida não ganham relay. O log do coturn mostra os motivos certos:
    "message integrity does not match any auth secret" e "have expired".
- A credencial é calculada com a mesma fórmula da API. O teste do backend confere essa fórmula, e o do relay prova que
  o coturn configurado a aceita.
- `-failSkips`: se as variáveis do TURN não chegarem ao teste, o job falha, em vez de passar com o teste ignorado.
- **Achados no CI:**
  1. `--no-dtls` não existe mais na 4.19.
  2. `-n` ("sem arquivo de configuração") desligava o arquivo do segredo, e **toda** credencial era recusada. O teste
     positivo pegou; o negativo tinha passado pelo motivo errado. Por isso os dois existem.

**Correção de segurança no caminho:** o CI estava vermelho desde a 4b por `Microsoft.Bcl.Cryptography 10.0.2`
(CVE-2026-128145). Também o runtime embutido no instalador foi fixado em 10.0.16 (ver a atualização no ADR-008).

**Aceite instalado (assistido):**
- **Instalação:**
  - MSI/EXE em Release, sem `ACESSO_NAO_ASSISTIDO`; serviço LocalSystem;
  - trava do não assistido e terminal bloqueados; política SAS intocada;
  - o painel mostra a **sessão real** do Windows lida pelo serviço como SYSTEM (console, ativa, usuário certo).
- **E2E no Edge:**
  - sem lista de sessões, porque há uma só;
  - **pedido de aceite enviado pelo serviço** ("VER E CONTROLAR", motivo, 60 s), respondido "Sim";
  - barra "CONTROLANDO";
  - mouse no ponto certo e "Oi 42" numa janela de teste;
  - **"Só ver" clicado na barra:** o controle saiu, o cursor parou, nenhuma tecla passou e o vídeo seguiu;
  - histórico com "controle retirado pelo usuário".
- **Desinstalação:** sem sobras, nenhuma exclusão pendente, nenhum helper, dispositivo revogado. Máquina como antes
  (UAC 0/0, sem certificado de desenvolvimento).
- **Achados do aceite:**
  - O roteiro conferia as sessões no instante em que o agente ficava online, antes de a identificação chegar. Agora
    espera até 30 s. Não era defeito do agente.
  - **A barra como SYSTEM não aceita cliques de programas do usuário.** O UIPI bloqueia `BM_CLICK` e `SendInput` de
    integridade menor. O clique físico do usuário passa normalmente, porque o UIPI não bloqueia entrada de hardware.
    O teste passou a clicar no "Só ver" **pelo controle remoto**, o que exercita o botão de verdade.
  - **Coordenadas com DPI:** esta tela está em 150%. Lida sem consciência de DPI, a posição da janela do processo
    SYSTEM vinha em pixels lógicos, e o primeiro clique caiu no texto da barra (o quadro do vídeo mostrou isso). O
    roteiro passou a ler a posição com DPI por monitor.
  - Uma hipótese errada foi descartada: "a barra sai 1,5× maior como SYSTEM". Ela tem 144 px **porque** a tela está em
    150%, igual como usuário comum. A alteração feita com base nessa hipótese foi desfeita.
  - Novo teste da barra com **clique real por `SendInput`** no "Só ver". Antes só havia `BM_CLICK`. Os testes que
    movem o cursor real foram postos numa coleção sem paralelismo, depois de um deles atrapalhar o outro.

**Limitações conhecidas (parte 5):**
- **RDP ao vivo continua sem teste.** Ele precisa de outra máquina ou VM, porque nesta o RDP desconectaria o console.
  A escolha de sessão, a lista real e a captura GDI foram testadas como descrito no ADR-018.
- As regras que negam destinos internos estão configuradas, mas nenhum teste as exercita (o relay do teste usa o
  próprio `TURN_IP`, que é liberado).
- O relay do CI usa o SIPSorcery dos dois lados. O WebRTC do navegador pelo relay não roda no CI; no navegador, o
  relay é o comportamento padrão do WebRTC.
- O coturn do compose é só para Linux (rede do host). Atrás de NAT, falta acrescentar `--external-ip`.
- O aceite instalado foi no modo assistido. O não assistido, a tela segura, o UAC e o Ctrl+Alt+Del instalados foram
  aceitos na 4b.

**Validação (parte 5):**
- CI: o job `relay` passou com o coturn do compose. O compose com o perfil `turn` é validado no job do Docker.
- Agente: 361 testes (3 ignorados localmente: os 2 do relay, que rodam no CI, e 1 anterior). Backend: 172. Frontend:
  138 (sem mudança).
- Aceite instalado: 0 falhas na rodada completa com o código da barra original.

## ADR-020 — Recursos RMM (Fase 5): plano e decisões (2026-12-12)

**Contexto:** a Fase 4 foi aceita em 2026-12-12. A especificação da Fase 5 pede:
- processos;
- serviços;
- transferência de arquivos;
- alertas;
- monitoramento contínuo;
- histórico;
- auditoria.

As regras gerais continuam: nada de execução irrestrita, nada de acesso oculto, nenhum banco paralelo, nenhuma
duplicação do HelpDesk.

**Decisões (aprovadas pelo responsável do projeto, todas as opções recomendadas):**
1. **Processos e serviços.** Ver a lista é permitido a quem já vê o dispositivo. Agir exige duas coisas, no mesmo
   modelo do Terminal (ADR-014):
   - a **permissão própria "Gerenciamento remoto"** por pessoa (o ADMIN concede);
   - a **trava local `GERENCIAMENTO_REMOTO=1`** no instalador (desligada por padrão; o servidor não liga).

   "Agir" quer dizer encerrar um processo ou iniciar, parar e reiniciar um serviço. A permissão é separada da do
   Terminal para que seja possível liberar, por exemplo, reiniciar um serviço sem liberar comandos.
2. **Transferência de arquivos pela API.**
   - Blocos pelo canal já autenticado do agente, nos dois sentidos, até 100 MB.
   - O servidor **não guarda** o arquivo; registra nome, caminho, tamanho e SHA-256 na auditoria.
   - Exige permissão por pessoa e a trava local `TRANSFERENCIA_ARQUIVOS=1`.
3. **Alertas.** As regras disparam em quatro casos: máquina offline; CPU, RAM ou disco acima do limite por um tempo;
   serviço monitorado parado. O alerta aparece no painel e **abre um chamado** no HelpDesk, ligado ao dispositivo,
   em vez de uma fila paralela. Quando a situação normaliza, o alerta é resolvido e isso entra no histórico do
   chamado. Não há e-mail, para evitar custo e mais um segredo.
4. **Monitoramento contínuo.** O agente envia CPU, RAM e disco a cada 1 minuto. As amostras ficam 30 dias e depois
   são apagadas automaticamente.

**Entrega em partes**, cada uma testada e com commit próprio:
- **5a:** processos e serviços.
- **5b:** transferência de arquivos.
- **5c:** monitoramento contínuo e histórico (métricas, gráfico, retenção).
- **5d:** alertas e chamados automáticos.
- **5e:** auditoria (tela com filtros cobrindo os novos eventos) e teste de aceite com o agente instalado.

Os detalhes de cada parte entram neste ADR quando ela for feita.

### Parte 5a — Processos e serviços (2026-12-12)

**Como funciona:**
- **Pedido e resposta por ID.** O servidor manda `ListarProcessos`, `ListarServicos` ou `ExecutarAcaoGerenciamento`
  com um `PedidoId`; o agente trabalha em segundo plano e responde por um método do hub (`ResponderProcessos`,
  `ResponderServicos`, `ResponderAcaoGerenciamento`). Não usamos "client results" do SignalR porque um handler
  longo no cliente .NET (reiniciar um serviço pode levar até 60 s) prenderia o laço de recepção da conexão.
- **`PedidosAgente` (singleton no servidor):** aceita a resposta só do mesmo dispositivo e do mesmo tipo de pedido;
  no máximo 4 pedidos pendentes por dispositivo; sem resposta → 504 (listas esperam 20 s, ações 75 s); se o agente
  desconecta, os pedidos dele falham na hora com 409 "O computador desconectou antes de responder.".
- **Tamanho de mensagem:** 512 KB só no hub dos agentes (`AddHubOptions<AgentesHub>`); o hub dos técnicos segue com
  64 KB. Limites: 2000 processos, 1000 serviços, nomes até 256 caracteres; o servidor valida tudo de novo.
- **Lista de processos:** `WTSEnumerateProcessesExW` (nome, sessão, usuário pelo SID, tempos de CPU lidos duas vezes
  com ~1 s de intervalo) + memória e início pelo `System.Diagnostics.Process`. O PID 0 (processo ocioso) fica de
  fora: a "CPU" dele é o tempo livre e aparecia no topo da lista (achado do E2E).
- **Encerrar processo** confere nome **e** horário de início (±1 s), para não matar outro processo que reaproveitou o
  PID. Recusados sempre: PID ≤ 4; processos essenciais do Windows (`csrss`, `lsass`, `winlogon`, `services`,
  `smss`, `wininit`...); processos marcados como críticos (`IsProcessCritical`; se a consulta falha, conta como
  crítico); o próprio agente.
- **Serviços** (`ServiceController`): iniciar, parar (os dependentes param junto e são listados na mensagem) e
  reiniciar, com 30 s de espera em cada etapa. Recusados: o serviço do próprio agente, iniciar um serviço desabilitado,
  parar um serviço que não aceita parada.
- **Autorização da ação:** permissão "Gerenciamento remoto" da pessoa (negação auditada) → motivo obrigatório →
  dispositivo ativo → trava `GERENCIAMENTO_REMOTO=1` informada pelo agente → online. O agente confere a trava de novo
  em cada ação e registra cada uma no Event Log. Uma ação por vez no agente; limite de taxa `PoliticaLimiteComandos`.
- **Auditoria:** `PROCESSO_ENCERRADO`, `SERVICO_INICIADO/PARADO/REINICIADO`, `ACAO_GERENCIAMENTO_FALHOU`,
  `GERENCIAMENTO_NEGADO`, `PERMISSAO_GERENCIAMENTO_CONCEDIDA/REVOGADA`. O resultado é gravado mesmo se o técnico
  fechar a página (sem cancelamento).
- **Tela:** aba "Processos e serviços" no detalhe do dispositivo, com filtro, ordenação, confirmação com motivo e
  aviso de "só leitura" quando falta a permissão ou a trava.

**Testes:** agente 393 (3 pulados), incluindo testes reais no Windows (listar, encerrar um `ping.exe` iniciado pelo
próprio teste, recusar nome/início errados e processos essenciais, listar serviços); backend 193 (19 de
`GerenciamentoTests` e 2 com o agente real); frontend 152. Mutação: 8 mutantes no agente e 5 no backend, todos
mortos. E2E no navegador com o agente de desenvolvimento: mais de 330 processos reais, `csrss` recusado, o `ping.exe`
do script encerrado e auditado.

**Achados do E2E corrigidos:** PID 0 no topo da lista; o 504 mostrava "Não foi possível conectar ao servidor" (agora
mostra o detalhe do ProblemDetails); botões de serviço cortados (viraram ícones com dica); o resultado de uma ação
continuava visível ao trocar de lista.

**Limitação:** iniciar e parar um serviço de verdade exige o agente como SYSTEM; isso entra no teste de aceite
instalado (5e), com um serviço inofensivo escolhido junto com o responsável.

### Parte 5b — Transferência de arquivos (2026-12-12)

**Como funciona:**
- **Mesmo canal da 5a.** O servidor manda `PedidoArquivo` com um `PedidoId` e o agente responde por
  `ResponderArquivo`. Operações: `LISTAR_PASTA`, `ABRIR_LEITURA`, `LER_BLOCO`, `ABRIR_ESCRITA`, `ESCREVER_BLOCO`,
  `CONCLUIR_ESCRITA` e `CANCELAR`.
- **Blocos de 256 KB, puxados pelo servidor.** O servidor só pede (ou manda) o próximo bloco depois de entregar o
  anterior. Assim a velocidade se ajusta sozinha à mais lenta das pontas, e o servidor guarda no máximo um bloco na
  memória. Em base64 no JSON do SignalR, 256 KB viram cerca de 350 KB, abaixo do limite de 512 KB do hub dos
  agentes. Nada é gravado no disco do servidor.
- **Integridade:** as duas pontas calculam o SHA-256 enquanto os blocos passam. No download, o agente manda o SHA
  com o último bloco. No envio, o servidor manda o SHA dele no `CONCLUIR_ESCRITA` e o agente só dá o nome final ao
  arquivo se o tamanho e o SHA conferem.
- **Endpoints:** `GET api/dispositivos/{id}/arquivos?caminho=` (lista; sem caminho, as unidades);
  `POST .../arquivos/download` (caminho + motivo; resposta com `Content-Length` e `filename*`);
  `POST .../arquivos/envio?pasta&nome&motivo` (corpo `application/octet-stream`). Acima de 100 MB → 413.
  Se a cópia falha no meio do download, a conexão é abortada, para o navegador não guardar um arquivo truncado.
- **nginx:** um `location` próprio para download e envio, com `client_max_body_size 101m` e
  `proxy_request_buffering off` / `proxy_buffering off`. Sem isso o nginx gravaria o arquivo inteiro num arquivo
  temporário antes de repassar.
- **Autorização:** permissão "Transferência de arquivos" da pessoa (negação auditada) → motivo para enviar e baixar
  → dispositivo ativo → trava `TRANSFERENCIA_ARQUIVOS=1` informada pelo agente → online. O agente confere a trava
  de novo em cada pedido. Se a trava for desligada no meio de uma transferência, ela é encerrada e o parcial é
  apagado.
- **Proteções no agente (`ArquivosWindows`):**
  - Aceita só caminhos locais `X:\`. Recusa UNC, `\\?\`, `\\.\`, fluxos alternativos (`:`), curingas, `.` e `..`,
    nomes terminados em ponto ou espaço, caracteres de controle e caminhos com mais de 1024 caracteres.
  - Pastas protegidas: os dados do agente, `System32\config`, `ProgramData\Microsoft\Crypto` e
    `System32\Microsoft\Protect` (nem leitura nem gravação); `%windir%` e a pasta de instalação do agente (só
    leitura). A regra vale para o caminho pedido **e** para o caminho real lido do handle aberto
    (`GetFinalPathNameByHandleW`). Uma junção que aponte para uma pasta protegida é recusada.
  - O envio grava em `.{guid}.jphd-parcial` na mesma pasta e só no fim renomeia, sem sobrescrever. Se já existe um
    arquivo com o nome, a resposta é 409. Nomes reservados (`CON`, `NUL`, `COM1`...) são recusados, e o espaço livre
    é conferido antes.
  - A leitura abre o arquivo compartilhando leitura, gravação e exclusão, para copiar arquivos em uso (logs).
  - No máximo 2 transferências abertas. Uma transferência parada por 2 minutos, ou cuja conexão caiu, é fechada e o
    parcial é apagado. Um bloco fora de ordem também encerra a transferência.
- **Auditoria:** `ARQUIVO_BAIXADO` e `ARQUIVO_ENVIADO` com caminho, tamanho e SHA-256; `TRANSFERENCIA_FALHOU` (com
  "interrompido em X de Y bytes" quando cai no meio); `TRANSFERENCIA_NEGADA`;
  `PERMISSAO_TRANSFERENCIA_CONCEDIDA/REVOGADA`. Caminho, tamanho e SHA vêm primeiro no detalhe, porque o detalhe é
  cortado em 1000 caracteres.
- **Instalador:** caixa "Transferência de arquivos" no bundle e propriedade `TRANSFERENCIA_ARQUIVOS`. Com quatro
  travas, o comando de configuração passou de 255 caracteres, o máximo do campo `Target` de uma ação customizada
  (ICE03). Os argumentos das travas foram para uma propriedade separada (`ArgumentosTravas`).
- **Tela:** aba "Arquivos" no detalhe do dispositivo, com trilha de pastas, "Ir para", filtro, baixar e enviar com
  confirmação e motivo, barra de progresso e a mensagem de erro do agente.

**Testes:** agente 452 (3 pulados), incluindo 31 testes reais no disco (junção com `mklink /J`, arquivo em uso,
corrida no `Concluir`, arquivo esparso acima de 100 MB recusado); backend 212 (17 de `ArquivosTests` e 2 com o agente
real e um disco em memória, porque o CI do backend roda no Linux); frontend 164. E2E no navegador com o agente de
desenvolvimento: envio de 100 MB em 2,5 s e download em 1,9 s com o SHA-256 conferido, nada parcial sobrando,
arquivo existente não sobrescrito, pasta de dados do agente e junção para ela recusadas, baixar e enviar pela tela e
auditoria conferida.

**Achados corrigidos (E2E e testes):** um envio acima de 100 MB respondia 400; agora responde 413, como o Kestrel. A regra de
pasta protegida passou a valer também antes de abrir: sem isso, um técnico sem privilégio recebia "acesso negado" do
Windows em vez da mensagem do agente.

**Limitação:** a cópia de arquivos de outros usuários e de pastas do sistema depende do agente como SYSTEM; isso
entra no teste de aceite instalado (5e).

### Parte 5c — Monitoramento contínuo e histórico (2026-12-13)

**Como funciona:**
- **No agente:** a cada minuto, o `AmostradorMetricas` mede, sem WMI:
  - a CPU, como média do minuto inteiro (diferença entre duas leituras de `GetSystemTimes`). Um pico de 1 s não
    parece um minuto de CPU cheia;
  - a memória física em uso (`GlobalMemoryStatusEx`);
  - os volumes fixos (`DriveInfo`: só discos locais, sem rede, USB removível ou CD).

  O amostrador roda independente da conexão e põe a amostra numa fila de 60 posições (1 hora). O runtime envia a
  fila pelo hub (`EnviarMetricas`) quando está conectado e só tira o lote da memória depois da confirmação, como
  nos logs. Offline por mais de 1 hora, as amostras mais antigas são descartadas e o gráfico mostra um buraco.
- **No servidor:** tabela `AmostrasMetricas` (migration `RemoteManagementFase5Metricas`). Cada linha guarda a CPU, a
  memória e só o **volume mais cheio** (letra e percentual), que é o que importa para o gráfico e para os alertas
  da 5d.
- **Amostras descartadas uma a uma, sem recusar o lote.** O agente reenvia um lote recusado para sempre, então o
  servidor aceita o lote e joga fora só o que estiver fora das regras:
  - horário com mais de 2 horas ou mais de 5 minutos no futuro;
  - percentuais fora de 0 a 100;
  - mais de 26 volumes;
  - amostra a menos de 30 s da anterior. Isso também torna o reenvio idempotente e impede que um agente com
    defeito encha o banco.

  Volume inválido (letra errada, livre maior que o total) fica fora do "mais cheio" sem derrubar a amostra. Um lote
  com mais de 60 amostras é recusado.
- **Leitura:** `GET api/dispositivos/{id}/metricas?periodo=` (equipe). Cada período tem um tamanho de ponto:

  | Período | Tamanho do ponto | Pontos |
  |---|---|---|
  | 1h | 1 min | 60 |
  | 24h | 15 min | 96 |
  | 7d | 1 h | 168 |
  | 30d | 6 h | 120 |

  O resumo é feito no SQL Server (`DATEDIFF(minute)` mais divisão inteira, `GROUP BY`): só os pontos saem do banco,
  não as até 43.200 amostras de 30 dias. Cada ponto traz média e pico de CPU e memória e o maior uso de disco. O
  início do período é alinhado a um múltiplo do tamanho do ponto, para os pontos não mudarem de lugar entre uma
  atualização e outra.
- **Retenção:** `LimpezaMetricas` (o primeiro `BackgroundService` da API) apaga a cada hora as amostras com mais de
  30 dias. Uma falha fica no log e não derruba a API.
- **Tela:** aba "Monitoramento" no detalhe do dispositivo:
  - cartões com a última medição e a idade dela, com um aviso quando está antiga (agente online sem medir, ou
    computador offline);
  - períodos de 1 hora a 30 dias, relidos a cada minuto;
  - gráfico em SVG próprio, sem biblioteca nova: um eixo de 0 a 100%, três linhas de 2 px cortadas onde não houve
    medição, legenda e valor no fim de cada linha quando não encosta em outro;
  - linha vertical que acompanha o mouse ou as setas do teclado;
  - leitura dos valores acima do gráfico e uma vista em tabela.

  As cores são os três primeiros tons da paleta categórica, validados para daltonismo com o script da skill de
  visualização. O contraste baixo no tema claro é compensado pelos rótulos e pela tabela.

**Testes:** agente 465 (3 pulados), com leituras reais do Windows (tempos de CPU, memória, disco do sistema), o
cálculo da CPU, a fila e o laço com relógio manual. Backend 220: 7 de `MetricasTests` (descarte, reenvio,
resumo em média e pico, retenção, perfis) e 1 com o agente real (amostras guardadas antes da conexão chegam ao
histórico). Frontend 178. Mutação no backend: 4 mutantes nas regras de descarte, todos mortos depois de o teste de
descarte ganhar a contagem no banco e o caso do volume inválido sozinho.

**E2E real** com o agente de desenvolvimento, a API e o Edge headless:
- uma amostra por minuto;
- memória e disco conferidos contra o Windows por outro caminho (CIM e `DriveInfo`);
- os quatro períodos, e período inválido → 400;
- a aba com cartões, três linhas, leitura pelo teclado e pelo mouse, 24 horas e tabela;
- **API derrubada por 2,5 minutos com o agente rodando:** as 4 amostras desse período chegaram depois, sem buraco no
  histórico.

**Achados corrigidos:**
- A dica flutuante cobria as linhas de memória e disco no fim do gráfico; virou uma leitura fixa acima do desenho.
- Com a API em erro, a aba lia o valor do recurso antes de conferir o erro e quebrava.
- Faltava documentação XML nos parâmetros de `PontoMetrica`, o que o `-warnaserror` só acusou numa compilação
  completa (a incremental reaproveitou uma DLL compilada sem `-warnaserror`).

### Parte 5d — Alertas e chamados automáticos (2026-12-13)

**Decisões tomadas com o usuário nesta parte** (o ADR-020 fixou os quatro gatilhos e o chamado, não os detalhes):
1. **Limites globais editados pelo ADMIN** numa tela "Alertas", valendo para todos os computadores. Padrões:
   offline 10 min; CPU, memória e disco acima de 90% por 10 min; serviço fora de execução por 3 min.
2. **Serviços monitorados escolhidos por computador**, com um sino em cada linha da lista de serviços.
3. **Ao normalizar:** o alerta é sempre resolvido e isso entra no histórico do chamado. Se o chamado ainda está
   ABERTO e sem técnico, o próprio sistema o passa para RESOLVIDO. Se alguém já assumiu, ele só ganha a anotação.

**Como funciona:**
- **Avaliação:** `AvaliadorAlertas` (segundo `BackgroundService` da API) chama `AvaliacaoAlertas` a cada minuto, o
  mesmo ritmo das amostras. Uma rodada que falha fica no log e a próxima tenta de novo.
- **Offline:** conta pelo último sinal de vida gravado no banco (`UltimoContatoEm`, a cada 30 s), não pela conexão em
  memória. Por isso sobrevive a um reinício da API. Para não abrir uma enxurrada de alertas logo depois de a própria
  API voltar, o tempo só conta a partir de quando ela subiu. Volta a ficar online → resolvido.
- **CPU, memória e disco:** lidos da tabela da 5c (`AmostrasMetricas`), numa consulta agrupada por dispositivo com o
  mínimo e o máximo da janela.
  - Dispara quando **todas** as amostras da janela estão acima do limite.
  - Normaliza só depois do mesmo tempo **todo** abaixo. Um pico isolado não fecha e reabre o alerta.
  - A janela precisa estar coberta: pelo menos 3/4 dos minutos e a primeira amostra perto do início. Uma amostra
    perdida não impede o alerta; um computador recém-ligado ou offline não decide nada.
- **Serviço:** o servidor pede a lista de serviços da 5a aos computadores online que têm serviço monitorado, até 8 ao
  mesmo tempo. **O agente não mudou.** É só leitura, como ver a lista, por isso não exige a permissão nem a trava de
  gerenciamento, que valem para agir. Fora de execução, ou "não encontrado", pelo tempo da regra → alerta. Sem
  resposta numa rodada, nada muda.
- **Chamado:** aberto em nome da conta interna "Monitoramento automático" (`Usuarios.Sistema`).
  - Essa conta é criada na primeira vez, com uma senha aleatória que ninguém conhece. Além disso, o login recusa
    contas de sistema, que não aparecem na lista de usuários nem podem ser editadas.
  - Categoria "Monitoramento": procurada pelo nome e criada se faltar. Um Id fixo na migration poderia colidir com
    uma categoria criada pela tela.
  - Prioridade ALTA para offline, disco e serviço; MÉDIA para CPU e memória.
  - Ligado ao computador (`Chamados.DispositivoId`); o detalhe do chamado mostra o nome dele.
  - Se a mesma situação volta enquanto o chamado anterior ainda está em aberto (ex.: um técnico cuidando), o alerta
    novo entra nesse chamado ("O alerta disparou de novo") em vez de abrir outro.
- **No máximo um alerta aberto** por computador, tipo e serviço, garantido por um índice único filtrado
  (`ResolvidoEm IS NULL`).
- **Também resolvem o alerta:** o computador revogado, a regra desligada e o serviço que deixa de ser monitorado.
- **Auditoria:** `ALERTA_ABERTO`, `ALERTA_RESOLVIDO`, `REGRA_ALERTA_ALTERADA` (antes → depois),
  `SERVICO_MONITORADO_ADICIONADO` e `SERVICO_MONITORADO_REMOVIDO`.
- **Telas:**
  - página **Alertas** no menu da equipe: abertos com o link do chamado, regras (o ADMIN edita com validação das
    faixas; o técnico só lê) e os resolvidos recentes;
  - faixa no dashboard com o número de alertas abertos;
  - aba **Alertas** no detalhe do computador, com os alertas dele e os serviços monitorados (dá para remover mesmo
    offline);
  - sino na lista de serviços.

**Testes:** backend 241, sendo 10 de integração em `AlertasTests` e 11 de unidade (janela, tempo em texto,
plural):
- regras e faixas, e só o ADMIN altera;
- offline com a carência depois de a API subir;
- chamado assumido só ganha anotação, e a volta do problema entra no mesmo chamado;
- CPU com janela curta, amostra baixa no meio e normalização;
- memória e disco em colunas próprias, e regra desligada;
- serviço parado, que volta a rodar, e que sumiu;
- limite de 20 serviços e perfis;
- dispositivo revogado e a conta de sistema escondida.

Mutação: 4 mutantes na avaliação, todos mortos. Os mutantes foram: usar o máximo da janela em vez do mínimo,
resolver o chamado mesmo com técnico, tirar a carência depois de a API subir e não reaproveitar o chamado em aberto.
Frontend 189.

**E2E real** com o agente de desenvolvimento, a API e o Edge headless, com regras curtas só durante o teste:
- **Memória** real (~91%) com a regra de 50% por 2 min → alerta e chamado MÉDIA. Com a regra em 95% → normalizou e o
  chamado foi para RESOLVIDO pelo sistema.
- **Serviço** já parado nesta máquina (só lido, nunca iniciado ou parado) → alerta e chamado ALTA. Deixar de monitorar
  → resolvido.
- **Agente parado** → OFFLINE em 2 min. De volta → resolvido.
- **Telas:** dashboard, página, validação do limite, chamado com o computador, aba Alertas e sino.

As regras voltaram ao padrão no fim.

**Achados:**
- **Plural:** o texto saía "por 1 minutos". Corrigido.
- **Memória desta máquina:** fica em ~91%, acima do padrão de 90%. Com o padrão, ela abre um alerta real depois de 10
  minutos, o que é o comportamento esperado.
- **Duplicatas antigas:** os dois registros antigos e duplicados de DESKTOP-VF9B2T8 no banco de desenvolvimento
  abriram alertas OFFLINE (27 horas e 3 dias sem contato). Revogar esses registros resolve os alertas.

### Parte 5e — Auditoria com filtros e aceite instalado (2026-12-14)

**Decisões tomadas com o usuário nesta parte:**
1. **Exportar em CSV.** O botão "Exportar CSV" baixa os eventos do filtro atual:
   - até 10.000 eventos, os mais recentes;
   - UTF-8 com BOM e separador ";", para abrir direto no Excel em português;
   - horários no fuso do navegador.

   A própria exportação vai para a auditoria (`AUDITORIA_EXPORTADA`, com os filtros usados).
2. **Serviço de teste próprio no aceite.** O teste com o agente instalado inicia, para e reinicia um serviço
   descartável (`JpHelpDeskServicoTeste`, rodando como LocalService). O script cria esse serviço e o remove no fim.
   Nenhum serviço do Windows é tocado.

**Como funciona:**
- **Rótulos no servidor:** `CatalogoAuditoria` tem o código, o rótulo em português e o grupo de cada ação. Ele fica no
  servidor porque o CSV também precisa dos rótulos. Antes, a lista ficava no frontend e não tinha as ações das fases
  4 e 5d.
  - Um teste compara o catálogo com todas as constantes de `AcoesAuditoria`, então uma ação nova sem rótulo quebra o
    build.
  - Uma ação que não está no catálogo, como as de registros antigos, aparece pelo próprio código.
- **Filtros** (`GET /api/dispositivos/auditoria`), mais recentes primeiro:
  - computador;
  - quem fez, ou "sem usuário" (agente e alertas automáticos);
  - grupo e ação, validados pelo catálogo (desconhecido → 400);
  - período;
  - texto nos detalhes, até 200 caracteres. O `Contains` vira `LIKE` com escape, então `%` e `_` são procurados
    literalmente.
- **Nome do computador:** cada evento vem com o nome por um LEFT JOIN, sem chave estrangeira. A auditoria sobrevive à
  limpeza de dispositivos: um computador apagado aparece pelo Id.
- **Opções dos filtros** (`.../auditoria/opcoes`): só quem e o que aparece na auditoria, inclusive pessoas desativadas
  e computadores revogados ou apagados. Quem já saiu continua respondendo pelo que fez.
- **CSV injection:** os detalhes trazem texto digitado por pessoas (comandos, motivos, caminhos). Uma célula que começa
  com `= + - @`, tabulação ou quebra de linha ganha um apóstrofo na frente, para o Excel tratá-la como texto e não
  como fórmula. Toda célula vai entre aspas, com as aspas internas dobradas.
- **Fuso:** o navegador informa o nome IANA (`Intl`). Um fuso desconhecido vira UTC, e o cabeçalho da coluna diz qual
  foi usado.
- **Tela "Auditoria"** (menu do ADMIN):
  - os filtros ficam na URL, como na lista de chamados, então o link de uma investigação pode ser compartilhado;
  - tabela no desktop e cartões no celular;
  - aviso quando o filtro passa do limite de 10.000 da exportação.

  A aba Auditoria do computador ganhou o link "Ver todos na tela Auditoria", que abre a tela já filtrada por ele.

**Testes:**
- **Backend 269:**
  - `AuditoriaTests` (13 de integração): filtros combinados, limites incluídos, texto literal, paginação, 400 por
    campo, só ADMIN, opções com pessoa desativada e computador revogado ou apagado, CSV, fuso desconhecido e limite da
    exportação;
  - `CatalogoAuditoriaTests` (15 de unidade): catálogo completo, células do CSV e fuso.
- **Mutação:** 6 mutantes, todos mortos:
  - célula sem o apóstrofo;
  - "sem usuário" ignorado;
  - grupo ignorado;
  - exportação sem registro;
  - período com `<` em vez de `<=`;
  - ação fora do catálogo.
- **Frontend 205:** página, filtros na URL e serviço.

**Aceite com o agente instalado** (scratchpad `aceite-5e.ps1` + `e2e/auditoria5e.js`, Edge headless), feito com o
serviço como SYSTEM e as travas `GERENCIAMENTO_REMOTO=1` e `TRANSFERENCIA_ARQUIVOS=1`. Conferido:
- os processos de outras contas, como o do serviço de teste em LocalService;
- encerrar um processo que o próprio script iniciou;
- parar, iniciar e reiniciar o serviço de teste de verdade (o reinício troca o PID);
- o alerta de serviço com chamado ALTA ligado ao computador, resolvido quando o serviço volta;
- 5 MB enviados e baixados com o mesmo SHA-256;
- `System32\config` recusada mesmo como SYSTEM;
- as métricas do serviço instalado;
- a trilha com todas as ações, o CSV e a tela: menu, filtro pela URL, tipo, busca, download e o link do computador.

No fim, o script desinstalou o agente sem sobras e revogou o dispositivo. Também removeu o serviço e as pastas de
teste, devolveu as permissões e a regra e tirou o certificado.

**Achados:**
- **Campo vazio por um instante:** com a API ocupada, as linhas chegam antes das opções dos filtros. O campo
  "Computador" só mostra o nome quando as opções chegam. Não é bug, porque o filtro já está aplicado. Um teste de
  unidade cobre essa ordem.
- **Expectativas erradas no script:** na primeira rodada, duas verificações do script de aceite estavam erradas. O
  produto estava certo nos dois casos:
  - o Windows em português mostra a conta como "AUTORIDADE NT\SERVIÇO LOCAL", então agora o script compara pelo SID;
  - a pasta protegida responde 409, como na 5b, e não 400.
- **Esperas fixas no E2E:** a segunda rodada mostrou que o E2E lia as linhas com uma espera fixa, antes de a lista
  recarregar. Agora ele espera a lista e o botão de exportar.
- **SQL Express local:** às vezes estoura o tempo (erro -2) na primeira consulta depois de um tempo parado, no seed da
  subida da API e também na criação do banco de testes. A terceira rodada parou por isso antes de começar. O script
  agora tenta subir a API até 3 vezes.
  - Isso é do ambiente local, não do código.
  - Provável causa: o `AUTO_CLOSE` ligado, que é o padrão dos bancos criados no SQL Express.
- **Rodada final:** 0 falhas no aceite e todas as verificações do E2E OK.

**Aceite da Fase 5:** declarada aceita pelo responsável do projeto em 2026-12-15 (commit 22dc51e). Com ela, as 5 fases
da especificação estão concluídas.

## ADR-021 — Limite de pedidos de acesso remoto (2026-12-15)

**Contexto:** pendência registrada desde a Fase 4 (ADR-016). Já havia uma sessão por computador de cada vez, mas
nada impedia a repetição: cada pedido assistido abre a janela de aceite na tela do usuário, e um técnico (ou um
script com a conta dele) podia pedir de novo logo depois de cada "Não".

**Decisão** (escolhida pelo responsável do projeto, opção recomendada): duas regras, em janelas deslizantes.
- No máximo **10 pedidos por minuto por técnico**, somando todos os computadores. É um freio contra automação.
- No máximo **3 pedidos do mesmo técnico ao mesmo computador em 10 minutos**, para o usuário não ser incomodado.
- Passou do limite: o pedido é recusado com a mensagem e o tempo que falta ("tente de novo em 7 min"). Com as duas
  regras estouradas, vale a espera mais longa.

**Como funciona:**
- A contagem vem do histórico de sessões no banco (`SessoesRemotas.SolicitadaEm`), e não de um contador em memória.
  Vale depois de a API reiniciar e valeria com mais de uma instância da API.
- Conta todo pedido que virou sessão, em qualquer status (recusada, sem resposta, encerrada) e nos dois modos.
  Pedidos recusados antes de chegar ao computador (offline, sem permissão, motivo curto) não contam: não abriram
  janela na tela de ninguém.
- O limite é do técnico: outro técnico pode pedir ao mesmo computador.
- O pedido chega por um método do hub SignalR, e o limitador de taxa do ASP.NET (`[EnableRateLimiting]`) só vale
  para requisições HTTP. Por isso a regra está no `SessaoRemotaService` (`LimitePedidosAcessoRemoto`, uma classe pura).
- Erro: `MuitosPedidosException` (429, título "Muitas requisições"), que no hub vira `HubException` com a mensagem. A
  tela já mostra a mensagem do hub, então o frontend não mudou.
- Pedido barrado vai para o log (`Warning`) e não para a auditoria: um script insistindo não deve conseguir encher a
  tabela de auditoria.
- Configurável em `AcessoRemoto:LimitePedidos` (`PorTecnicoPorMinuto`, `PorComputador`, `JanelaComputadorMinutos`).
  Valor menor que 1 desliga a regra.

**Limite conhecido:** dois pedidos exatamente simultâneos do mesmo técnico podem passar os dois pela contagem. O
efeito é no máximo um pedido a mais; no mesmo computador, a regra de uma sessão por vez continua valendo.

**Sem migração:** a consulta usa o índice que já existe em `UsuarioId` (chave estrangeira).

**Testes:**
- 13 de unidade (20 casos): bordas da janela, a espera quando há mais pedidos que o limite, as duas regras juntas, a regra
  desligada, o singular e o formato do tempo.
- 2 de integração pelo hub, numa instância da API com limites baixos (3 e 2) e técnicos novos:
  - o 3º pedido ao mesmo computador é barrado mesmo depois das recusas, não vira sessão, e outro técnico ainda pode
    pedir;
  - o 4º pedido no minuto é barrado, e pedidos a um computador offline não contam.
- 6 mutantes, todos pegos pelos testes: a borda da janela, o índice da espera, a escolha da espera mais longa, o
  serviço sem a verificação, a consulta sem o filtro do técnico e a regra que não desliga com 0.
