using System.Diagnostics;
using System.Text;
using HelpDesk.Agent.SessionHelper.Barra;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Codificacao;
using HelpDesk.Agent.SessionHelper.Entrada;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.SessionHelper;

/// <summary>Codificador de vídeo (abstração para testar o laço sem Media Foundation).</summary>
public interface ICodificadorVideo : IDisposable
{
    byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave);
}

/// <summary>O que o helper usa do sistema; os testes trocam por versões controladas.</summary>
/// <param name="AbrirBarra">
/// Mostra a barra visível: nome do técnico, ação ao clicar "Encerrar" e — só quando há controle — ação ao clicar "Só ver".
/// </param>
/// <param name="CriarInjetor">Mouse e teclado no monitor transmitido (só usado quando o usuário permitiu controle).</param>
public sealed record RecursosHelper(
    Func<List<MonitorSessao>> Monitores,
    Func<int, ICapturaTela> AbrirCaptura,
    Func<int, int, int, int, ICodificadorVideo> CriarCodificador,
    Func<OpcoesBarra, Action, Action?, IBarraSessao> AbrirBarra,
    Func<MonitorSessao, IInjetorEntrada> CriarInjetor,
    TimeProvider Tempo)
{
    /// <summary>Captura DXGI, codificador H.264 e barra Win32 do Windows.</summary>
    public static RecursosHelper DoWindows() => new(
        CapturaTela.MonitoresDaSessao,
        CapturaTela.Abrir, // DXGI; GDI numa sessão RDP sem DXGI (ADR-018, 4c)
        (largura, altura, qps, kbps) => new CodificadorWindows(new CodificadorH264(largura, altura, qps, kbps)),
        // Uma barra em cada área de trabalho que aparecer (inclusive a segura, como SYSTEM): ADR-018, 4b.
        (opcoes, aoEncerrar, aoRetirarControle) => new BarraAreasTrabalho(opcoes, aoEncerrar, aoRetirarControle, TimeProvider.System),
        monitor => new InjetorEntrada(monitor),
        TimeProvider.System);

    private sealed class CodificadorWindows(CodificadorH264 codificador) : ICodificadorVideo
    {
        public byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave) =>
            codificador.Codificar(nv12, horario100ns, forcarChave);

        public void Dispose() => codificador.Dispose();
    }
}

/// <summary>
/// O processo auxiliar na sessão do usuário (aberto pelo serviço com <c>sessao-helper</c>). Fala só com o serviço,
/// pelo pipe: apresenta-se (<see cref="TipoMensagem.Ola"/>), espera <see cref="TipoMensagem.Iniciar"/> e transmite
/// quadros H.264 até receber <see cref="TipoMensagem.Parar"/>, o pipe fechar ou o usuário clicar "Encerrar" na barra.
/// A barra é aberta antes do primeiro quadro e fechada depois do último. Não acessa a rede.
/// </summary>
public sealed class HelperSessao(CanalMensagens canal, RecursosHelper recursos)
{
    /// <summary>Tempo para o serviço mandar "Iniciar" depois do "Olá".</summary>
    public static readonly TimeSpan EsperaInicio = TimeSpan.FromSeconds(30);
    /// <summary>Espera antes de tentar a captura de novo quando ela falha (ex.: troca de área de trabalho).</summary>
    public static readonly TimeSpan EsperaRecaptura = TimeSpan.FromSeconds(1);

    private volatile bool _pedidoChave = true;
    private volatile bool _encerradoPeloUsuario;
    private volatile bool _controle;
    private IInjetorEntrada? _injetor;
    private bool _avisouRecusaEntrada;

    /// <summary>
    /// 0: encerrou normalmente (inclusive pelo usuário na barra); 2: parâmetros recusados ou serviço não mandou
    /// iniciar; 3: sem codificador H.264; 4: a barra não pôde ser mostrada (nada foi transmitido).
    /// </summary>
    public async Task<int> ExecutarAsync(CancellationToken ct)
    {
        await canal.EnviarAsync(TipoMensagem.Ola,
            JsonHelper.Serializar(new OlaHelper(Environment.ProcessId, Process.GetCurrentProcess().SessionId, recursos.Monitores())), ct);

        ParametrosTransmissao parametros;
        using (var espera = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            espera.CancelAfter(EsperaInicio);
            Mensagem? primeira;
            try
            {
                primeira = await canal.ReceberAsync(espera.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return 2;
            }

            if (primeira is not { Tipo: TipoMensagem.Iniciar } inicio)
            {
                return primeira is { Tipo: TipoMensagem.Parar } || primeira is null ? 0 : 2;
            }

            parametros = JsonHelper.Ler<ParametrosTransmissao>(inicio.Conteudo);
            if (parametros.Validar() is { } erro)
            {
                await EnviarErroAsync("Parâmetros recusados: " + erro, ct);
                return 2;
            }
        }

        using var parada = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // Controle só se o usuário permitiu "ver e controlar" — e só no monitor que ele está vendo ser transmitido.
        if (parametros.Controle)
        {
            if (recursos.Monitores().FirstOrDefault(m => m.Indice == parametros.Monitor) is { } monitor)
            {
                _injetor = recursos.CriarInjetor(monitor);
                _controle = true;
            }
            else
            {
                await EnviarErroAsync($"Monitor {parametros.Monitor} não encontrado: a sessão fica só com visualização.", ct);
            }
        }

        // Sem barra, sem transmissão: o usuário sempre vê que alguém está na tela (ADR-015). Com controle, a barra diz
        // "está controlando" e tem "Só ver" (ADR-017).
        IBarraSessao barra;
        try
        {
            barra = recursos.AbrirBarra(new OpcoesBarra(parametros.NomeTecnico.Trim(), parametros.NaoAssistido), () =>
            {
                _encerradoPeloUsuario = true;
                parada.Cancel();
            }, _controle ? RetirarControle : null);
        }
        catch (Exception e)
        {
            _controle = false;
            _injetor?.Dispose();
            await EnviarErroAsync(e is BarraIndisponivelException ? e.Message : "Não foi possível mostrar a barra de acesso remoto: " + e.Message, ct);
            return 4;
        }

        var leitura = LerComandosAsync(parada);
        var codigo = 0;
        try
        {
            codigo = await Task.Run(() => TransmitirAsync(parametros, parada.Token), parada.Token);
        }
        catch (OperationCanceledException) when (parada.IsCancellationRequested)
        {
            // Parar, pipe fechado, serviço encerrando ou "Encerrar" na barra.
        }
        finally
        {
            await parada.CancelAsync();
            await leitura;
            _controle = false;
            _injetor?.Dispose(); // solta teclas e botões antes de a barra sumir
            barra.Dispose(); // depois do último quadro
        }

        if (_encerradoPeloUsuario)
        {
            try
            {
                await canal.EnviarAsync(TipoMensagem.EncerradoPeloUsuario, ReadOnlyMemory<byte>.Empty, ct);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // Serviço já fechou o pipe: a sessão acaba do mesmo jeito.
            }
        }
        return codigo;
    }

    private async Task LerComandosAsync(CancellationTokenSource parada)
    {
        try
        {
            while (!parada.IsCancellationRequested)
            {
                var mensagem = await canal.ReceberAsync(parada.Token);
                switch (mensagem?.Tipo)
                {
                    case TipoMensagem.PedirQuadroChave:
                        _pedidoChave = true;
                        break;
                    case TipoMensagem.Entrada:
                        // Conferido de novo aqui (formato inválido encerra a sessão); sem controle, é ignorado.
                        var evento = EventoEntrada.Ler(mensagem.Value.Conteudo);
                        if (_controle && _injetor is { } injetor && !injetor.Aplicar(evento) && !_avisouRecusaEntrada)
                        {
                            _avisouRecusaEntrada = true;
                            await EnviarErroAsync("O Windows recusou mouse/teclado (provavelmente uma janela de administrador está na frente).", parada.Token);
                        }
                        break;
                    case TipoMensagem.Parar:
                    case null:
                        await parada.CancelAsync();
                        return;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidDataException or ObjectDisposedException)
        {
            await parada.CancelAsync();
        }
    }

    /// <summary>"Só ver" na barra (thread da barra): para de aplicar entrada na hora, solta o que estiver pressionado e avisa o serviço.</summary>
    private void RetirarControle()
    {
        _controle = false;
        _injetor?.SoltarTudo();
        _ = AvisarControleRetiradoAsync();
    }

    private async Task AvisarControleRetiradoAsync()
    {
        try
        {
            await canal.EnviarAsync(TipoMensagem.ControleRetirado, ReadOnlyMemory<byte>.Empty);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Serviço já fechou o pipe.
        }
    }

    private async Task<int> TransmitirAsync(ParametrosTransmissao p, CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(1.0 / p.QuadrosPorSegundo);
        var inicio = recursos.Tempo.GetTimestamp();
        ICapturaTela? captura = null;
        ICodificadorVideo? codificador = null;
        (int Largura, int Altura, int Fator) formato = default;
        byte[] nv12 = [];
        var temImagem = false;
        var composicao = new ComposicaoPonteiro();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var comeco = recursos.Tempo.GetTimestamp();
                try
                {
                    captura ??= recursos.AbrirCaptura(p.Monitor);
                    var mudou = captura.Capturar((int)intervalo.TotalMilliseconds);
                    temImagem |= mudou;

                    // Tamanho da tela mudou (ou primeira vez): refaz a conversão e o codificador.
                    var fator = ConversorNv12.FatorReducao(captura.Largura, p.LarguraMaxima);
                    var (ls, hs) = ConversorNv12.TamanhoSaida(captura.Largura, captura.Altura, fator);
                    if (codificador is null || formato != (ls, hs, fator))
                    {
                        codificador?.Dispose();
                        codificador = recursos.CriarCodificador(ls, hs, p.QuadrosPorSegundo, p.TaxaKbps);
                        formato = (ls, hs, fator);
                        nv12 = new byte[ConversorNv12.TamanhoNv12(ls, hs)];
                        _pedidoChave = true;
                    }

                    // Tela parada e mouse parado: não codifica de novo, a menos que alguém precise de um quadro-chave.
                    if (temImagem && (mudou || composicao.PonteiroMudou(captura) || _pedidoChave))
                    {
                        var chave = _pedidoChave;
                        _pedidoChave = false;
                        var imagem = composicao.Compor(captura, mudou);
                        ConversorNv12.Converter(imagem, captura.Largura, captura.Altura, captura.Passo, fator, nv12);
                        var horario = recursos.Tempo.GetElapsedTime(inicio).Ticks;
                        if (codificador.Codificar(nv12, horario, chave) is { } quadro)
                        {
                            var ehChave = AnnexB.EhQuadroChave(quadro);
                            await canal.EnviarAsync(TipoMensagem.QuadroVideo, new QuadroVideo(horario, ehChave, quadro).Serializar(), ct);
                        }
                        else if (chave)
                        {
                            _pedidoChave = true; // Saída ainda não veio: o próximo quadro tenta de novo.
                        }
                    }
                }
                catch (CapturaIndisponivelException e)
                {
                    captura?.Dispose();
                    captura = null;
                    await EnviarErroAsync(e.Message, ct);
                    await Task.Delay(EsperaRecaptura, recursos.Tempo, ct);
                    continue;
                }

                var restante = intervalo - recursos.Tempo.GetElapsedTime(comeco);
                if (restante > TimeSpan.Zero)
                {
                    await Task.Delay(restante, recursos.Tempo, ct);
                }
            }

            return 0;
        }
        catch (CodificadorIndisponivelException e)
        {
            await EnviarErroAsync(e.Message, ct);
            return 3;
        }
        finally
        {
            codificador?.Dispose();
            captura?.Dispose();
        }
    }

    private async Task EnviarErroAsync(string mensagem, CancellationToken ct)
    {
        try
        {
            await canal.EnviarAsync(TipoMensagem.Erro, Encoding.UTF8.GetBytes(mensagem), ct);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Sem canal, não há a quem avisar.
        }
    }
}
