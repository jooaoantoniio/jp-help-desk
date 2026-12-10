using System.Net;
using System.Net.Sockets;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IInventarioService
{
    /// <summary>Grava o inventário enviado pelo agente (substitui o anterior).</summary>
    Task RegistrarAsync(Guid dispositivoId, InventarioRequest request, CancellationToken cancellationToken);

    /// <summary>Inventário mais recente, ou null se o agente ainda não enviou nenhum.</summary>
    Task<InventarioResponse?> ObterAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Pede ao agente online uma coleta imediata (mensagem fixa pelo canal WSS).</summary>
    Task SolicitarAsync(Guid dispositivoId, string? ip, CancellationToken cancellationToken);
}

/// <summary>Inventário de hardware e software (Remote Management, Fase 2 — ADR-013).</summary>
public class InventarioService(
    IInventarioRepository inventarios,
    IDispositivoRepository dispositivos,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    IHubContext<AgentesHub> hub,
    IUsuarioAtual usuarioAtual,
    TimeProvider timeProvider,
    ILogger<InventarioService> logger) : IInventarioService
{
    /// <summary>Nome da mensagem no agente (HelpDesk.Agent.Core.Contratos.ProtocoloAgente.MensagensServidor).</summary>
    public const string MensagemSolicitarInventario = "SolicitarInventario";

    public async Task RegistrarAsync(Guid dispositivoId, InventarioRequest request, CancellationToken cancellationToken)
    {
        var inventario = await inventarios.ObterAsync(dispositivoId, rastrear: true, cancellationToken);
        if (inventario is null)
        {
            inventario = new InventarioDispositivo { DispositivoId = dispositivoId };
            inventarios.Adicionar(inventario);
        }

        Aplicar(inventario, request, timeProvider.GetUtcNow());

        try
        {
            await inventarios.SalvarAlteracoesAsync(cancellationToken);
        }
        catch (DbUpdateException e)
        {
            // Dois envios simultâneos do mesmo agente (ex.: coleta periódica + pedido do técnico): o outro venceu.
            logger.LogWarning(e, "Inventário de {DispositivoId} não gravado por conflito de concorrência.", dispositivoId);
            throw new ConflitoException("Outro inventário deste dispositivo estava sendo gravado. Tente novamente.");
        }

        logger.LogInformation("Inventário de {DispositivoId} recebido: {Programas} programa(s), {Volumes} volume(s).",
            dispositivoId, inventario.Softwares.Count, inventario.Volumes.Count);
    }

    public async Task<InventarioResponse?> ObterAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        _ = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        var inventario = await inventarios.ObterAsync(dispositivoId, rastrear: false, cancellationToken);
        return inventario is null ? null : InventarioResponse.FromEntity(inventario);
    }

    public async Task SolicitarAsync(Guid dispositivoId, string? ip, CancellationToken cancellationToken)
    {
        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        if (!dispositivo.Ativo)
        {
            throw new RegraNegocioException("Dispositivo revogado não recebe pedidos.");
        }

        var conexoesAbertas = conexoes.ConexoesDe(dispositivoId);
        if (conexoesAbertas.Count == 0)
        {
            throw new ConflitoException("O dispositivo está offline. O inventário será atualizado quando ele se conectar.");
        }

        var usuario = await usuarioAtual.ObterAsync(cancellationToken);

        // Mensagem fixa e sem parâmetros: o agente só sabe "coletar inventário" (sem execução arbitrária).
        await hub.Clients.Clients(conexoesAbertas).SendAsync(MensagemSolicitarInventario, cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.InventarioSolicitado,
            $"Inventário de '{dispositivo.Hostname}' solicitado por {usuario.Nome}.", usuario.Id, dispositivoId, ip, cancellationToken);
    }

    // ---------- Conversão (com limpeza do que veio da máquina) ----------

    internal static void Aplicar(InventarioDispositivo inventario, InventarioRequest r, DateTimeOffset agora)
    {
        var h = r.Hardware!;
        inventario.ColetadoEm = r.ColetadoEm!.Value;
        inventario.RecebidoEm = agora;
        inventario.Fabricante = Texto(h.Fabricante);
        inventario.Modelo = Texto(h.Modelo);
        inventario.NumeroSerie = Texto(h.NumeroSerie);
        inventario.Processador = Texto(h.Processador);
        inventario.NucleosFisicos = h.NucleosFisicos;
        inventario.ProcessadoresLogicos = h.ProcessadoresLogicos;
        inventario.MemoriaTotalBytes = h.MemoriaTotalBytes;

        // Listas novas no lugar das antigas: o EF apaga as linhas anteriores e insere as novas.
        inventario.Sessoes = [.. r.Usuarios.Select(s => new SessaoUsuarioInventario
        {
            Usuario = s.Usuario.Trim(),
            TipoSessao = s.TipoSessao.Trim(),
            Ativa = s.Ativa
        })];

        inventario.Discos = [.. r.Discos.Select(d => new DiscoInventario
        {
            Modelo = d.Modelo.Trim(),
            TamanhoBytes = d.TamanhoBytes,
            TipoMidia = Texto(d.TipoMidia),
            Barramento = Texto(d.Barramento)
        })];

        inventario.Volumes = [.. r.Volumes.Select(v => new VolumeInventario
        {
            Letra = v.Letra.Trim(),
            Rotulo = Texto(v.Rotulo),
            SistemaArquivos = Texto(v.SistemaArquivos),
            TamanhoBytes = v.TamanhoBytes,
            // Livre nunca maior que o total (dado inconsistente não chega à tela como "-20% usado").
            LivreBytes = Math.Min(v.LivreBytes, v.TamanhoBytes)
        })];

        inventario.Redes = [.. r.Redes.Select(n => new RedeInventario
        {
            Nome = n.Nome.Trim(),
            Descricao = n.Descricao.Trim(),
            Mac = Texto(n.Mac),
            Ipv4 = Enderecos(n.Ipv4, AddressFamily.InterNetwork),
            Ipv6 = Enderecos(n.Ipv6, AddressFamily.InterNetworkV6),
            Gateways = Enderecos(n.Gateways, null),
            VelocidadeMbps = n.VelocidadeMbps
        })];

        inventario.Softwares = [.. r.Softwares.Select(s => new SoftwareInventario
        {
            Nome = s.Nome.Trim(),
            Versao = Texto(s.Versao),
            Fabricante = Texto(s.Fabricante),
            InstaladoEm = s.InstaladoEm,
            Escopo = s.Escopo.Trim(),
            Arquitetura = Texto(s.Arquitetura)
        })];
    }

    /// <summary>
    /// Só endereços IP válidos da família esperada, no formato canônico e sem índice de zona
    /// ("fe80::1%16" → "fe80::1": o número da placa só faz sentido na máquina de origem).
    /// </summary>
    internal static List<string> Enderecos(IEnumerable<string> valores, AddressFamily? familia) =>
    [
        .. valores
            .Select(v => IPAddress.TryParse(v?.Trim(), out var ip) && (familia is null || ip.AddressFamily == familia)
                ? new IPAddress(ip.GetAddressBytes()).ToString()
                : null)
            .OfType<string>()
            .Distinct()
    ];

    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}
