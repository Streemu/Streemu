using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Denunciar uma live (spec 029, E3): a bandeira da barra do player abre a janela, e o envio sai em segundo plano para <c>POST /denuncia</c>. O app mostra SEMPRE o mesmo
/// agradecimento, qualquer que seja a resposta do servidor (spec 029, 3.1). <b>Nada aqui vai ao log nem à telemetria</b> (15.16): nem "denúncia", nem a categoria, nem o
/// alvo. Por isso o aviso NÃO passa pelo <c>Notify</c> (que loga o que mostra) nem pelo <c>MostrarBalao</c> (que loga o balão calado pelo modo silêncio).
/// </summary>
public sealed partial class MainForm
{
    /// <summary>O que a barra do player precisa para denunciar a live desta ligação (quem assiste).</summary>
    PlayerOverlay.ReportHook DenunciaDoPlayer(PeerLink link) => new(() => AlvoDaDenuncia(link), AbrirDenuncia, AvisoDaDenuncia);

    /// <summary>
    /// Grupo e live da ligação, ou nulo se não dá para saber (sem conta, live sem dono na sala, ou dois grupos em comum e nenhum mostra a live). A live é o <c>sala</c> do
    /// <c>ao_vivo</c> do membro (guardado na ligação como <c>StreamId</c>) e o grupo é o da sala em que esse membro aparece transmitindo essa live.
    /// </summary>
    DenunciaAlvo? AlvoDaDenuncia(PeerLink link) => link.IAmSender ? null : AlvoDaDenuncia(link.PeerId, link.PeerNick, link.StreamId);

    /// <summary>O mesmo para uma live que eu assisto sem ligação do app (a de navegador, MainForm.NavegadorAssistir.cs).</summary>
    DenunciaAlvo? AlvoDaDenuncia(string donoId, string donoNick, string? streamId)
    {
        if (streamId is not { Length: > 0 } live || _salaUnida is not { } sala || _conta is not { TemConta: true }) return null;
        if (sala.GrupoDaLive(donoId, live) is not { Length: > 0 } grupo) return null;
        string apelido = sala.Find(donoId) is { } membro ? NomeNaTela(membro) : NomeNaTela(donoId, donoNick);
        return new DenunciaAlvo(grupo, live, apelido);
    }

    /// <summary>Abre a caixa (a da página, com a interface nova; a janela de sempre sem ela) e, ao enviar, tira a imagem (se a pessoa pediu), manda em segundo plano e agradece. Cancelar não faz nada e não captura nada.</summary>
    void AbrirDenuncia(DenunciaAlvo alvo, Func<byte[]?>? capturar)
    {
        if (MenuNaPagina) { _ = AbrirDenunciaNaPaginaAsync(alvo, capturar); return; }
        AbrirDenunciaDeSempre(alvo, capturar);
    }

    /// <summary>A caixa na janela de página, por cima do palco (MainForm.MenusWeb.cs). Ela já está escondida quando o pedido volta, então não sai na imagem.</summary>
    async Task AbrirDenunciaNaPaginaAsync(DenunciaAlvo alvo, Func<byte[]?>? capturar)
    {
        try
        {
            var janela = Janela();
            if (!await janela.PrepararAsync()) { if (!IsDisposed) AbrirDenunciaDeSempre(alvo, capturar); return; }
            if (IsDisposed) return;
            var escolha = await janela.PedirDenunciaAsync(alvo.Apelido, capturar != null);
            if (IsDisposed) return;
            if (escolha is not { } pedido) { if (janela.DenunciaSemPagina || janela.Desistiu) AbrirDenunciaDeSempre(alvo, capturar); return; } // a página caiu no meio: a janela de sempre, para a denúncia não se perder
            EnviarDenuncia(alvo, pedido.Categoria, pedido.Texto, ImagemDaDenuncia(pedido, capturar));
        }
        catch (Exception) { /* sem log: nada da denúncia vai a arquivo nem à telemetria */ }
    }

    /// <summary>A imagem só nasce aqui, depois do Enviar. Se a captura falhar (player fechou, sem memória), a denúncia vai sem imagem em vez de sumir.</summary>
    internal static byte[]? ImagemDaDenuncia(PedidoDeDenuncia pedido, Func<byte[]?>? capturar)
    {
        if (!pedido.Anexar || !Denuncia.PodeAnexarImagem(pedido.Categoria)) return null;
        try { return capturar?.Invoke(); }
        catch (Exception) { return null; } // sem log: nada da denúncia vai a arquivo nem à telemetria
    }

    void AbrirDenunciaDeSempre(DenunciaAlvo alvo, Func<byte[]?>? capturar)
    {
        using var janela = new DenunciaForm(alvo.Apelido, capturar);
        bool comDono = Visible && WindowState != FormWindowState.Minimized; // minimizado o "centro do dono" cairia fora da tela
        janela.StartPosition = comDono ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        var resultado = comDono ? janela.ShowDialog(this) : janela.ShowDialog();
        if (resultado != DialogResult.OK || janela.Categoria is not { } categoria) return;
        EnviarDenuncia(alvo, categoria, janela.Texto, janela.CapturarAoEnviar()); // a imagem só nasce aqui, depois do Enviar
    }

    void EnviarDenuncia(DenunciaAlvo alvo, CategoriaDenuncia categoria, string? texto, byte[]? imagem)
    {
        var corpo = Denuncia.MontarCorpo(alvo, categoria, texto, imagem);
        if (_conta is { TemConta: true } conta)
            _ = Task.Run(async () => { try { await conta.DenunciarAsync(corpo); } catch { /* sem log: o agradecimento já foi dado e o servidor não diz se aceitou */ } });
        AvisoDaDenuncia(Denuncia.Agradecimento);
    }

    /// <summary>Aviso curto na barra de status e no balão da bandeja, sem escrever no log (ver o resumo da classe). Não faz nada em teste automático.</summary>
    void AvisoDaDenuncia(string texto)
    {
        _groupStatus.Text = texto;
        if (CascaAVista) _cascaWeb?.EmitirEvento(DialogosDaCasca.EventoAviso, new System.Text.Json.Nodes.JsonObject { ["texto"] = texto, ["tipo"] = "info" }); // direto, sem a reserva que loga
        if (_tray != null && !Automated && !ModoSilencio.Ativo) _tray.ShowBalloonTip(5000, UiBrand.Name, texto, ToolTipIcon.Info);
    }
}
