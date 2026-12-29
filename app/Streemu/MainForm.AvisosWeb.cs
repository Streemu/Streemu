using System.Text.Json.Nodes;
using Streemu.Avisos;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Fatia F da interface nova: a central de avisos do sino (atividade do grupo, silêncio, tema), as faixas do topo (atualização e diagnóstico) desenhadas na casca,
/// as caixas de mensagem desta área na página e o aviso flutuante do <see cref="Notify"/>. Com a casca fora da vista, tudo segue como sempre.
/// </summary>
public sealed partial class MainForm
{
    bool _centralAberta;
    /// <summary>A tela da casca sobre a qual a central foi aberta.</summary>
    string? _telaDaCentral;
    /// <summary>O <c>AtividadeVista</c> de antes de abrir: o que é mais novo que ele aparece marcado.</summary>
    long _marcaDaCentral;
    readonly RepetidosDeAviso _avisosRepetidos = new(TimeSpan.FromSeconds(15));

    /// <summary>
    /// As faixas do topo são desenhadas pela casca (numa tela dela) ou somem (no palco, onde o ponto de atualização da barra lateral é o sinal e a faixa cobriria a live).
    /// </summary>
    bool FaixasNaCasca => _cascaPaginaPronta && _cascaWeb is { EmPe: true } && (_cascaCobre || _stageView);

    /// <summary>Põe as faixas de sempre de acordo com o estado delas. Chamado quando o estado muda e a cada troca de tela.</summary>
    void AplicarFaixas()
    {
        bool naWeb = FaixasNaCasca || InterfaceSoWeb && _cascaCobre && !_cascaPaginaPronta; // a casca já cobre a tela e só a página está subindo: a faixa espera por ela (caída, _cascaCobre é falso e a faixa volta)
        _updateBar.Visible = _faixaDeAtualizacaoAberta && !naWeb;
        _faixaDiagnostico.Visible = _faixaDiagnosticoAberta && !naWeb;
        AjustarAlturaMinima();
    }

    // ---- a central do sino

    ModuloDaPonte ModuloDosAvisos() => AvisosDaPonte.Modulo(new FonteDosAvisos
    {
        Ler = LerAvisos,
        Silenciar = indice => { ModoSilencio.Silenciar(Silencio.Prazos[indice].Duracao); AvisarModulo(AvisosDaPonte.Nome); },
        Ligar = () => { ModoSilencio.Ligar(); AvisarModulo(AvisosDaPonte.Nome); },
        AlternarTema = () => BeginInvoke(() => { ToggleTheme(Rectangle.Empty); AvisarModulo(AvisosDaPonte.Nome); }),
        Fechar = FecharCentralDeAvisos,
        Atualizar = () => BeginInvoke(() => _ = AtualizarPelaBarraAsync()),
        FaixaOk = FecharFaixaDiagnostico,
        FaixaDesligar = DesligarPelaFaixa,
        FaixaSaibaMais = () => BeginInvoke(MostrarSobreDiagnostico),
        FaixaPolitica = () => BeginInvoke(() => Conta.AbrirNavegador(TextoDiagnostico.UrlPolitica)),
        VerEmotes = VerEmotesDoGrupo, // MainForm.EmotesDoGrupo.cs
    });

    EstadoDosAvisos LerAvisos()
    {
        bool silenciado = ModoSilencio.Ativo;
        var linhas = new List<LinhaNaCentral>();
        if (_centralAberta) linhas.AddRange(LinhasDoSino(_marcaDaCentral).Select(l => l.Linha));
        var faixaDeAtualizacao = _faixaDeAtualizacaoAberta && _update is { } u
            ? new FaixaDeAtualizacaoNaPagina(TextoDaFaixaDeAtualizacao(u), u.Notas, _updateButton.Text, !_updateButton.Enabled)
            : null;
        FaixaDeDiagnosticoNaPagina? faixaDoDiagnostico = null;
        if (_faixaDiagnosticoAberta)
        {
            var modo = Envio.ModoDosAjustes(_state);
            faixaDoDiagnostico = new(_faixaDiagnosticoTexto.Text, _faixaEhDoUso ? TextoDiagnostico.AvisoDoUso : TextoDiagnostico.Aviso(modo),
                !_faixaEhDoUso && modo == ModoEnvio.Completo, !_faixaEhDoUso);
        }
        return new(_centralAberta, _telaDaCentral, silenciado, silenciado ? "Silenciadas " + ModoSilencio.Descricao() : "Notificações ligadas",
            Silencio.Prazos.Select(p => p.Texto).ToList(), linhas, FrasesDeAtividade.Vazio, Theme.IsLight, faixaDeAtualizacao, faixaDoDiagnostico);
    }

    /// <summary>
    /// As linhas do sino, da mais nova para a mais antiga: a atividade dos grupos e, para o dono, quem adicionou emote (spec 061). A central e o menu do sino (palco e Cinema) usam a mesma
    /// lista, senão o ponto acenderia por algo que o menu não mostra.
    /// </summary>
    IReadOnlyList<(LinhaNaCentral Linha, AvisoDeEmotes? Emote)> LinhasDoSino(long marca)
    {
        var (atividades, grupos) = LinhasDeAtividade();
        var comHora = new List<(long Hora, LinhaNaCentral Linha, AvisoDeEmotes? Emote)>();
        for (int i = 0; i < atividades.Count; i++)
        {
            var a = atividades[i];
            comHora.Add((a.Hora, new(a.Texto, a.Quando, a.Tipo, grupos?[i], a.Hora > marca), null));
        }
        var agora = DateTimeOffset.Now;
        var meus = _salaUnida?.Grupos;
        comHora.AddRange(AvisosDosEmotesDoGrupo().Select(a => (a.Hora, new LinhaNaCentral(a.Texto, FrasesDeAtividade.Quando(a.Hora, agora), "emote",
            meus is { Count: > 1 } ? meus.FirstOrDefault(g => g.Id == a.Grupo).Nome : null, a.Novo, a.Grupo), (AvisoDeEmotes?)a)));
        return [.. comHora.OrderByDescending(l => l.Hora).Select(l => (l.Linha, l.Emote))];
    }

    /// <summary>
    /// O sino da barra com a interface nova: abre a central por cima da tela da casca. No palco, no Cinema ou noutra tela que a casca não cobre devolve falso (o chamador abre o menu de avisos
    /// no lugar): trocar de tela tiraria a pessoa da live ou do filme.
    /// </summary>
    bool AbrirCentralDeAvisos()
    {
        if (!AvisosDaPonte.AbreNaCasca(ChaveInterfaceWeb.Ligada && CascaWeb.Sessao.PodeAbrir && _cascaPaginaPronta && !PalcoSobreAPagina, _telaNaCasca)) return false; // com o filme por cima da página, ela ficaria atrás do vídeo: fica o menu
        if (_centralAberta && _telaDaCentral == _telaNaCasca) { FecharCentralDeAvisos(); return true; }
        HideFlyout();
        _centralAberta = true;
        _telaDaCentral = _telaNaCasca;
        _marcaDaCentral = _state.AtividadeVista;
        MarcarAtividadesVistas();
        _ultimaAtividade = "";
        AtualizarAtividades();
        AvisarModulo(AvisosDaPonte.Nome);
        return true;
    }

    void FecharCentralDeAvisos()
    {
        _centralAberta = false;
        AvisarModulo(AvisosDaPonte.Nome);
    }

    // ---- as caixas de mensagem desta área: na página com a casca à vista; fora de vista, na janela de página (interface só web) ou no MessageBox de sempre (mesmo texto, título e ícone)

    /// <param name="global">Aviso do app (atualização, binários): sobrevive à troca de tela. Falso: é da tela de onde saiu.</param>
    async Task AvisarEmCaixaAsync(string titulo, string texto, MessageBoxIcon icone, string botao = "Entendi", bool global = true)
    {
        if (!CascaAVista && !InterfaceSoWeb) { MessageBox.Show(this, texto, titulo, MessageBoxButtons.OK, icone); return; }
        await Dialogos.PerguntarAsync(new DialogoWeb(AvisosDaPonte.TextoParaAPagina(titulo), AvisosDaPonte.TextoParaAPagina(texto), [new BotaoDoDialogo("ok", botao, TipoDeBotao.Primario)]) { Global = global });
    }

    async Task<bool> PerguntarEmCaixaAsync(string titulo, string texto, string sim, string nao, MessageBoxIcon icone)
    {
        if (!CascaAVista && !InterfaceSoWeb) return MessageBox.Show(this, texto, titulo, MessageBoxButtons.YesNo, icone) == DialogResult.Yes;
        return await Dialogos.PerguntarAsync(new DialogoWeb(AvisosDaPonte.TextoParaAPagina(titulo), AvisosDaPonte.TextoParaAPagina(texto), [new BotaoDoDialogo("sim", sim, TipoDeBotao.Primario), new BotaoDoDialogo("nao", nao)]) { Global = true }) == "sim";
    }

    /// <summary>O <see cref="Notify"/> com a casca à vista vira também aviso flutuante na página (o mesmo texto repetido em 15 s sai uma vez só).</summary>
    /// <param name="repetir">Mostra mesmo que a frase tenha acabado de aparecer (resposta a um clique).</param>
    void AvisoNaCasca(string texto, bool repetir = false)
    {
        if (!CascaAVista || !(_avisosRepetidos.Deixar(texto, Environment.TickCount64) || repetir)) return;
        _cascaWeb!.EmitirEvento(DialogosDaCasca.EventoAviso, new JsonObject { ["texto"] = AvisosDaPonte.TextoParaAPagina(texto), ["tipo"] = "info" });
    }
}
