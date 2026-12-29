using Streemu.Ui.Insignias;
using Streemu.Ui.Insignias.Pacotes;
using Streemu.Ui.Web;

namespace Streemu;

/// <summary>
/// O fichário da casca web (spec 048, F7b): a tela <c>fichario</c> da página. Não é uma vista nova da janela: é a vista das Configurações com a página mostrando o fichário (assim o <c>ApplyView</c> e a live não são tocados).
/// Quem pede é a barra (<c>barra.ir</c> com <c>destino: "fichario"</c>, <c>id</c> opcional = a própria pessoa); a página recebe o id em <c>tela.aberta</c> (<c>{ tela: "fichario", id? }</c>) e, se abrir depois, no
/// <c>app.iniciar</c> (<c>telaId</c>). Nunca é a tela "Insígnias" de sempre (<c>MainForm.Fichario.cs</c>, os bolsos 3 x 3), que segue como está.
/// </summary>
public sealed partial class MainForm
{
    bool _ficharioNaWeb;
    string? _ficharioDeQuem;

    /// <summary>O "Editar perfil" do cartão pediu o Ateliê nesta aba (<c>nome</c>). Vale para um <c>tela.aberta</c> só: a página que recarrega ou volta ao fichário depois não reabre o Ateliê.</summary>
    string? _abaDoAteliePedida;

    /// <summary>Diz à página que o fichário está à vista: de quem é e, se foi pedido, a aba do Ateliê (uma vez).</summary>
    void EmitirFicharioAberto()
    {
        string? aba = _abaDoAteliePedida;
        _abaDoAteliePedida = null;
        _cascaWeb?.EmitirTelaAberta("fichario", _ficharioDeQuem, aba);
    }

    /// <summary>O fichário web é a tela da casca de agora (as Configurações à vista com o pedido do fichário feito).</summary>
    bool FicharioNaCasca => _ficharioNaWeb && ConfiguracoesNaCasca;

    /// <summary>O nome da tela da casca para as Configurações à vista: <c>fichario</c> quando foi pedido o fichário, senão <c>configuracoes</c>.</summary>
    string NomeDaTelaDasConfiguracoes => FicharioNaCasca ? "fichario" : "configuracoes";

    /// <summary>A casca web pode abrir o fichário agora (chave ligada, pacote embutido, sessão da casca de pé e a tela migrada); senão o chamador cai no WinForms.</summary>
    static bool CascaPodeAbrirFichario => ChaveInterfaceWeb.Ligada && PacoteWebEmbutido && CascaWeb.Sessao.PodeAbrir && TelasDaCasca.EstaMigrada("fichario");

    /// <summary>
    /// A barra pediu o fichário (<paramref name="id"/>: a pessoa; nulo = a própria). Sem a interface web (chave desligada, pacote ausente ou casca caída), abre o Perfil de sempre. Com o fichário já à vista, só avisa a página do id novo.
    /// <paramref name="atelie"/>: a aba do Ateliê em que o próprio fichário já abre (nulo = só o fichário). Qualquer pedido das Configurações depois (engrenagem, aba) zera o pedido: veja <c>ZerarPedidoDoFichario</c>.
    /// </summary>
    void AbrirFicharioNaCasca(string? id, string? atelie = null)
    {
        if (IsDisposed) return;
        if (!CascaPodeAbrirFichario) { ShowSettingsAt("Perfil"); return; }
        string? meu = _conta?.ContaId;
        bool jaNoFichario = _telaNaCasca == "fichario";
        ZerarPedidoDoFichario(); // o do fichário anterior; o pedido novo vem em seguida
        _categoriaPedidaNaWeb = null;
        _ficharioNaWeb = true;
        _ficharioDeQuem = id != null && id != meu ? id : null;
        _abaDoAteliePedida = _ficharioDeQuem == null ? atelie : null;
        ShowSettings();
        if (jaNoFichario && _telaNaCasca == "fichario" && _cascaPaginaPronta) EmitirFicharioAberto();
    }

    /// <summary>Uma assinatura barata do catálogo de insígnias que o app usa (versão, quantas, quantas com raridade = pacote carregado, hash dos pacotes e miniaturas): mudou, a página relê o fichário (catálogo novo, arte nova). Só lê o que já está na memória.</summary>
    static string AssinaturaDoCatalogoDeInsignias()
    {
        long versao = FonteDeInsignias.Atual is FonteDePacotesDeInsignias f ? f.CatalogoAtual?.Versao ?? 0 : 0;
        string arte = FonteDeInsignias.Atual is FonteDePacotesDeInsignias p ? p.ImpressaoDaArte() : ""; // o hash do pacote e da miniatura de cada um: pacote novo de um id já conhecido também muda
        var todas = FonteDeInsignias.Atual.Catalogo();
        return $"{versao}:{todas.Count}:{todas.Count(i => i.Raridade != null)}:{arte.GetHashCode()}";
    }
}
