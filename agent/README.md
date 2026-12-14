# JP Help Desk — Windows Agent

Serviço Windows instalado nos computadores gerenciados. Registra o computador no HelpDesk, mantém um canal
WSS autenticado com o backend, envia heartbeat e reconecta sozinho após quedas de rede.
Envia também o inventário da máquina (hardware, usuários, rede, discos, programas instalados).
Arquitetura e decisões: [docs/remote-management](../docs/remote-management/).

## Projetos

| Projeto | Conteúdo |
|---|---|
| `src/HelpDesk.Agent.Core` | Configuração e validação do servidor, chave CNG não exportável, estado, ACL da pasta de dados, dados do Windows, contratos |
| `src/HelpDesk.Agent.Inventory` | Coleta de inventário: WMI (`System.Management`), sessões WTS, programas pelas chaves `Uninstall` do registro (nunca `Win32_Product`), rede, volumes. Medições do monitoramento (Fase 5c): `GetSystemTimes`, `GlobalMemoryStatusEx`, `DriveInfo` |
| `src/HelpDesk.Agent.Diagnostics` | Execução do terminal remoto: PowerShell/CMD num Job Object (encerra o processo e os filhos), saída pela code page OEM |
| `src/HelpDesk.Agent.SessionHelper` | Acesso remoto (Fase 4, em andamento): processo na sessão do usuário com captura DXGI (GDI em sessão RDP), codificação H.264 (Media Foundation) e Named Pipe protegido com o serviço |
| `src/HelpDesk.Agent.Management` | Processos e serviços (Fase 5a): lista com CPU, memória, sessão e usuário; encerrar processo e iniciar/parar/reiniciar serviço, com proteções. Arquivos (Fase 5b): listar pastas, ler e gravar com pastas protegidas e sem sobrescrever |
| `src/HelpDesk.Agent.Communication` | Cliente HTTPS (registro, desafio-resposta, envio do inventário), `AgenteRuntime` (WSS/SignalR, heartbeat, reconexão, revogação, quando enviar o inventário), logs remotos, `TerminalRemoto` (trava local, limites, saída em lotes) |
| `src/HelpDesk.Agent.Service` | Windows Service (`JpHelpDeskAgent`), log em arquivo e Event Log; comandos do instalador (`validar`, `configurar`, `remover-dados`), `terminal-remoto`, `acesso-nao-assistido`, `gerenciamento-remoto`, `transferencia-arquivos` e `sessao-helper` (uso interno do serviço) |
| `installer/msi`, `installer/bundle` | Instalador WiX 7: MSI (serviço, recuperação, Event Log) e EXE (Burn) com tela em pt-BR |
| `tests/HelpDesk.Agent.Tests` | Testes no Windows (CNG, registro, ACL, decisões do runtime, logs, normalização e coleta real do inventário) |

O teste de contrato com a API real está no backend: `backend/JpHelpDesk.Api.Tests/Integracao/AgenteRealTests.cs`.

## Arquivos na máquina

| Caminho | Conteúdo |
|---|---|
| `%ProgramData%\JpHelpDesk\Agent\agent.json` | `servidorUrl`, `terminalRemoto` (trava local, padrão `false`) e, até o registro, `tokenRegistro` (gravado pelo instalador) |
| `%ProgramData%\JpHelpDesk\Agent\estado.json` | ID do dispositivo (não é segredo) |
| `%ProgramData%\JpHelpDesk\Agent\logs\` | Logs diários, 14 dias |
| Repositório de chaves da máquina (CNG) | Chave `JpHelpDesk.Agent.Identidade` — ECDSA P-256, não exportável |

A pasta `%ProgramData%\JpHelpDesk\Agent` fica restrita a SYSTEM e Administradores.

## Inventário

Enviado na primeira conexão, depois a cada `intervaloInventarioHoras` (padrão 6) **só se algo mudou**, e sempre que o
técnico clica em "Atualizar inventário agora". O log mostra "Inventário coletado em X ms". Regras e motivos:
[ADR-013](../docs/remote-management/decisoes.md).

## Terminal remoto

O técnico roda comandos avulsos de PowerShell ou CMD pela aba **Terminal** do dispositivo. Para funcionar, são
necessárias **duas chaves**, as duas desligadas por padrão:

1. **Na máquina (trava local):** só quem administra o computador liga. O servidor não consegue ligar.

   | Como | Comando (prompt como administrador) |
   |---|---|
   | Na instalação (EXE) | caixa "Liberar o terminal remoto", ou `JpHelpDeskAgentSetup.exe /quiet ... TERMINAL_REMOTO=1` |
   | Na instalação (MSI) | `msiexec /i JpHelpDeskAgent.msi ... TERMINAL_REMOTO=1 /qn` |
   | Depois de instalado | `"C:\Program Files\JP Help Desk Agent\JpHelpDesk.Agent.exe" terminal-remoto habilitar` (ou `desabilitar`, `status`) |

   O agente relê o `agent.json` a cada comando, e o painel vê a mudança no heartbeat seguinte (até 30 s).
2. **Na pessoa:** o ADMIN concede a permissão "Terminal remoto" na tela **Usuários**. Isso vale também para
   administradores.

Os comandos rodam como **SYSTEM**:

- tempo limite de 60 s por padrão, até 10 min;
- saída cortada em 1 Mi caracteres;
- um comando por vez;
- motivo obrigatório.

Cada comando fica no Event Log (Application, fonte "JP Help Desk Agent") e no log local, com id, shell e texto no
início e status no fim. Regras e limitações: [ADR-014](../docs/remote-management/decisoes.md).

## Processos e serviços (Fase 5a)

Qualquer pessoa da equipe que vê o dispositivo vê a lista de processos e serviços (aba **Processos e serviços**).
**Agir** (encerrar processo; iniciar, parar ou reiniciar serviço) exige as mesmas duas chaves do terminal:

1. **Trava local** (desligada por padrão):

   | Como | Comando (prompt como administrador) |
   |---|---|
   | Na instalação (EXE) | caixa "Liberar o gerenciamento de processos e serviços", ou `JpHelpDeskAgentSetup.exe /quiet ... GERENCIAMENTO_REMOTO=1` |
   | Na instalação (MSI) | `msiexec /i JpHelpDeskAgent.msi ... GERENCIAMENTO_REMOTO=1 /qn` |
   | Depois de instalado | `"C:\Program Files\JP Help Desk Agent\JpHelpDesk.Agent.exe" gerenciamento-remoto habilitar` (ou `desabilitar`, `status`) |
2. **Permissão "Gerenciamento remoto"** da pessoa, concedida pelo ADMIN na tela **Usuários**.

Cada ação pede motivo, vai para a auditoria e para o Event Log. O agente nunca encerra processos essenciais do
Windows nem a si mesmo, e não para o próprio serviço. Regras: [ADR-020](../docs/remote-management/decisoes.md).

## Monitoramento contínuo (Fase 5c)

A cada minuto o agente mede a CPU (média do minuto), a memória em uso e o uso dos discos locais, e manda ao
servidor pelo canal já aberto. Não exige trava nem permissão: é só leitura, como o inventário. Sem conexão, guarda
até 1 hora de medições na memória e envia quando reconecta. O servidor guarda 30 dias; a aba **Monitoramento** do
dispositivo mostra a última medição e o gráfico de 1 hora a 30 dias. Regras: [ADR-020](../docs/remote-management/decisoes.md).

## Alertas (Fase 5d)

Os alertas são calculados no servidor; o agente não ganhou nada novo para eles:

- **Offline:** o servidor usa o sinal de vida que o agente já manda a cada 30 s.
- **CPU, memória e disco:** o servidor usa as medições do monitoramento contínuo.
- **Serviço parado:** só para os serviços que a equipe marcou com o sino. O servidor pede a lista de serviços (a mesma
  da Fase 5a) a cada minuto aos computadores online. É só leitura, por isso não depende da trava
  `GERENCIAMENTO_REMOTO`.

Cada alerta abre um chamado ligado ao computador e é resolvido sozinho quando a situação normaliza. Regras:
[ADR-020](../docs/remote-management/decisoes.md).

## Auditoria (Fase 5e)

Tudo o que o agente faz a pedido de alguém vai para a trilha de auditoria do servidor:

- registro;
- terminal e acesso remoto;
- processos e serviços;
- arquivos;
- alertas.

O ADMIN consulta a trilha na tela **Auditoria**, com filtros por computador, quem fez, tipo, ação, período e texto. Ele
também pode exportar o resultado em CSV. A aba Auditoria do detalhe do computador tem um link para a tela já filtrada.

O teste de aceite com o agente instalado (serviço SYSTEM com `GERENCIAMENTO_REMOTO=1` e `TRANSFERENCIA_ARQUIVOS=1`) usa um
serviço descartável criado só para o teste. Nenhum serviço do Windows é parado. Detalhes:
[ADR-020, parte 5e](../docs/remote-management/decisoes.md).

## Transferência de arquivos (Fase 5b)

A aba **Arquivos** do detalhe do dispositivo navega pelas pastas do computador, baixa arquivos e envia arquivos
(até 100 MB). O arquivo passa pela API em blocos de 256 KB e não fica guardado no servidor. Exige duas chaves:

1. **Trava local** (desligada por padrão):

   | Como | Comando (prompt como administrador) |
   |---|---|
   | Na instalação (EXE) | caixa "Transferência de arquivos", ou `JpHelpDeskAgentSetup.exe /quiet ... TRANSFERENCIA_ARQUIVOS=1` |
   | Na instalação (MSI) | `msiexec /i JpHelpDeskAgent.msi ... TRANSFERENCIA_ARQUIVOS=1 /qn` |
   | Depois de instalado | `"C:\Program Files\JP Help Desk Agent\JpHelpDesk.Agent.exe" transferencia-arquivos habilitar` (ou `desabilitar`, `status`) |
2. **Permissão "Transferência de arquivos"** da pessoa, concedida pelo ADMIN na tela **Usuários**.

Proteções do agente:

- Só caminhos locais (`C:\...`). Caminhos de rede, `\\?\`, fluxos alternativos e `..` são recusados.
- A pasta de dados do agente, `System32\config` e as pastas de chaves do Windows não são lidas nem gravadas.
  `%windir%` e a pasta de instalação do agente não são gravadas. A regra vale também para o caminho real, então
  uma junção apontando para essas pastas é recusada.
- O envio nunca sobrescreve: grava num arquivo `.jphd-parcial` e só dá o nome final se o tamanho e o SHA-256
  conferem. Uma transferência parada por 2 minutos é cancelada e o parcial é apagado.

Cada transferência pede motivo e vai para a auditoria com caminho, tamanho e SHA-256, e para o Event Log.
Regras: [ADR-020](../docs/remote-management/decisoes.md).

## Acesso remoto (Fase 4, em andamento: assistido, não assistido, área de trabalho segura e sessões prontos)

O serviço roda na sessão 0, que não tem tela. Para ver e controlar a tela do usuário, o serviço inicia o próprio
executável na sessão do usuário: `JpHelpDesk.Agent.exe sessao-helper <pipe>`. Esse processo captura a tela, codifica
em H.264 e entrega os quadros ao serviço por um Named Pipe protegido. Ele **não acessa a rede** e não deve ser
executado à mão: sem o serviço do outro lado do pipe, ele encerra em 10 s.

Como funciona o acesso assistido:

1. O técnico pede pela aba "Acesso remoto" com um motivo, escolhendo "Ver" ou "Ver e controlar".
2. O serviço pergunta ao usuário logado por uma janela do Windows (Sim/Não, padrão Não), dizendo qual dos dois. Sem
   resposta em 60 s, o pedido é negado. Sem usuário logado, é recusado.
3. Com "Sim", o serviço inicia o helper. O helper abre a barra no alto da tela ("Acesso remoto: <técnico> está vendo
   esta tela", ou "está CONTROLANDO", e o botão "Encerrar") **antes** do primeiro quadro. Se a barra não abrir, nada
   é transmitido.
4. O vídeo, com o cursor desenhado, vai por WebRTC direto ao navegador do técnico (ou pelo TURN). A API só repassa a
   sinalização.
   - Com controle, o mouse e o teclado do técnico chegam por um canal de dados que **só o agente abre**. Cada
     mensagem é conferida e limitada (250/s) e o helper as aplica com `SendInput` (teclas por scancode: vale o
     layout deste computador).
   - O botão **"Só ver"** da barra tira o controle na hora: tudo é solto, nada mais é aplicado, e o técnico é avisado.
   - Com o agente instalado (SYSTEM), o controle alcança janelas de administrador, o UAC e a tela do Ctrl+Alt+Del, e a
     barra aparece também nelas. Em desenvolvimento (processo comum) não.
5. O fim pode vir do técnico, da barra, do navegador fechado ou da queda da conexão. A barra some e tudo fica no
   Event Log, no log local e na auditoria do servidor.

**Acesso não assistido** (sem a pergunta ao usuário), para servidores ou computadores sem ninguém para permitir. Exige
as duas chaves, como o terminal:

| Chave | Quem liga | Como |
|---|---|---|
| Trava local nesta máquina | o administrador do computador | caixa "Liberar o acesso não assistido" no EXE, `ACESSO_NAO_ASSISTIDO=1` no EXE/MSI silencioso, ou `JpHelpDesk.Agent.exe acesso-nao-assistido habilitar` (`desabilitar`, `status`) |
| Permissão do técnico | um ADMIN, na tela Usuários | botão "Permitir acesso não assistido" (retirar encerra na hora as sessões desse tipo em andamento) |

O agente confere a trava de novo em cada pedido: o servidor sozinho não consegue liberar. A barra aparece do mesmo
jeito, dizendo "Acesso remoto NÃO ASSISTIDO (sem pedir licença)", com "Só ver" e "Encerrar".

Com a trava liberada, e só com ela:
- o técnico alcança a **tela de login** quando ninguém está conectado (agente instalado);
- o botão **Ctrl+Alt+Del** funciona. O instalador e o comando ligam a política do Windows `SoftwareSASGeneration`
  (serviços) junto com a trava e a desligam com ela e na desinstalação.

**Várias sessões do Windows** (servidor com Área de Trabalho Remota, usuário desconectado): o agente informa as
sessões ao servidor, e a tela mostra a lista quando há duas ou mais. As sessões desconectadas aparecem desabilitadas,
porque não têm tela. O aceite, o helper e a barra vão para a sessão escolhida. Outra sessão que não a do próprio
processo só é alcançada com o agente instalado (SYSTEM). O Ctrl+Alt+Del só vale na tela física. Em sessão RDP a
captura usa GDI, porque a Duplicação da Área de Trabalho não existe lá.

**Media Foundation é obrigatório** para o vídeo. No Windows Server:
`Install-WindowsFeature Server-Media-Foundation` e reiniciar. Nas edições N/KN do Windows: Media Feature Pack. Sem
ele, o técnico recebe essa instrução como motivo da falha; o resto do agente funciona.

Modelo de acesso (aceite do usuário ou trava local + permissão, barra sempre visível) e detalhes técnicos:
[ADR-015 a ADR-019](../docs/remote-management/decisoes.md). Fora da rede local, o vídeo passa pelo TURN (coturn) do
docker-compose, se ele estiver configurado no servidor.

## Rodar em desenvolvimento (sem administrador)

```powershell
# 1. API local rodando (http://localhost:5288) e um token criado por um ADMIN:
#    POST /api/dispositivos/tokens-registro
# 2. Configuração de desenvolvimento
$dados = "$env:LOCALAPPDATA\JpHelpDesk\AgentDev"
New-Item -ItemType Directory -Force $dados | Out-Null
@{ servidorUrl = 'http://localhost:5288'; tokenRegistro = 'jpa_...' } | ConvertTo-Json | Out-File "$dados\agent.json" -Encoding ascii
# 3. Executar
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project agent/src/HelpDesk.Agent.Service
```

Em `Development` a chave fica no perfil do usuário, a pasta não recebe ACL e `http://localhost` é aceito.
Fora disso, o agente exige `https://` e precisa rodar como serviço (SYSTEM) ou administrador.

## Testes e publicação

```powershell
dotnet test --solution agent/HelpDesk.Agent.slnx
dotnet publish agent/src/HelpDesk.Agent.Service -c Release -r win-x64   # executável único, self-contained
```

## Instalador (WiX 7)

```powershell
dotnet build agent/installer/bundle -c Release
# agent/installer/bundle/bin/x64/Release/JpHelpDeskAgentSetup.exe  (EXE, pede endereço e token)
# agent/installer/msi/bin/x64/Release/JpHelpDeskAgent.msi          (MSI, para GPO/Intune)
```

O build publica o serviço (self-contained) e gera o MSI e o EXE — não é preciso instalar o WiX na máquina.
O uso do WiX 7 exige a EULA OSMF, aceita no projeto (`AcceptEula=wix7`, ADR-009).

| Uso | Comando (prompt como administrador) |
|---|---|
| Interativo | `JpHelpDeskAgentSetup.exe` |
| Silencioso (massa, Server Core) | `JpHelpDeskAgentSetup.exe /quiet SERVIDOR_URL=https://helpdesk.empresa.com TOKEN_REGISTRO=jpa_...` |
| MSI direto | `msiexec /i JpHelpDeskAgent.msi SERVIDOR_URL=... TOKEN_REGISTRO=... /qn` |
| Desinstalar | `JpHelpDeskAgentSetup.exe /uninstall /quiet` (remove serviço, chave da identidade e dados locais) |

A tela **Dispositivos > Tokens de instalação** mostra o comando silencioso pronto para copiar.
Como o token chega ao agente sem passar por logs: [ADR-012](../docs/remote-management/decisoes.md).
