using Streemu.Net;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O cartão "outras versões" do Início da casca (spec 063, 4). A regra é a <see cref="OutrasVersoes"/>; aqui ficam a conta, o estado salvo e o que segura o
/// cartão no app: dicas de uso desligadas, live, assistindo, filme ou outro convite ou faixa na tela.
/// </summary>
public sealed partial class MainForm
{
    OutrasVersoes? _outrasVersoes;
    /// <summary>A página já perguntou: só depois disso o app consulta o servidor.</summary>
    bool _outrasPedidas;
    /// <summary>O "mostrou" que chegou com a janela escondida sai quando ela voltar.</summary>
    bool _outrasVistaAdiada;
    bool _outrasSeguras;

    OutrasVersoes RegraDasOutrasVersoes => _outrasVersoes ??= new(
        new GuardaDasOutrasVersoes(_state),
        conta => _conta?.OutrasVersoesAsync(conta) ?? Task.FromResult<IReadOnlyList<string>?>(null),
        (conta, acao) => _conta?.ResponderOutrasVersoesAsync(conta, acao) ?? Task.FromResult(false),
        () => AvisarModulo(OutrasVersoesDaPonte.Nome));

    string? ContaDoCartao => _conta is { TemConta: true } c ? c.ContaId : null;

    bool SegurarOCartao => !_state.DicasDeUso || !Idle || MinhaLiveNoAr || _filmeSessaoSid != null
        // um chamado de cada vez: a pesquisa, o convite da interface, a faixa do diagnóstico ou a de atualização
        || _convitePesquisa != null || _pesquisaNaCasca || _conviteInterface != null || _faixaDiagnosticoAberta || _faixaDeAtualizacaoAberta;

    ModuloDaPonte ModuloDasOutrasVersoes() => OutrasVersoesDaPonte.Modulo(new FonteDasOutrasVersoes
    {
        Faltam = () => SegurarOCartao ? [] : RegraDasOutrasVersoes.Faltam(ContaDoCartao),
        Conferir = () => { _outrasPedidas = true; ConferirOutrasVersoes(); },
        Mostrou = () =>
        {
            if (!JanelaAVista) { _outrasVistaAdiada = true; return; }
            if (!SegurarOCartao) _ = RegraDasOutrasVersoes.MostrouAsync(ContaDoCartao);
        },
        Responder = acao => _ = RegraDasOutrasVersoes.ResponderAsync(ContaDoCartao, acao),
    });

    /// <summary>Com a Início à vista e as dicas ligadas; a regra só vai ao servidor uma vez por abertura e conta, sem atrasar a tela.</summary>
    void ConferirOutrasVersoes()
    {
        if (_outrasPedidas && InicioDaCascaAVista && _state.DicasDeUso) _ = RegraDasOutrasVersoes.ConferirAsync(ContaDoCartao);
    }

    /// <summary>Do tique de 1 s (<c>KeepLiveCards</c>): voltar depois de 30 min escondido ou virar o dia reabre, e o que segura o cartão pode ter mudado.</summary>
    void TiqueDasOutrasVersoes()
    {
        if (!_outrasPedidas) return;
        RegraDasOutrasVersoes.Tique(JanelaAVista);
        ConferirOutrasVersoes();
        if (_outrasVistaAdiada && JanelaAVista)
        {
            _outrasVistaAdiada = false;
            if (!SegurarOCartao) _ = RegraDasOutrasVersoes.MostrouAsync(ContaDoCartao);
        }
        bool seguras = SegurarOCartao;
        if (seguras != _outrasSeguras) { _outrasSeguras = seguras; AvisarModulo(OutrasVersoesDaPonte.Nome); }
    }

    /// <summary>A resposta pendente e o dia do último "mostrou" no estado salvo, cifrados com o resto da identidade (as chaves levam o id da conta).</summary>
    sealed class GuardaDasOutrasVersoes(AppState estado) : IGuardaDasOutrasVersoes
    {
        public string? Ler(string chave) => estado.OutrasVersoesPorConta.GetValueOrDefault(chave);
        public void Gravar(string chave, string? valor)
        {
            if (valor == null) estado.OutrasVersoesPorConta.Remove(chave);
            else estado.OutrasVersoesPorConta[chave] = valor;
            estado.Save();
        }
    }
}
