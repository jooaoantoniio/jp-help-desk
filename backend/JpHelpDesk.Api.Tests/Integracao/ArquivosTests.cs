using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 5 (parte 5b): transferência de arquivos. Permissão "Transferência de arquivos" + trava local;
/// blocos pedidos um a um pelo canal do agente; SHA-256 conferido nos dois lados; auditoria com caminho, tamanho, hash e
/// motivo. O agente aqui é um disco falso falando o protocolo do hub à mão; o ciclo com o runtime real do agente está em
/// AgenteRealTests, e os arquivos de verdade no Windows, nos testes do agente.
/// </summary>
public class ArquivosTests(ApiFactory api)
{
    private const int Bloco = 256 * 1024;

    // ---------- Pastas ----------

    [Fact]
    public async Task Tecnico_autorizado_ve_as_unidades_e_as_pastas()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        disco.Arquivos[@"C:\Users\ana\relatorio.txt"] = "abc"u8.ToArray();
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var unidades = await (await tecnico.GetAsync(Rota(agente, "arquivos"))).EsperarAsync(HttpStatusCode.OK);
        var pasta = await (await tecnico.GetAsync(Rota(agente, "arquivos?caminho=" + Uri.EscapeDataString(@"C:\Users\ana")))).EsperarAsync(HttpStatusCode.OK);

        Assert.Equal("", unidades.GetProperty("caminho").GetString());
        Assert.Equal(@"C:\", Assert.Single(unidades.GetProperty("itens").EnumerateArray()).GetProperty("nome").GetString());
        var item = Assert.Single(pasta.GetProperty("itens").EnumerateArray());
        Assert.Equal("relatorio.txt", item.GetProperty("nome").GetString());
        Assert.Equal(3, item.GetProperty("tamanhoBytes").GetInt64());
    }

    [Fact]
    public async Task Pasta_recusada_pelo_computador_vira_409_com_o_motivo()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        disco.Recusar = "Esta pasta é protegida pelo agente.";
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.GetAsync(Rota(agente, "arquivos?caminho=C:%5CProgramData%5CJpHelpDesk"))).EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("protegida", erro.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Sem_a_permissao_nada_e_visto_e_a_tentativa_de_baixar_fica_na_auditoria()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var (tecnico, _) = await UsuarioAsync("TECNICO");
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        Assert.Equal(HttpStatusCode.Forbidden, (await tecnico.GetAsync(Rota(agente, "arquivos"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tecnico.PostAsJsonAsync(Rota(agente, "arquivos/download"),
            new { caminho = @"C:\x.txt", motivo = "Teste de permissão" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync(Rota(agente, "arquivos"))).StatusCode);

        Assert.Empty(disco.Operacoes);
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "TRANSFERENCIA_NEGADA"
            && e.GetProperty("detalhes").GetString()!.Contains(@"C:\x.txt"));
    }

    [Fact]
    public async Task Com_a_trava_da_maquina_bloqueada_nada_vai_ao_agente()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: true, gerenciamentoRemoto: true, transferenciaArquivos: false);
        var recebeu = false;
        conexao.On<JsonElement>("PedidoArquivo", _ => recebeu = true);
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.GetAsync(Rota(agente, "arquivos"))).EsperarAsync(HttpStatusCode.BadRequest);

        Assert.Contains("TRANSFERENCIA_ARQUIVOS=1", erro.GetProperty("detail").GetString());
        Assert.False(recebeu);
        Assert.False((await agente.ObterComoEquipeAsync()).GetProperty("transferenciaArquivosHabilitado").GetBoolean());
    }

    // ---------- Download ----------

    [Fact]
    public async Task Download_vem_em_blocos_com_o_nome_certo_e_a_auditoria_guarda_tamanho_sha_e_motivo()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var conteudo = Aleatorios(Bloco * 2 + 123);
        disco.Arquivos[@"C:\Users\ana\Relatório final.xlsx"] = conteudo;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resposta = await tecnico.PostAsJsonAsync(Rota(agente, "arquivos/download"),
            new { caminho = @"C:\Users\ana\Relatório final.xlsx", motivo = "Chamado #77: planilha corrompida" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(conteudo, await resposta.Content.ReadAsByteArrayAsync());
        Assert.Equal(conteudo.Length, resposta.Content.Headers.ContentLength);
        Assert.Equal("Relatório final.xlsx", resposta.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(["ABRIR_LEITURA", "LER_BLOCO 0", $"LER_BLOCO {Bloco}", $"LER_BLOCO {Bloco * 2}"], disco.Operacoes);
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "ARQUIVO_BAIXADO"
            && e.GetProperty("detalhes").GetString()!.Contains(Sha(conteudo))
            && e.GetProperty("detalhes").GetString()!.Contains($"{conteudo.Length} bytes")
            && e.GetProperty("detalhes").GetString()!.Contains("planilha corrompida"));
    }

    [Fact]
    public async Task Download_recusado_pelo_computador_vira_409_auditado()
    {
        var (agente, _) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.PostAsJsonAsync(Rota(agente, "arquivos/download"),
            new { caminho = @"C:\nao-existe.txt", motivo = "Verificar log" })).EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("não encontrado", erro.GetProperty("detail").GetString());
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "TRANSFERENCIA_FALHOU"
            && e.GetProperty("detalhes").GetString()!.Contains("não encontrado"));
    }

    [Fact]
    public async Task Download_com_sha_diferente_interrompe_a_resposta_e_audita_a_falha()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        disco.Arquivos[@"C:\a.bin"] = Aleatorios(1000);
        disco.MentirNoSha = true;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        // O cabeçalho 200 já saiu quando o hash é conferido: o navegador recebe uma conexão interrompida, não um arquivo.
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var resposta = await tecnico.PostAsJsonAsync(Rota(agente, "arquivos/download"), new { caminho = @"C:\a.bin", motivo = "Teste de hash" });
            await resposta.Content.ReadAsByteArrayAsync();
        });

        await Esperar.AteAsync(async () => (await AuditoriaAsync(agente)).Any(e => e.GetProperty("acao").GetString() == "TRANSFERENCIA_FALHOU"
            && e.GetProperty("detalhes").GetString()!.Contains("SHA-256")), segundos: 10);
        Assert.DoesNotContain(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "ARQUIVO_BAIXADO");
    }

    // ---------- Envio ----------

    [Fact]
    public async Task Envio_vai_em_blocos_o_agente_confere_o_sha_e_a_auditoria_guarda_tudo()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var conteudo = Aleatorios(Bloco + 500);
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resultado = await (await tecnico.PostAsync(RotaEnvio(agente, @"C:\Users\ana\Desktop", "instalador ação.msi", "Instalar a correção do chamado #80"),
            Corpo(conteudo))).EsperarAsync(HttpStatusCode.OK);

        Assert.Equal(@"C:\Users\ana\Desktop\instalador ação.msi", resultado.GetProperty("caminho").GetString());
        Assert.Equal(Sha(conteudo), resultado.GetProperty("sha256").GetString());
        Assert.Equal(conteudo, disco.Arquivos[@"C:\Users\ana\Desktop\instalador ação.msi"]);
        Assert.Equal(["ABRIR_ESCRITA", "ESCREVER_BLOCO 0", $"ESCREVER_BLOCO {Bloco}", "CONCLUIR_ESCRITA"], disco.Operacoes);
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "ARQUIVO_ENVIADO"
            && e.GetProperty("detalhes").GetString()!.Contains(Sha(conteudo))
            && e.GetProperty("detalhes").GetString()!.Contains("correção do chamado #80"));
    }

    [Fact]
    public async Task Envio_para_arquivo_existente_e_recusado_e_auditado()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        disco.Arquivos[@"C:\Temp\a.txt"] = "original"u8.ToArray();
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.PostAsync(RotaEnvio(agente, @"C:\Temp", "a.txt", "Substituir config"), Corpo("novo"u8.ToArray())))
            .EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("Já existe", erro.GetProperty("detail").GetString());
        Assert.Equal("original"u8.ToArray(), disco.Arquivos[@"C:\Temp\a.txt"]);
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "TRANSFERENCIA_FALHOU");
    }

    [Fact]
    public async Task Envio_que_falha_no_meio_cancela_no_agente_e_audita_ate_onde_foi()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        disco.FalharNoBloco = Bloco;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.PostAsync(RotaEnvio(agente, @"C:\Temp", "b.bin", "Enviar pacote"), Corpo(Aleatorios(Bloco * 2))))
            .EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("Disco cheio", erro.GetProperty("detail").GetString());
        await Esperar.AteAsync(() => Task.FromResult(disco.Operacoes.Contains("CANCELAR")), segundos: 5);
        Assert.False(disco.Arquivos.ContainsKey(@"C:\Temp\b.bin"));
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "TRANSFERENCIA_FALHOU"
            && e.GetProperty("detalhes").GetString()!.Contains($"interrompido em {Bloco} de {Bloco * 2} bytes"));
    }

    [Theory]
    [InlineData("pasta=C:%5CTemp&nome=a%2Fb.txt&motivo=Motivo%20ok")]
    [InlineData("pasta=C:%5CTemp&nome=a.txt&motivo=ok")]
    [InlineData("pasta=&nome=a.txt&motivo=Motivo%20ok")]
    [InlineData("nome=a.txt&motivo=Motivo%20ok")]
    public async Task Envio_invalido_e_recusado_antes_do_agente(string consulta)
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resposta = await tecnico.PostAsync(Rota(agente, "arquivos/envio?" + consulta), Corpo("x"u8.ToArray()));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Empty(disco.Operacoes);
    }

    [Fact]
    public async Task Envio_que_nao_e_octet_stream_e_recusado()
    {
        var (agente, disco) = await AgenteComDiscoAsync();
        await using var limpar = agente;
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resposta = await tecnico.PostAsJsonAsync(RotaEnvio(agente, @"C:\Temp", "a.json", "Enviar json"), new { a = 1 });

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, resposta.StatusCode);
        Assert.Empty(disco.Operacoes);
    }

    // ---------- Hub e permissão ----------

    [Fact]
    public async Task Hub_recusa_resposta_com_bloco_grande_demais_ou_hash_malformado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, transferenciaArquivos: true);

        await Assert.ThrowsAsync<HubException>(() => conexao.InvokeAsync("ResponderArquivo",
            new { pedidoId = Guid.NewGuid(), dados = new byte[Bloco + 1] }));
        await Assert.ThrowsAsync<HubException>(() => conexao.InvokeAsync("ResponderArquivo",
            new { pedidoId = Guid.NewGuid(), sha256 = "nao-e-hash" }));
    }

    [Fact]
    public async Task Admin_concede_e_retira_a_permissao_com_auditoria_e_usuario_comum_nao_recebe()
    {
        var (_, id) = await UsuarioAsync("TECNICO");
        var (_, idUsuario) = await UsuarioAsync("USUARIO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var concedido = await (await admin.PutAsJsonAsync($"/api/usuarios/{id}/transferencia-arquivos", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        var retirado = await (await admin.PutAsJsonAsync($"/api/usuarios/{id}/transferencia-arquivos", new { permitido = false })).EsperarAsync(HttpStatusCode.OK);
        var comum = await admin.PutAsJsonAsync($"/api/usuarios/{idUsuario}/transferencia-arquivos", new { permitido = true });
        var tecnicoTentando = await (await api.ClienteComoAsync(ApiFactory.Tecnico))
            .PutAsJsonAsync($"/api/usuarios/{id}/transferencia-arquivos", new { permitido = true });

        Assert.True(concedido.GetProperty("transferenciaArquivos").GetBoolean());
        Assert.False(retirado.GetProperty("transferenciaArquivos").GetBoolean());
        Assert.False(retirado.GetProperty("gerenciamentoRemoto").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, comum.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tecnicoTentando.StatusCode);

        var auditoria = await admin.GetFromJsonAsync<JsonElement>("/api/dispositivos/auditoria?tamanhoPagina=50");
        var acoes = auditoria.GetProperty("itens").EnumerateArray().Select(e => e.GetProperty("acao").GetString()).ToList();
        Assert.Contains("PERMISSAO_TRANSFERENCIA_CONCEDIDA", acoes);
        Assert.Contains("PERMISSAO_TRANSFERENCIA_REVOGADA", acoes);
    }

    // ---------- Apoio ----------

    private async Task<(AgenteDeTeste Agente, DiscoFalso Disco)> AgenteComDiscoAsync()
    {
        var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, transferenciaArquivos: true);
        var disco = new DiscoFalso();
        disco.Ligar(conexao);
        return (agente, disco);
    }

    private static string Rota(AgenteDeTeste agente, string caminho) => $"/api/dispositivos/{agente.DispositivoId}/{caminho}";

    private static string RotaEnvio(AgenteDeTeste agente, string pasta, string nome, string motivo) =>
        Rota(agente, $"arquivos/envio?pasta={Uri.EscapeDataString(pasta)}&nome={Uri.EscapeDataString(nome)}&motivo={Uri.EscapeDataString(motivo)}");

    private static ByteArrayContent Corpo(byte[] dados)
    {
        var corpo = new ByteArrayContent(dados);
        corpo.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return corpo;
    }

    private static byte[] Aleatorios(int tamanho)
    {
        var dados = new byte[tamanho];
        Random.Shared.NextBytes(dados);
        return dados;
    }

    private static string Sha(byte[] dados) => Convert.ToHexStringLower(SHA256.HashData(dados));

    private async Task<List<JsonElement>> AuditoriaAsync(AgenteDeTeste agente)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var corpo = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}&tamanhoPagina=50");
        return [.. corpo.GetProperty("itens").EnumerateArray()];
    }

    /// <summary>Usuário novo a cada teste: a permissão é estado global, e os usuários do seed são compartilhados.</summary>
    private async Task<(HttpClient Cliente, int Id)> UsuarioAsync(string perfil)
    {
        var (id, email) = await api.CriarUsuarioAsync(perfil);
        return (await api.ClienteComoAsync(email), id);
    }

    private async Task<(HttpClient Cliente, int Id)> TecnicoComPermissaoAsync()
    {
        var (cliente, id) = await UsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{id}/transferencia-arquivos", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        return (cliente, id);
    }

    /// <summary>Disco em memória que responde ao protocolo de arquivos do agente (o mesmo do runtime real).</summary>
    private sealed class DiscoFalso
    {
        private readonly Lock _trava = new();
        private readonly Dictionary<Guid, (string Caminho, bool Gravacao, MemoryStream Dados, long Tamanho)> _abertas = [];

        public Dictionary<string, byte[]> Arquivos { get; } = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _operacoes = [];

        /// <summary>Cópia das operações recebidas (o handler roda em outra thread).</summary>
        public List<string> Operacoes
        {
            get
            {
                lock (_trava)
                {
                    return [.. _operacoes];
                }
            }
        }
        public string? Recusar { get; set; }
        public bool MentirNoSha { get; set; }
        public long? FalharNoBloco { get; set; }

        public void Ligar(HubConnection conexao) =>
            conexao.On<JsonElement>("PedidoArquivo", pedido =>
            {
                object? resposta;
                lock (_trava)
                {
                    resposta = Responder(pedido);
                }

                if (resposta is not null)
                {
                    _ = conexao.InvokeAsync("ResponderArquivo", resposta);
                }
            });

        private object? Responder(JsonElement p)
        {
            var pedidoId = p.GetProperty("pedidoId").GetGuid();
            var operacao = p.GetProperty("operacao").GetString()!;
            var caminho = p.TryGetProperty("caminho", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var transferencia = p.TryGetProperty("transferenciaId", out var t) && t.ValueKind == JsonValueKind.String ? t.GetGuid() : Guid.Empty;
            var posicao = p.GetProperty("posicao").GetInt64();
            _operacoes.Add(operacao is "LER_BLOCO" or "ESCREVER_BLOCO" ? $"{operacao} {posicao}" : operacao);

            if (Recusar is not null)
            {
                return new { pedidoId, erro = Recusar };
            }

            switch (operacao)
            {
                case "LISTAR_PASTA":
                    if (string.IsNullOrEmpty(caminho))
                    {
                        return new { pedidoId, caminho = "", itens = new[] { new { nome = @"C:\", pasta = true } } };
                    }

                    var itens = Arquivos.Where(a => string.Equals(Path.GetDirectoryName(a.Key.Replace('\\', '/'))!.Replace('/', '\\'), caminho, StringComparison.OrdinalIgnoreCase))
                        .Select(a => new { nome = a.Key[(a.Key.LastIndexOf('\\') + 1)..], pasta = false, tamanhoBytes = (long?)a.Value.Length })
                        .ToArray();
                    return new { pedidoId, caminho, itens };

                case "ABRIR_LEITURA":
                    if (caminho is null || !Arquivos.TryGetValue(caminho, out var conteudo))
                    {
                        return new { pedidoId, erro = "Arquivo ou pasta não encontrado." };
                    }

                    var leitura = Guid.NewGuid();
                    _abertas[leitura] = (caminho, false, new MemoryStream(conteudo), conteudo.Length);
                    return new { pedidoId, caminho, transferenciaId = leitura, tamanhoBytes = (long)conteudo.Length };

                case "LER_BLOCO":
                {
                    var aberta = _abertas[transferencia];
                    var bloco = new byte[(int)Math.Min(Bloco, aberta.Tamanho - posicao)];
                    aberta.Dados.Position = posicao;
                    aberta.Dados.ReadExactly(bloco);
                    var fim = posicao + bloco.Length == aberta.Tamanho;
                    var sha = fim ? (MentirNoSha ? new string('0', 64) : Sha(aberta.Dados.ToArray())) : null;
                    return new { pedidoId, dados = bloco, sha256 = sha };
                }

                case "ABRIR_ESCRITA":
                    if (caminho is null || Arquivos.ContainsKey(caminho))
                    {
                        return new { pedidoId, erro = "Já existe este arquivo. O agente não sobrescreve." };
                    }

                    var gravacao = Guid.NewGuid();
                    _abertas[gravacao] = (caminho, true, new MemoryStream(), p.GetProperty("tamanhoBytes").GetInt64());
                    return new { pedidoId, caminho, transferenciaId = gravacao };

                case "ESCREVER_BLOCO":
                    if (posicao == FalharNoBloco)
                    {
                        return new { pedidoId, erro = "Erro de leitura ou gravação: Disco cheio." };
                    }

                    _abertas[transferencia].Dados.Write(p.GetProperty("dados").GetBytesFromBase64());
                    return new { pedidoId };

                case "CONCLUIR_ESCRITA":
                {
                    var aberta = _abertas[transferencia];
                    var dados = aberta.Dados.ToArray();
                    if (Sha(dados) != p.GetProperty("sha256").GetString())
                    {
                        return new { pedidoId, erro = "SHA-256 não confere." };
                    }

                    Arquivos[aberta.Caminho] = dados;
                    _abertas.Remove(transferencia);
                    return new { pedidoId, caminho = aberta.Caminho, tamanhoBytes = (long)dados.Length, sha256 = Sha(dados) };
                }

                case "CANCELAR":
                    _abertas.Remove(transferencia);
                    return null; // o servidor não espera resposta do cancelamento

                default:
                    return new { pedidoId, erro = "Operação desconhecida." };
            }
        }
    }
}
