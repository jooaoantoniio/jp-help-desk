# Remote Management — Arquitetura de integração

Módulo que adiciona ao JP Help Desk o gerenciamento remoto de computadores Windows por meio de um
**Windows Agent** instalado nas máquinas. O técnico usa apenas o navegador, dentro do HelpDesk Web.
Nada do HelpDesk existente foi reescrito: o módulo reaproveita o mesmo backend, o mesmo banco,
a mesma autenticação de usuários e o mesmo frontend.

## Visão geral

```mermaid
flowchart LR
    subgraph Navegador["Navegador do técnico"]
        WEB["HelpDesk Web (Angular)<br/>módulo Dispositivos"]
    end

    subgraph Servidor["Servidor"]
        NGINX["nginx (TLS na frente)"]
        API["JpHelpDesk.Api (.NET 10)<br/>REST /api + Hub /hubs/agentes"]
        DB[("SQL Server<br/>mesmo banco do HelpDesk")]
    end

    subgraph Maquina["Computador gerenciado (Windows)"]
        SVC["HelpDesk.Agent.Service<br/>Windows Service (LocalSystem)"]
        KEY[["Chave ECDSA P-256<br/>CNG, não exportável"]]
        HELPER["HelpDesk.Agent.SessionHelper<br/>(Fase 4, sessão do usuário)"]
    end

    WEB -- "HTTPS + JWT de usuário" --> NGINX
    SVC -- "HTTPS: registro / desafio / token" --> NGINX
    SVC == "WSS (SignalR) + JWT de agente" ==> NGINX
    NGINX --> API --> DB
    SVC --- KEY
    SVC -. "Named Pipe com ACL (Fase 4)" .- HELPER
```

## Tecnologias existentes (mantidas)

| Camada | Tecnologia |
|---|---|
| Backend | ASP.NET Core 10 Web API, Controllers → Services → Repositories, EF Core 10 + SQL Server |
| Autenticação | JWT HS256 (audiência `JpHelpDesk.Web`), políticas `Admin`/`Equipe`, revogação por consulta ao banco |
| Frontend | Angular 22 standalone + zoneless + signals, Angular Material M3 |
| Comunicação | REST/JSON em `/api` (mesma origem via proxy/nginx, sem CORS) |
| Testes | xUnit v3 (unidade + integração com banco descartável), Vitest |
| Entrega | Docker (API + nginx + SQL Server), GitHub Actions |

## O que o módulo acrescenta

| Serviço pedido | Onde está |
|---|---|
| Agent Registration | `POST /api/agentes/registro` — `AgenteService.RegistrarAsync` |
| Agent Authentication | `POST /api/agentes/desafio` + `POST /api/agentes/autenticar` — desafio-resposta ECDSA |
| Device Management | `GET/DELETE /api/dispositivos…`, tokens de instalação — `DispositivoService` |
| Agent Communication | Hub SignalR `/hubs/agentes` (WebSocket; WSS com TLS) — `AgentesHub` |
| Audit Logs | Tabela `EventosAuditoria` (só inserção) — `AuditoriaService` grava; `ConsultaAuditoriaService` consulta: `GET /api/dispositivos/auditoria` (filtros: computador, quem fez ou "sem usuário", grupo, ação, período, texto), `GET .../auditoria/opcoes`, `GET .../auditoria/exportacao` (CSV, até 10.000, registrada como `AUDITORIA_EXPORTADA`); rótulos e grupos em `CatalogoAuditoria`; tela **Auditoria** só do ADMIN (Fase 5e, ADR-020) |
| Logs remotos do agente | Tabela `LogsAgente`, hub `EnviarLogs`, `GET /api/dispositivos/{id}/logs` |
| Device Inventory | `POST /api/agentes/inventario` (agente), `GET /api/dispositivos/{id}/inventario`, `POST …/inventario/solicitacoes` — `InventarioService` (Fase 2) |
| Remote Commands | `POST/GET /api/dispositivos/{id}/comandos…`, `PUT /api/usuarios/{id}/terminal-remoto`, hub `ExecutarComando`/`CancelarComando` — `ComandoRemotoService`, `PermissaoTerminalService` (Fase 3) |
| Remote Sessions, WebRTC Signaling | Hubs `/hubs/acesso-remoto` (técnico) e `/hubs/agentes` (agente), `GET /api/dispositivos/{id}/sessoes-remotas` — `SessaoRemotaService`, `PermissaoAcessoNaoAssistidoService` (Fase 4) |
| Processos e serviços | `GET /api/dispositivos/{id}/processos`, `GET …/servicos`, `POST …/processos/{pid}/encerramento`, `POST …/servicos/{nome}/acoes`, `PUT /api/usuarios/{id}/gerenciamento-remoto` — `GerenciamentoRemotoService`, `PermissaoGerenciamentoService`, `PedidosAgente` (Fase 5a, ADR-020) |
| Arquivos | `GET /api/dispositivos/{id}/arquivos?caminho=`, `POST …/arquivos/download`, `POST …/arquivos/envio?pasta&nome&motivo` (até 100 MB, sem guardar no servidor), `PUT /api/usuarios/{id}/transferencia-arquivos` — `ArquivosRemotosService`, `PermissaoTransferenciaService`, `PedidosAgente` (Fase 5b, ADR-020) |
| Monitoramento | `GET /api/dispositivos/{id}/metricas?periodo=1h\|24h\|7d\|30d` (pontos resumidos no SQL Server); método do hub `EnviarMetricas` — `MetricasService`, `MetricaRepository`, `LimpezaMetricas` (retenção de 30 dias, a cada hora) (Fase 5c, ADR-020) |
| Alertas | `GET /api/alertas?dispositivoId=` (abertos e 50 resolvidos), `GET /api/alertas/regras`, `PUT /api/alertas/regras/{tipo}` (ADMIN), `GET/POST/DELETE /api/dispositivos/{id}/servicos-monitorados` — `AlertasService`, `AvaliacaoAlertas` + `AvaliadorAlertas` (rodada a cada minuto), `LeitorServicosPeloAgente` (lista da 5a) (Fase 5d, ADR-020) |
| TURN (relay WebRTC) | coturn 4.19.2 no `docker-compose.yml` (perfil `turn`), credenciais de 10 min emitidas pela API — `ServidoresIce` (ADR-019) |

### Banco de dados (mesmo banco, 4 tabelas novas)

```mermaid
erDiagram
    USUARIO ||--o{ TOKEN_REGISTRO_AGENTE : cria
    TOKEN_REGISTRO_AGENTE |o--o{ DISPOSITIVO : "registrou"
    DISPOSITIVO ||--o{ LOG_AGENTE : envia
    USUARIO |o--o{ EVENTO_AUDITORIA : executa

    DISPOSITIVO {
        guid Id PK
        string Hostname
        string Dominio
        string SistemaOperacional
        string VersaoSistema
        string TipoInstalacao "Client | Server | Server Core"
        string Arquitetura
        string VersaoAgente
        bytes ChavePublica "SPKI ECDSA P-256"
        string ImpressaoDigitalChave UK "SHA-256"
        datetimeoffset UltimoContatoEm
        string UltimoIp
        bool Ativo
    }
    TOKEN_REGISTRO_AGENTE {
        int Id PK
        string Descricao
        string HashToken UK "SHA-256, nunca o valor"
        string Prefixo
        int UsosMaximos
        int Usos
        datetimeoffset ExpiraEm
        datetimeoffset RevogadoEm
    }
    LOG_AGENTE {
        long Id PK
        guid DispositivoId FK
        string Nivel "WARNING | ERROR | CRITICAL"
        string Mensagem
    }
    EVENTO_AUDITORIA {
        long Id PK
        string Acao
        int UsuarioId FK
        guid DispositivoId "sem FK: sobrevive a limpezas"
        string Detalhes
        string Ip
    }
```

Migration: `20261209194011_RemoteManagementFase1` (somente `CREATE TABLE`/índices; nenhuma tabela existente muda).

### Inventário (Fase 2: mais 6 tabelas)

```mermaid
erDiagram
    DISPOSITIVO ||--o| INVENTARIO_DISPOSITIVO : "coleta mais recente"
    INVENTARIO_DISPOSITIVO ||--o{ SESSAO_INVENTARIO : ""
    INVENTARIO_DISPOSITIVO ||--o{ DISCO_INVENTARIO : ""
    INVENTARIO_DISPOSITIVO ||--o{ VOLUME_INVENTARIO : ""
    INVENTARIO_DISPOSITIVO ||--o{ REDE_INVENTARIO : ""
    INVENTARIO_DISPOSITIVO ||--o{ SOFTWARE_INVENTARIO : ""

    INVENTARIO_DISPOSITIVO {
        guid DispositivoId PK "e FK"
        datetimeoffset ColetadoEm
        datetimeoffset RecebidoEm
        string Fabricante
        string Modelo
        string NumeroSerie
        string Processador
        long MemoriaTotalBytes
    }
    REDE_INVENTARIO {
        string Nome
        string Mac
        json Ipv4 "listas de endereços em JSON"
        json Ipv6
        json Gateways
    }
    SOFTWARE_INVENTARIO {
        string Nome "indexado"
        string Versao
        string Fabricante
        date InstaladoEm
        string Escopo "Máquina | Usuário"
    }
```

Tabelas `InventariosDispositivo`, `SessoesInventario`, `DiscosInventario`, `VolumesInventario`, `RedesInventario`,
`SoftwaresInventario` (EF Core *owned types*, exclusão em cascata). Guarda só a coleta mais recente (ADR-013).
Migration: `20261210001239_RemoteManagementFase2Inventario`.

### Terminal remoto (Fase 3: mais 2 tabelas e 2 colunas)

```mermaid
erDiagram
    DISPOSITIVO ||--o{ COMANDO_REMOTO : ""
    USUARIO ||--o{ COMANDO_REMOTO : "solicitou"
    COMANDO_REMOTO ||--o{ SAIDA_COMANDO : "trechos em ordem"

    COMANDO_REMOTO {
        guid Id PK
        guid DispositivoId FK
        int UsuarioId FK
        string Shell "POWERSHELL | CMD"
        string Comando "até 8000"
        string Motivo "obrigatório"
        int TimeoutSegundos "5 a 600"
        string Status "índice único filtrado: 1 em andamento por dispositivo"
        int CodigoSaida
        bool SaidaTruncada
        string ConexaoId "conexão WSS que recebeu"
        datetimeoffset SolicitadoEm
        datetimeoffset FinalizadoEm
    }
    SAIDA_COMANDO {
        long Id PK
        guid ComandoId FK
        int Sequencia "única por comando"
        string Fluxo "SAIDA | ERRO"
        string Texto "até 8000"
    }
```

Colunas novas: `Usuarios.TerminalRemoto` (permissão, concedida pelo ADMIN) e `Dispositivos.TerminalRemotoHabilitado`
(espelho da trava local informada pelo agente). Migration: `20261210104926_RemoteManagementFase3Terminal` (ADR-014).
Na Fase 4 (parte 4a), o mesmo par para o acesso não assistido: `Usuarios.AcessoNaoAssistido` e
`Dispositivos.AcessoNaoAssistidoHabilitado` (migration `RemoteManagementFase4NaoAssistido`, ADR-018).
Na Fase 5 (parte 5a), o par do gerenciamento de processos e serviços: `Usuarios.GerenciamentoRemoto` e
`Dispositivos.GerenciamentoRemotoHabilitado` (migration `RemoteManagementFase5Gerenciamento`, ADR-020).
Na parte 5b, o par da transferência de arquivos: `Usuarios.TransferenciaArquivos` e
`Dispositivos.TransferenciaArquivosHabilitado` (migration `RemoteManagementFase5Arquivos`).
Na parte 5c, a tabela `AmostrasMetricas` (uma linha por minuto por dispositivo: CPU, memória e o volume mais cheio;
índices por dispositivo + data e por data; apagadas depois de 30 dias), migration `RemoteManagementFase5Metricas`.
Na parte 5d (migration `RemoteManagementFase5Alertas`): `RegrasAlerta` (uma por tipo, com os padrões), `ServicosMonitorados`
(até 20 por dispositivo, com o último estado lido), `Alertas` (índice único filtrado: no máximo um aberto por dispositivo,
tipo e serviço), `Chamados.DispositivoId` (computador ligado ao chamado) e `Usuarios.Sistema` (conta interna que abre os
chamados; fora da lista de usuários e sem login).

### Acesso remoto (Fase 4: mais 1 tabela)

```mermaid
erDiagram
    DISPOSITIVO ||--o{ SESSAO_REMOTA : ""
    USUARIO ||--o{ SESSAO_REMOTA : "pediu"

    SESSAO_REMOTA {
        guid Id PK
        guid DispositivoId FK
        int UsuarioId FK
        string Modo "ASSISTIDO ou NAO_ASSISTIDO"
        string Motivo "5 a 500"
        bool Controle "ver e controlar (false = só ver)"
        datetimeoffset ControleRetiradoEm "usuário clicou Só ver"
        string Status "índice único filtrado: 1 em andamento por dispositivo"
        string UsuarioLocal "quem aceitou ou negou"
        string Mensagem "mensagem final"
        string ConexaoTecnicoId "só ela fala com a sessão"
        string ConexaoAgenteId
        datetimeoffset SolicitadaEm
        datetimeoffset AceitaEm
        datetimeoffset IniciadaEm
        datetimeoffset EncerradaEm
        int EncerradaPorId FK "técnico que encerrou"
        string Ip
    }
```

Status: `SOLICITADA → AGUARDANDO_ACEITE → CONECTANDO → ATIVA → ENCERRADA`, ou `RECUSADA`, `FALHOU` e `INTERROMPIDA`
(sem volta). Migration: `20261211120601_RemoteManagementFase4AcessoRemoto` (só criações; ADR-016).


## Fluxos de segurança

### 1. Registro (uma vez por instalação)

```mermaid
sequenceDiagram
    actor Admin
    participant Web as HelpDesk Web
    participant API
    participant Agente as Windows Agent (instalador)

    Admin->>Web: cria token de instalação (descrição, validade, nº de usos)
    Web->>API: POST /api/dispositivos/tokens-registro
    API-->>Web: jpa_… (exibido uma única vez; banco guarda só o SHA-256)
    Admin->>Agente: instala com URL do servidor + token
    Agente->>Agente: gera par ECDSA P-256 no CNG (máquina, não exportável)
    Agente->>API: POST /api/agentes/registro (token, chave pública, dados do Windows)
    API->>API: valida token, consome 1 uso (UPDATE atômico), grava dispositivo, audita
    API-->>Agente: dispositivoId
    Agente->>Agente: guarda só o dispositivoId (o token de instalação é descartado)
```

### 2. Autenticação e canal WSS (a cada conexão)

```mermaid
sequenceDiagram
    participant Agente
    participant API
    participant Hub as Hub /hubs/agentes

    Agente->>API: POST /api/agentes/desafio {dispositivoId}
    API-->>Agente: nonce aleatório (uso único, 60 s)
    Agente->>Agente: assina "JPHELPDESK-AGENTE-AUTH-v1\n{id}\n{nonce}" com a chave privada
    Agente->>API: POST /api/agentes/autenticar {id, nonce, assinatura}
    API-->>Agente: JWT de agente (15 min, audiência JpHelpDesk.Agente)
    Agente->>Hub: WebSocket + Authorization: Bearer (WSS)
    Hub->>Hub: valida token + dispositivo ativo; marca online
    loop a cada 30 s
        Agente->>Hub: Heartbeat()
    end
    Note over Agente,Hub: queda de rede → sem ping por 30 s → offline;<br/>o agente reconecta com backoff e novo token
```

### 3. Inventário

```mermaid
sequenceDiagram
    actor Tecnico as Técnico
    participant Web as HelpDesk Web
    participant API
    participant Hub as Hub /hubs/agentes
    participant Agente

    Note over Agente: primeira conexão, ou a cada 6 h se o hash mudou
    Agente->>Agente: coleta (WMI, WTS, registro Uninstall, rede)
    Agente->>API: POST /api/agentes/inventario (JWT de agente, até 2 MB)
    API-->>Agente: 204 (substitui a coleta anterior)
    Tecnico->>Web: "Atualizar inventário agora"
    Web->>API: POST /api/dispositivos/{id}/inventario/solicitacoes
    API->>Hub: SolicitarInventario (mensagem fixa, auditada)
    API-->>Web: 202
    Hub->>Agente: SolicitarInventario
    Agente->>API: POST /api/agentes/inventario
    Web->>API: GET /api/dispositivos/{id}/inventario (a cada 2 s, até 30 s)
```

O inventário vai por REST, não pelo hub, porque passa do limite de 32 KB por mensagem do SignalR.

### 4. Terminal remoto

```mermaid
sequenceDiagram
    actor Tecnico as Técnico
    participant Web as HelpDesk Web
    participant API
    participant Hub as Hub /hubs/agentes
    participant Agente
    participant Proc as powershell.exe / cmd.exe<br/>(Job Object)

    Tecnico->>Web: comando + motivo + tempo limite
    Web->>API: POST /api/dispositivos/{id}/comandos
    Note over API: relê a permissão no banco, confere trava,<br/>online e "um por vez"; grava PENDENTE e audita
    API->>Hub: ExecutarComando (conexão mais recente)
    API-->>Web: 202
    Hub->>Agente: ExecutarComando
    Note over Agente: relê agent.json: trava desligada → RECUSADO
    Agente->>Hub: IniciarComando → EXECUTANDO
    Agente->>Proc: inicia (stdin fechado)
    loop a cada 250 ms, trechos de até 8000 caracteres
        Proc-->>Agente: stdout / stderr (code page OEM)
        Agente->>Hub: EnviarSaidaComando
    end
    loop a cada 1 s
        Web->>API: GET …/comandos/{cid}?aPartirDe=n
    end
    opt Cancelar
        Web->>API: POST …/comandos/{cid}/cancelamento
        API->>Hub: CancelarComando
        Hub->>Agente: CancelarComando
        Agente->>Proc: encerra o Job (processo e filhos)
    end
    Agente->>Hub: FinalizarComando (CONCLUIDO + código / TEMPO_ESGOTADO / CANCELADO / FALHOU)
    Note over Agente: log local + Event Log (início e fim)
```

Se o agente cair no meio, o servidor marca `INTERROMPIDO` e o agente mata o processo (o fim da conexão cancela o
comando). Se não houver resposta até o tempo limite + 2 min, o servidor também marca `INTERROMPIDO`.

### 5. Acesso remoto (assistido)

```mermaid
sequenceDiagram
    actor Tecnico as Técnico
    participant Web as HelpDesk Web
    participant HubT as Hub /hubs/acesso-remoto
    participant HubA as Hub /hubs/agentes
    participant Agente as Serviço (sessão 0)
    actor Usuario as Usuário da máquina
    participant Helper as Helper (sessão do usuário)

    Agente->>HubA: identificação com as sessões do Windows (de novo no heartbeat se mudarem)
    Note over HubA: lista só em memória, da conexão aberta
    Tecnico->>Web: motivo + "Ver" ou "Ver e controlar" (+ "Sem pedir licença") (+ sessão, se houver 2 ou mais) + "Pedir acesso"
    Web->>HubT: IniciarSessao (JWT em ?access_token, só neste hub)
    Note over HubT: limite de pedidos do técnico (ADR-021),<br/>online, uma sessão por vez, audita SOLICITADA,<br/>credenciais TURN temporárias; não assistido só com a<br/>permissão do técnico e a trava do computador;<br/>sessão escolhida existe e está ativa
    HubT->>HubA: IniciarSessaoRemota (nome do técnico, motivo, controle, não assistido, sessão do Windows, ICE)
    HubA->>Agente: IniciarSessaoRemota
    Note over Agente: confere a sessão de novo (existe, ativa, alcançável)
    alt Não assistido
        Note over Agente: confere a própria trava local de novo; sem pergunta
    else Assistido
        Agente->>Usuario: WTSSendMessage Sim/Não (padrão Não, 60 s): "VER" ou "VER E CONTROLAR"
    end
    alt Não, sem resposta ou trava local bloqueada
        Agente->>HubA: RECUSADA → técnico avisado
    else Sim (ou não assistido liberado)
        Agente->>Helper: inicia na sessão do usuário + Named Pipe
        Helper->>Usuario: barra "[NÃO ASSISTIDO] <técnico> está vendo / CONTROLANDO esta tela" [Só ver] [Encerrar]
        Agente->>HubA: oferta SDP + candidatos
        HubA-->>Web: Sinal (via servidor, só para a conexão do técnico)
        Web->>HubT: resposta SDP + candidatos
        HubT-->>Agente: Sinal
        Helper-->>Agente: quadros H.264 (pipe)
        Agente-->>Web: vídeo WebRTC (DTLS-SRTP; direto ou pelo TURN), com o cursor desenhado
        opt Com controle
            Agente-->>Web: abre o canal de dados "entrada" (o navegador não abre canais)
            Web->>Agente: mouse/teclado (JSON pequeno, conferido e limitado a 250/s)
            Agente->>Helper: EventoEntrada (pipe) → SendInput por scancode
            Usuario->>Helper: "Só ver" → solta tudo, para de aplicar
            Helper->>Agente: ControleRetirado → servidor audita e avisa o técnico
        end
    end
    opt Encerrar (técnico, barra, navegador ou queda)
        Note over Agente,Helper: fecha o vídeo e a barra; status final + auditoria
    end
```

O servidor só repassa sinais: a mídia e o mouse/teclado não passam pela API. Regras e limitações: ADR-016 (vídeo,
aceite, barra), ADR-017 (mouse, teclado e cursor) e ADR-018 (não assistido, área de trabalho segura, sessões do Windows
e Windows Server).

### 6. Revogação

O ADMIN revoga o dispositivo → `Ativo = false`, a conexão WSS aberta é **abortada na hora**,
tokens ainda válidos deixam de ser aceitos (`OnTokenValidated` consulta o banco) e a autenticação
seguinte responde 403. Tudo vai para a auditoria.

## Componentes do Windows Agent

| Projeto | Responsabilidade | Fase |
|---|---|---|
| `HelpDesk.Agent.Core` | Configuração, identidade (chave CNG), informações do Windows, contratos | 1 |
| `HelpDesk.Agent.Communication` | Cliente HTTP de registro/autenticação, conexão SignalR com reconexão | 1 |
| `HelpDesk.Agent.Service` | Windows Service (Worker), heartbeat, logs locais (arquivo + Event Log) e remotos | 1 |
| `HelpDesk.Agent.Installer` | Instalador EXE: copia arquivos, grava configuração, registra o serviço automático | 1 |
| `HelpDesk.Agent.Inventory` | Coleta de inventário: WMI (`System.Management`), sessões WTS, programas pelo registro, rede, volumes | 2 |
| `HelpDesk.Agent.Diagnostics` | Execução do terminal remoto: processo PowerShell/CMD num Job Object (`KILL_ON_JOB_CLOSE`), saída decodificada pela code page OEM. A orquestração (trava local, limites, lotes) fica em `TerminalRemoto`, no Communication | 3 |
| `HelpDesk.Agent.SessionHelper` | Processo na sessão do usuário, iniciado como `JpHelpDesk.Agent.exe sessao-helper <pipe>` (mesmo binário): captura DXGI com o cursor desenhado (GDI em sessão RDP), seguindo a área de trabalho de entrada (tela de login, UAC), H.264 pelo Media Foundation (obrigatório; sem ele, a mensagem diz como instalar), Named Pipe protegido (ACL do usuário, instância única, PID conferido) e, com controle, `SendInput` por scancode (ADR-017). Não acessa a rede (ADR-015) | 4 |
| `HelpDesk.Agent.RemoteAccess` | No serviço: lista das sessões (`WTSEnumerateSessions`) e escolha da sessão, pedido de aceite (`WTSSendMessage`), início do helper na sessão escolhida, Ctrl+Alt+Del (`SendSAS`, só no console), conexão WebRTC (SIPSorcery) com o navegador e repasse dos quadros H.264 do helper. O helper ganha a barra visível (Win32) na parte 2 (ADR-016); com controle, o canal de dados "entrada" é aberto pelo agente e cada mensagem é conferida e limitada antes de ir ao helper (ADR-017) | 4 |
| `HelpDesk.Agent.Management` | Processos (`WTSEnumerateProcessesExW`, CPU por duas leituras) e serviços (`ServiceController`): listar, encerrar processo conferindo nome e início, iniciar/parar/reiniciar serviço, com proteções para processos essenciais e para o próprio agente. Arquivos (`ArquivosWindows`): listar pastas, ler e gravar com caminho real conferido pelo handle, pastas protegidas, gravação em arquivo parcial sem sobrescrever. A orquestração (travas locais, validação, blocos) fica em `GerenciamentoRemoto` e `TransferenciaArquivos`, no Communication | 5 |

Os projetos das fases futuras só serão criados quando houver funcionalidade real para eles
(regra "não criar funcionalidades simuladas").

## Compatibilidade

.NET 10 suporta oficialmente (fonte: `dotnet/core/release-notes/10.0/supported-os.md`, set/2026):

| Sistema | Suporte .NET 10 | Observação |
|---|---|---|
| Windows 11 (23H2 E, 24H2, 25H2, 26H1) | Sim (x64, Arm64, x86) | |
| Windows 10 Enterprise/IoT (21H2, 1809 LTSC, 1607 LTSB) | Sim | Windows 10 22H2 "comum" (Home/Pro) saiu do suporte em out/2025 e não consta na lista |
| Windows Server 2016 / 2019 / 2022 / 2025 | Sim (x64) | Inclusive **Server Core** |
| Nano Server | 2019+ | Fora do escopo (sem serviço Windows completo) |

Decisão: agente em **.NET 10, publicação self-contained win-x64** (e win-arm64 depois): não depende de
runtime instalado na máquina gerenciada. Server Core é detectado pelo valor
`HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\InstallationType` (`Client`, `Server`, `Server Core`)
e exibido no painel; o serviço principal não depende de interface gráfica, então funciona igual nos dois.

O **acesso remoto** precisa do Media Foundation para o H.264 (ADR-018, 4c). No Windows Server ele é um recurso à parte:
`Install-WindowsFeature Server-Media-Foundation` e reiniciar. Nas edições N/KN do Windows, o Media Feature Pack. Sem
ele, o técnico recebe essa instrução como motivo da falha; o resto do agente funciona normalmente. Em sessão de Área de
Trabalho Remota a captura usa GDI (o DXGI não existe lá).
