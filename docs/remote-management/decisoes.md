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

## ADR-008 — Correção de dependências vulneráveis (2026-12-09)

**Contexto:** o restore apontou `Microsoft.AspNetCore.SignalR.Common 10.0.12` (alta, GHSA-334f-vvp4-7g6p) e
`System.Security.Cryptography.Pkcs 9.0.11` (alta/moderada; transitiva do SqlClient e já presente antes deste módulo).
**Decisão:** todos os pacotes Microsoft do backend atualizados para 10.0.16 (patch); `dotnet list package --vulnerable`
sem achados. O **runtime** ASP.NET Core instalado na máquina de desenvolvimento continua 10.0.12 e deve ser atualizado;
a imagem Docker `aspnet:10.0` já pega o patch mais recente a cada build.
