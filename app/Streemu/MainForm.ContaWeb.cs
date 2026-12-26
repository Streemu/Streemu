using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A conta, o Perfil e a entrada na casca web (spec 048): liga os módulos <c>entrada</c> e <c>minhaconta</c> (Ui/Web/ContaDaPonte.cs) ao que o app já faz (MainForm.{Conta,Nome,Avatar}.cs)
/// e decide se a entrada é a tela da casca ou a <see cref="Ui.EntradaView"/>. Com a chave desligada nada daqui muda o que se vê.
/// </summary>
public sealed partial class MainForm
{
    readonly ModeloDaEntrada _entradaModelo = new();
    readonly ModeloDaContaNaTela _contaNaTela = new();
    /// <summary>O app quer a tela de entrada (sem conta).</summary>
    bool _entradaPedida;
    /// <summary>A entrada é a tela da casca agora (a EntradaView fica guardada e a barra lateral some).</summary>
    bool _entradaNaCasca;
    CheckBox? _participarSemNavegador;
    readonly ConditionalWeakTable<AvatarImage, string> _avatarDaPagina = new();

    ModuloDaPonte ModuloDaEntrada() => ContaDaPonte.Entrada(_entradaModelo, IniciarEntradaUiAsync, ConcluirEntradaUiAsync,
        () => Conta.AbrirNavegador(UrlPrivacidade), () => CopiarEndereco(_entradaModelo.Endereco), AvisarEntrada);

    ModuloDaPonte ModuloDaMinhaConta() => ContaDaPonte.MinhaConta(new FonteDaMinhaConta(
        DadosDaMinhaContaAgora, _contaNaTela, MudarNomePelaCascaAsync, EscolherAvatarPelaCascaAsync,
        () => _myAvatar?.Clear(),
        ligado => _useDiscordAvatar.Checked = ligado,
        ligado => { if (_participarSemNavegador != null) _participarSemNavegador.Checked = ligado; AvisarMinhaConta(); },
        () => BeginInvoke(EntrarPelaConta), // troca de tela só depois da resposta
        d => Dialogos.PerguntarAsync(d),
        SairDoPcAsync,
        acao => _ = RodarAcaoAsync(acao),
        CancelarAcaoDaConta,
        () => CopiarEndereco(_contaNaTela.Endereco)));

    void AvisarEntrada() => AvisarModulo(RotasDaCasca.Entrada);
    void AvisarMinhaConta() => AvisarModulo(ContaDaPonte.NomeDoModulo);

    /// <summary>Decide onde a entrada aparece; chamado ao pedir ou tirar a entrada e a cada sincronização da casca (a chave ou a casca podem cair no meio).</summary>
    void SincronizarEntrada()
    {
        bool naCasca = _entradaPedida && ChaveInterfaceWeb.Ligada && PacoteWebEmbutido && TelasDaCasca.EstaMigrada(RotasDaCasca.Entrada)
            && CascaWeb.Sessao.PodeEntrar(true); // o mesmo critério da casca: depois de uma queda ela espera, e a entrada de sempre tem de cobrir a janela
        if (naCasca) _side.Visible = false; // sem conta a barra some, como com a EntradaView, que cobre a janela
        if (naCasca == _entradaNaCasca) return;
        _entradaNaCasca = naCasca;
        if (!naCasca && !_fullscreenStage) _side.Visible = true;
        if (_entrada == null) return;
        if (_entradaPedida && !naCasca) { _entrada.Bounds = ClientRectangle; _entrada.BringToFront(); }
        _entrada.Visible = _entradaPedida && !naCasca;
    }

    // ---- o que a entrada mostra, nas duas telas
    void EntradaPasso(int passo) { _entradaModelo.IrParaPasso(passo); _entrada?.Passo(passo); AvisarEntrada(); }
    void EntradaErro(string texto) { _entradaModelo.MostrarErro(texto); _entrada?.MostrarErro(texto); AvisarEntrada(); }
    void EntradaEndereco(string url) { _entradaModelo.MostrarEndereco(url); _entrada?.MostrarEndereco(url); AvisarEntrada(); }
    void EntradaOcupada(bool ocupada) { _entradaModelo.Ocupado = ocupada; _entrada?.Ocupado(ocupada); AvisarEntrada(); }

    // ---- a espera das ações da conta, nas duas telas
    void ContaEsperando(string texto) { _contaAcoes?.Esperando(texto); _contaNaTela.Esperando(texto); AvisarMinhaConta(); }
    void ContaLivre(string? aviso = null, bool erro = false) { _contaAcoes?.Livre(aviso, erro); _contaNaTela.Livre(aviso, erro); AvisarMinhaConta(); }

    void ContaSemNavegador(string url)
    {
        _contaAcoes?.Livre("Não consegui abrir o navegador. Copie este endereço e cole nele: " + url, erro: true);
        _contaNaTela.Livre(ModeloDaContaNaTela.NavegadorNaoAbriu, erro: true, endereco: url); // a página não recebe o endereço: pede para o app copiar
        AvisarMinhaConta();
    }

    static bool CopiarEndereco(string? endereco)
    {
        if (string.IsNullOrEmpty(endereco)) return false;
        try { Clipboard.SetText(endereco); return true; }
        catch (Exception e) when (e is ExternalException or ThreadStateException) { Log.Info($"Conta: não consegui copiar o endereço ({e.GetType().Name})."); return false; }
    }

    // ---- o Perfil
    DadosDaMinhaConta DadosDaMinhaContaAgora()
    {
        var conta = _conta;
        var imagem = MyAvatarImage();
        return new(conta is { TemConta: true }, Nick, imagem == null ? null : AvatarParaAPagina(imagem), _myAvatar?.HasAvatar == true,
            _useDiscordAvatar.Checked, _state.DiscordJoinNativo, conta?.Metodo, conta?.GoogleVinculado == true);
    }

    /// <summary>O quadro parado do avatar, na versão maior quando a origem tinha (o Perfil mostra a 88 px, em tela com escala; 64 px saíam borrados), feito uma vez por imagem.</summary>
    string AvatarParaAPagina(AvatarImage imagem) => _avatarDaPagina.GetValue(imagem, i =>
    {
        if (i.Grande is { } maior) return ArteParaAPagina.DataPng(maior);
        using var memoria = new MemoryStream();
        i.FrameAt(0).Save(memoria, ImageFormat.Png);
        return ArteParaAPagina.DataPng(memoria.ToArray());
    });

    async Task<(bool Ok, string Texto)> MudarNomePelaCascaAsync(string novo)
    {
        if (_conta is not { TemConta: true } conta) return (false, "Entre na sua conta para mudar o nome.");
        if (_nomeSalvando) return (false, "Ainda estou salvando o nome. Espere um instante.");
        _nomeSalvando = true;
        try
        {
            var r = await TrocarNomeDaContaAsync(conta, novo); // MainForm.Nome.cs
            if (!IsDisposed) { _nick.Text = Nick; AplicarNomeDaConta(); AvisarMinhaConta(); }
            return r;
        }
        finally { _nomeSalvando = false; }
    }

    /// <summary>A ação é assíncrona e a ponte já a começa fora do evento da página: o diálogo do Windows pode abrir.</summary>
    Task<(string? Recusa, string? Aviso)> EscolherAvatarPelaCascaAsync() => Task.FromResult(EscolherAvatarPelaCasca());

    (string? Recusa, string? Aviso) EscolherAvatarPelaCasca()
    {
        if (IsDisposed || PedirArquivoDoAvatar() is not { } caminho) return (null, null);
        var r = AplicarAvatar(caminho);
        if (r.Error != null)
        {
            // o motivo de um arquivo que não abre pode trazer a pasta: à página só vai a frase, nunca o caminho
            string motivo = r.Error.Contains('\\') ? "Não consegui abrir essa imagem." : r.Error;
            return (motivo + " Escolha outra imagem.", null);
        }
        return (null, r.Notice);
    }
}
