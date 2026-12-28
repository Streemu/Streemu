using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Util;
using B = Streemu.Ui.AjusteBlocos;

namespace Streemu;

/// <summary>
/// A revelação de insígnia nova (spec 042, seção 14): o servidor diz quais insígnias a conta recebeu e a pessoa ainda não viu virar (<c>novas</c> no <c>GET /conta/insignia</c>); aqui ficam
/// o aviso discreto (um pontinho fixo no avatar do cabeçalho e no "Perfil" dos Ajustes, mais a linha "N insígnias novas" no cartão "Insígnia e cor"), a abertura da janela de revelação
/// e o aviso ao servidor de cada insígnia virada (<c>POST /conta/insignia/vista</c>). Nada abre sozinho: sem toast, sem janela, sem som, sem sino. As regras puras são do
/// <see cref="RevelacaoDeInsignias"/>; o desenho é da <see cref="JanelaDeRevelacao"/>.
/// Teste: <c>STREEMU_REVELACAO_DEMO=1</c> (só Debug ou teste) abre a revelação ao iniciar, com uma fila falsa das cinco raridades e sem falar com o servidor (docs/VARIAVEIS-DE-TESTE.md).
/// </summary>
public sealed partial class MainForm
{
    /// <summary>De quanto em quanto tempo o app relê a conta com o Perfil fechado, só para uma insígnia concedida com o app aberto virar pontinho sem esperar o próximo login.</summary>
    static readonly TimeSpan ReleituraDasCartas = TimeSpan.FromMinutes(5);

    readonly CheckBox _animacoesLeves = new ToggleSwitch { Text = "Animações leves", AutoSize = true };
    IReadOnlyList<string> _insigniasNovas = [];
    IReadOnlyList<string>? _novasDoServidor; // o que o servidor disse, antes do filtro da chave por conta: quando a chave liga ou desliga, o aviso se refaz sem nova leitura
    Control? _cartaoAnimacoes;
    bool _animacoesLevesLigada;
    bool _revelacaoAbrindo, _revelacaoDemo;
    readonly SemaphoreSlim _vistasUma = new(1, 1);

    /// <summary>
    /// O cartão "Animações" dos Ajustes > Aparência: só existe para quem a chave por conta liberou (<see cref="Insignias07"/>); desligada, a página é a de sempre.
    /// A chave pode mudar com a página aberta (a leitura da conta chega depois): <see cref="AoMudarInsignias07"/> mostra ou esconde o cartão.
    /// </summary>
    Control CartaoDeAnimacoes()
    {
        _cartaoAnimacoes = B.Cartao([B.Legenda("Animações"), .. OpcoesDeAnimacao()]);
        _cartaoAnimacoes.Visible = Insignias07.Ligado;
        return _cartaoAnimacoes;
    }

    /// <summary>A opção "Animações leves" da página Aparência dos Ajustes (spec 042, 14.7): a revelação vira na hora e a insígnia interativa fica no modo leve.</summary>
    Control[] OpcoesDeAnimacao()
    {
        _animacoesLeves.Checked = _state.AnimacoesLeves;
        if (!_animacoesLevesLigada) // a página dos Ajustes pode ser montada de novo: o evento é assinado uma vez só
        {
            _animacoesLevesLigada = true;
            _animacoesLeves.CheckedChanged += (_, _) => AplicarAnimacoesLeves(_animacoesLeves.Checked);
        }
        return [_animacoesLeves, B.Nota("A insígnia nova vira na hora, sem espera nem efeitos, e as insígnias ficam mais simples. Só o som da revelação continua. Desligado, a animação completa toca sempre, até durante uma live.")];
    }

    /// <summary>
    /// A regra única de "Animações leves": a tela WinForms (o interruptor) e a casca web (<c>config.definir</c>, MainForm.ConfigWeb.cs) chamam este método. Grava, deixa o interruptor igual ao estado e avisa
    /// a página (<c>config.mudou</c>). A guarda no começo corta o retorno do próprio <c>CheckedChanged</c> quando a mudança veio da web.
    /// </summary>
    void AplicarAnimacoesLeves(bool leves)
    {
        if (_state.AnimacoesLeves == leves && _animacoesLeves.Checked == leves) return;
        _state.AnimacoesLeves = leves;
        if (!Automated) _state.Save();
        if (_animacoesLeves.Checked != leves) _animacoesLeves.Checked = leves;
        NotificarConfigWeb();
        AvisarModulo(ModuloReacoes); // os emotes que se mexem param ou voltam na hora
        AvisarModulo(Streemu.Ui.Web.PalcoDaPonte.Modulo);
    }

    // ------------------------------------------------------------------ o aviso discreto

    /// <summary>
    /// O servidor disse (de novo) quais insígnias são novas: liga ou desliga o pontinho do avatar e do "Perfil" e a linha do cartão. Nulo = nenhuma (servidor antigo, campo ausente ou
    /// saída da conta). Id que este app não conhece não conta.
    /// </summary>
    void AplicarNovas(IReadOnlyList<string>? novas)
    {
        _novasDoServidor = novas;
        // uma fonte só (spec 054): a carta que a pessoa virou na casca web e o servidor ainda não confirmou não volta a ser nova por uma leitura da WinForms
        if (novas != null && _perfilDaCasca?.VistasPendentes is { Count: > 0 } pendentes) novas = novas.Where(n => !pendentes.Contains(n)).ToList();
        // sem a chave por conta (Insignias07) nada é novo: o pontinho, a linha do cartão e a revelação só existem para quem foi liberado. A vitrine de Debug mostra sem a chave.
        _insigniasNovas = Insignias07.Ligado || _vitrineInsignias ? RevelacaoDeInsignias.NovasConhecidas(novas) : [];
        bool tem = _insigniasNovas.Count > 0;
        _side.InsigniaNova = tem;
        _settingsPage?.SetBadge("Perfil", tem);
        Visual.Menu?.DefinirNovas(_insigniasNovas); // a linha do cartão e, no mesmo passo, a fileira de insígnias sem elas (15.1)
        AtualizarFichario(); // MainForm.Fichario.cs: o selo "Insígnias · N novas" da barra e o bolso de costas da página
        AtualizarBarraWeb(); // MainForm.BarraWeb.cs: o selo numérico do item "Insígnias" e o pontinho do avatar (só manda se mudou)
    }

    /// <summary>A chave por conta mudou (leitura da conta, troca ou saída): refaz o aviso a partir do que o servidor já disse e mostra ou esconde o cartão "Animações".</summary>
    void AoMudarInsignias07()
    {
        if (IsDisposed) return;
        AplicarNovas(_novasDoServidor);
        NotificarConfigWeb(); // a opção "Animações leves" entra e sai da página das Configurações com a chave
        AdicionarFichario(); // MainForm.Fichario.cs: o item "Insígnias" da barra entra e sai com a chave
        AtualizarSeloMumu(RecadosSalvos()); // o selo "NOVO" depende de MumuViraFichario, que muda com a chave: sem recalcular ele ficava aceso ou apagado do jeito antigo até o próximo recado
        if (_cartaoAnimacoes != null && _cartaoAnimacoes.Visible != Insignias07.Ligado)
        {
            _cartaoAnimacoes.Visible = Insignias07.Ligado;
            _settingsPage?.RelayoutPage();
        }
    }

    // ------------------------------------------------------------------ abrir e marcar como vista

    /// <summary>
    /// A linha "N insígnias novas" do Perfil. Com o fichário ligado (STREEMU_TEST_FICHARIO=1) a revelação acontece dentro dele e a janela antiga não abre: leva a pessoa ao fichário, onde ela
    /// clica na nova (spec 042, 15.4). Desligado, tudo como sempre foi.
    /// </summary>
    void AbrirRevelacao()
    {
        if (_side.InsigniasVisivel) { MostrarFichario(); return; } // MainForm.Fichario.cs
        if (CascaPodeAbrirFichario) { AbrirFicharioNaCasca(null); return; } // interface nova: a revelação é a do fichário da casca
        _ = AbrirRevelacaoAsync();
    }

    async Task AbrirRevelacaoAsync()
    {
        if (_revelacaoAbrindo || _insigniasNovas.Count == 0) return;
        _revelacaoAbrindo = true;
        try
        {
            var itens = await RevelacaoDeInsignias.MontarAsync(RevelacaoDeInsignias.Ordenar(_insigniasNovas));
            if (IsDisposed || itens.Count == 0) return;
            MostrarRevelacao(itens, demo: _vitrineInsignias);
        }
        finally { _revelacaoAbrindo = false; }
    }

    void MostrarRevelacao(IReadOnlyList<ItemDaRevelacao> itens, bool demo)
    {
        _revelacaoDemo = demo;
        // A revelação só encurta com a opção "Animações leves": live, assistindo e jogo em tela cheia não a tocam (a pessoa abre a janela quando quer; decisão de 2026-12-02).
        JanelaDeRevelacao.Mostrar(this, itens, RevelacaoDeInsignias.LeveNaRevelacao(_state.AnimacoesLeves), ids => _ = MarcarVistasAsync(ids), () => { });
    }

    /// <summary>
    /// A pessoa virou estas insígnias: avisa o servidor. Falha (sem rede, servidor sem a rota) vai só ao log e a insígnia continua nova até um aviso que dê certo; nunca vira janela de erro.
    /// Um aviso por vez (a resposta do servidor é a lista de novas de depois do anterior).
    /// </summary>
    async Task MarcarVistasAsync(IReadOnlyList<string> ids)
    {
        if (_revelacaoDemo || _conta == null)
        {
            Log.Info($"Revelação{(_revelacaoDemo ? " (demonstração)" : "")}: {ids.Count} insígnia(s) viradas ({string.Join(", ", ids)}); sem aviso ao servidor.");
            if (_vitrineInsignias) AplicarNovas(_insigniasNovas.Where(id => !ids.Contains(id)).ToList()); // na vitrine o pontinho some como se o servidor tivesse respondido
            return;
        }
        var daConta = Visual.ContaAtual;
        await _vistasUma.WaitAsync();
        try
        {
            var r = await _conta.MarcarInsigniasVistasAsync(ids);
            if (IsDisposed || daConta != Visual.ContaAtual) return;
            if (!r.Ok) { Log.Info($"Revelação: não deu para avisar o servidor ({r.Falha}); as insígnias seguem como novas."); return; }
            // a resposta traz o que ainda é novo; sem o campo (servidor antigo), tira só o que acabou de virar
            AplicarNovas(r.Novas ?? _insigniasNovas.Where(id => !ids.Contains(id)).ToList());
        }
        finally { _vistasUma.Release(); }
    }

    // ------------------------------------------------------------------ demonstração (só Debug ou teste)

    /// <summary>
    /// Vitrine <c>STREEMU_TEST_INSIGNIAS_TELA=novas</c>: o fluxo inteiro sem servidor. A conta de teste tem como novas todas as insígnias que a fonte lista (<see cref="FonteDeInsignias"/>): o pontinho
    /// no avatar e no "Perfil", a linha "N insígnias novas" no cartão "Insígnia e cor" (a lista de insígnias do cartão não mostra nenhuma delas), a revelação ao clicar e o pontinho sumindo conforme as
    /// insígnias viram, com cada insígnia entrando na lista na hora em que vira.
    /// </summary>
    void VitrineNovas()
    {
        _nick.Text = "Seu apelido de teste";
        PrepararVitrineDoMenuDeVisual(semInsigniaEmUso: true); // MainForm.Visual.cs
        AplicarNovas(CatalogoDeInsignias.InsigniasConhecidas);
    }

    /// <summary>
    /// STREEMU_REVELACAO_DEMO=1: abre a janela de revelação com cinco insígnias falsas (comum, incomum, rara, ultrarara e única), todas com a primeira insígnia da fonte que tem insígnia interativa
    /// (nome, frase e base dela) e a raridade trocada para mostrar cada efeito, sem conta nem servidor. =leve abre com as animações leves. As insígnias viradas só aparecem no log.
    /// </summary>
    void DemoDaRevelacao()
    {
        if (!Binarios.SubstituicaoLiberada) return;
        var modelo = FonteDeInsignias.Atual.Catalogo().FirstOrDefault(i => i.Raridade != null);
        if (modelo == null || CatalogoDeInsignias.Insignia(modelo.Id) is not { } dados || JsonNode.Parse(dados.ManifestoJson) is not { } manifesto) return;
        var itens = RevelacaoDeInsignias.Raridades.Select(r => new ItemDaRevelacao(modelo.Id, modelo.Nome, modelo.Frase, r, $"/{modelo.Id}/", manifesto)).ToList();
        if (Environment.GetEnvironmentVariable("STREEMU_REVELACAO_DEMO") == "leve") _state.AnimacoesLeves = true; // só nesta execução: o estado de teste não é salvo
        MostrarRevelacao(itens, demo: true);
    }
}
