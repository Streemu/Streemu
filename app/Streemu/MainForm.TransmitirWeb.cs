using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A tela Transmitir e "Sua transmissão" na casca web (módulo <c>transmitir</c>, CONTRATO-INTERFACE 3.17). A página só desenha: captura, codec, ordem de início e tempos são os mesmos métodos da
/// tela WinForms (<see cref="ExecutarPreparacaoAsync"/>, <see cref="ToggleMyLive"/>, <see cref="EncerrarLive"/>...). O que era dos controles do <c>GoLiveView</c> (a escolha, a lista de fontes,
/// a miniatura) vive aqui e só existe enquanto a tela, ou o painel "Transmitir" do Início (janela larga, sem live própria), está à vista. Com a chave desligada nada daqui roda.
/// </summary>
public sealed partial class MainForm
{
    const string ModuloTransmitir = TransmitirDaPonte.Modulo;
    /// <summary>O id da miniatura da fonte no ar (as da lista são <c>f1</c>, <c>f2</c>...).</summary>
    const string IdDaFonteNoAr = "atual";

    RascunhoDaTransmissao? _rascunhoWeb;
    readonly FontesDaTransmissao _fontesWeb = new();
    readonly System.Windows.Forms.Timer _vigiaTransmitirWeb = new() { Interval = 1500 }; // a mesma cadência da lista do GoLiveView
    bool _listandoWeb, _fontesWebCarregadas, _perguntandoEncerrar;
    int _geracaoWeb = 1, _versaoDaFonteNoArWeb, _pedidoDeConvidadosWeb;
    byte[]? _miniaturaNoArWeb;
    /// <summary>Sobe quando a lista de fontes é invalidada (rascunho novo) e quando as miniaturas são soltas: o que foi pedido antes não volta.</summary>
    int _geracaoDasFontes, _epocaDasMiniaturas;
    /// <summary>Os convidados da live privada que caiu no meio de uma troca: o rascunho novo nasce privado (na dúvida, nunca de privada para pública).</summary>
    string[]? _convidadosDaQueCaiu;
    bool _usouTransmitirWeb;
    DateTime _ultimaMiniaturaWeb = DateTime.Now;
    readonly Dictionary<string, (int Versao, string? Imagem)> _miniaturasWeb = new(StringComparer.Ordinal);
    readonly Dictionary<string, Task<string?>> _capturandoWeb = new(StringComparer.Ordinal);

    /// <summary>Com a interface nova no comando, Transmitir é a tela da casca: nada de controle, temporizador nem janela do WinForms para ela.</summary>
    bool TransmitirNaWeb => ChaveInterfaceWeb.Ligada && PacoteWebEmbutido && TelasDaCasca.EstaMigrada(RotasDaCasca.Transmitir) && CascaWeb.Sessao.PodeAbrir;

    bool TransmitirAVista => _cascaCobre && (_telaNaCasca == RotasDaCasca.Transmitir || PainelNoInicio) && JanelaAVista;

    /// <summary>A página disse que o painel "Transmitir" está no Início (<c>transmitir.painel</c>). Só vale com o Início na casca: sair dele, recarregar ou cair o navegador desfaz.</summary>
    bool _painelDoTransmitir;
    /// <summary>A tela em que a vigia listou por último: passar do Início para Transmitir (ou o contrário) é entrar de novo, e a ordem dos cartões se refaz.</summary>
    string? _telaDaVigia;
    /// <summary>Para o teste da casca, que roda sem a janela ativa. Nulo no app.</summary>
    Func<bool>? _focoDeTeste;
    /// <summary>As janelas que o teste finge abertas (com STREEMU_TEST_UI_ONLY nada é listado de verdade). Nulo no app.</summary>
    Func<Task<List<CaptureSource>>>? _janelasDeTeste;

    bool PainelNoInicio => _painelDoTransmitir && _telaNaCasca == RotasDaCasca.Inicio;
    bool StreemuEmFoco => _focoDeTeste?.Invoke() ?? Form.ActiveForm == this;
    /// <summary>O app passa horas no Início atrás de um jogo: ali nada de listar nem fotografar janelas sem o Streemu em foco.</summary>
    bool PainelSemFoco => PainelNoInicio && !StreemuEmFoco;

    /// <summary>A tela do módulo está à vista? O Transmitir também vale dentro do Início, com o painel aberto.</summary>
    bool RotaDoModuloAVista(TelaMigrada tela, ModuloDaPonte modulo) => tela.Rota == _telaNaCasca || modulo.Nome == ModuloTransmitir && PainelNoInicio;

    /// <summary>A casca saiu do Início (ou a página se foi): o painel deixou de existir.</summary>
    void FecharPainelDoTransmitir()
    {
        _painelDoTransmitir = false;
        PararVigiaSeForaDaVista();
    }

    void PararVigiaSeForaDaVista()
    {
        if (_telaDaVigia != _telaNaCasca) _telaDaVigia = null; // saiu da tela: a volta refaz a ordem; minimizar e restaurar, não
        if (TransmitirAVista || !_vigiaTransmitirWeb.Enabled) return;
        _vigiaTransmitirWeb.Stop();
        SoltarMiniaturasWeb(); // saiu da tela: as imagens não ficam guardadas
    }

    /// <summary>A mesma regra do <c>PlacePreparationCore</c>: no ar, sem estar trocando nem preparando, a tela é o painel "Sua transmissão".</summary>
    bool MostraSuaTransmissao => _sender.Running && !_editingTransmission && !_preparationBusy;

    static bool SemCapturaDeTeste => Environment.GetEnvironmentVariable("STREEMU_TEST_UI_ONLY") == "1";

    ModuloDaPonte ModuloDoTransmitir()
    {
        _vigiaTransmitirWeb.Tick += (_, _) => VigiarTransmitirWeb();
        Disposed += (_, _) => _vigiaTransmitirWeb.Dispose();
        Deactivate += (_, _) => { if (PainelNoInicio) _refazerEscolha = true; }; // o "Começar" que chegar antes da lista nova precisa saber que a escolha é velha
        Activated += (_, _) => { if (IsHandleCreated) BeginInvoke(AoVoltarAoPainel); }; // postado: na hora do evento a janela ainda pode não ser a ativa
        _sendStatus.TextChanged += (_, _) => { if (_preparationBusy) AvisarModulo(ModuloTransmitir); }; // o andamento de "Preparando…" aparece na hora
        return new ModuloDaPonte(ModuloTransmitir, EstadoDoTransmitirWeb)
            .Acao("painel", d =>
            {
                bool aberto = d.Booleano("aberto");
                _painelDoTransmitir = aberto && _telaNaCasca == RotasDaCasca.Inicio;
                if (_painelDoTransmitir) { LigarVigiaDoTransmitir(); AvisarModulo(ModuloTransmitir); }
                else PararVigiaSeForaDaVista();
                return null;
            })
            .Acao("selecionar", d =>
            {
                string id = d.Texto("id", 16);
                var r = RascunhoAberto();
                r.Selecionada = _fontesWeb.Fonte(id) != null ? id : throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa tela ou janela fechou. Escolha outra.");
                r.FonteDaPessoa = true;
                r.EsquecerAvisoDaFonte();
                return Feito();
            })
            .AcaoAsync("miniatura", MiniaturaWebAsync)
            .Acao("qualidade", d =>
            {
                int altura = d.Inteiro("altura", 0, 1440);
                if (!Preset.PickerHeights.Contains(altura)) throw LeitorDeDados.ForaDoFormato();
                RascunhoAberto().Altura = altura;
                return Feito();
            })
            .Acao("fps", d =>
            {
                int fps = d.Inteiro("fps", 30, 120);
                if (!Preset.PickerFps.Contains(fps)) throw LeitorDeDados.ForaDoFormato();
                RascunhoAberto().Fps = fps;
                return Feito();
            })
            .Acao("som", d =>
            {
                int som = d.Inteiro("som", 0, 2);
                RascunhoAberto().Som = som;
                return Feito();
            })
            .Acao("privada", d =>
            {
                bool ligada = d.Booleano("ligada");
                var r = RascunhoAberto();
                if (r.Trocando) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "A privacidade vale para a transmissão inteira: encerre a live para mudar.");
                r.Privada = ligada;
                return Feito();
            })
            .Acao("convidado", d =>
            {
                string id = d.Texto("id", 64);
                bool marcado = d.Booleano("marcado");
                var r = RascunhoAberto();
                if (r.Trocando) throw LeitorDeDados.ForaDoFormato();
                if (marcado && _room?.Friends.Any(f => f.Id == id) != true) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa pessoa saiu da sala.");
                if (r.Marcar(id, marcado) is { } frase) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, frase);
                return Feito();
            })
            .Acao("avancado", d =>
            {
                string opcao = d.UmDe("opcao", TransmitirDaPonte.OpcaoOfertaNoJogo, TransmitirDaPonte.OpcaoFpsSegueCaptura);
                bool ligado = d.Booleano("ligado");
                if (opcao == TransmitirDaPonte.OpcaoOfertaNoJogo) MudarOfertaSobreOJogo(ligado, "transmitir"); else MudarFpsSegueCaptura(ligado, "transmitir");
                return Feito();
            })
            .Acao("comecar", d => { ComecarPelaWeb(d.UmDe("modo", TransmitirDaPonte.ModoPreparar, TransmitirDaPonte.ModoTrocar), d.TextoOpcional("fonte", 16)); return Feito(); })
            .Acao("voltar", _ => Depois(ReturnFromPreparation))
            .Acao("trocar", _ => { ExigirNoAr(); return Depois(() => OpenGoLive(true)); })
            .Acao("previa", _ => { ExigirNoAr(); return Depois(ToggleMyLive); })
            .Acao("copiarLink", d =>
            {
                var ancora = PalcoDaPonte.LerAncora(d);
                if (!PodeCopiarLinkDaLive) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, Net.LinkDaLive.SoNoArEPublica);
                return Depois(() => PedirLinkDaLive(NaTelaDaCasca(ancora), opcoes: false)); // MainForm.LinkDaLive.cs
            })
            .Acao("encerrar", _ => { ExigirNoAr(); return Depois(() => EncerrarLive("Sua transmissão")); })
            .AcaoAsync("convidar", ConvidarPelaWebAsync)
            .Acao("remover", d =>
            {
                string id = d.Texto("id", 64);
                ExigirNoAr();
                if (!Privada.Ligada || !Privada.EstaNaLista(id)) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa pessoa já não está convidada.");
                return Depois(() => RemoverConvidado(id));
            })
            .Acao("sugestao", d =>
            {
                bool aceitar = d.Booleano("aceitar");
                if (!_sugestaoFps.Visivel) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "A oferta de 30 FPS já saiu.");
                return Depois(aceitar ? AceitarSugestao30Fps : RecusarSugestao30Fps);
            });
    }

    /// <summary>A ação mudou o estado: a página recebe o novo na mesma volta.</summary>
    JsonObject? Feito() { AvisarModulo(ModuloTransmitir); return null; }

    /// <summary>Troca de tela e janela nunca de dentro do evento da página (uma ação síncrona roda nele).</summary>
    JsonObject? Depois(Action acao)
    {
        BeginInvoke(() => { if (IsDisposed) return; acao(); AvisarModulo(ModuloTransmitir); });
        return null;
    }

    void ExigirNoAr()
    {
        if (!_sender.Running) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Você não está ao vivo.");
    }

    RascunhoDaTransmissao RascunhoAberto()
    {
        if (MostraSuaTransmissao) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "A sua live já está no ar. Use Trocar fonte ou qualidade.");
        if (_preparationBusy) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Espere a preparação terminar.");
        return GarantirRascunhoWeb(_sender.Running && _editingTransmission);
    }

    /// <summary>O <c>EnsurePreparation</c> da web: os mesmos valores iniciais, e o rascunho é o mesmo enquanto não mudar entre começar e trocar.</summary>
    RascunhoDaTransmissao GarantirRascunhoWeb(bool trocando)
    {
        _usouTransmitirWeb = true;
        if (_rascunhoWeb is { } r && (_preparationBusy || r.Trocando == trocando)) return r;
        var atual = trocando ? _sender.Current : null;
        var novo = RascunhoDaTransmissao.Novo(trocando,
            atual?.Preset.IsSource == true ? 0 : atual?.Preset.Height ?? _state.GoLiveHeight,
            atual != null ? _sender.RequestedFps : _state.GoLiveFps,
            atual != null ? (int)atual.Audio : _state.GoLiveAudio);
        if (_rascunhoWeb is { CaiuNaTroca: true } caiu) novo.Falha = caiu.Falha; // só a troca que derrubou a live volta para "começar" com o motivo; outra frase de troca já passou
        if (!trocando && _convidadosDaQueCaiu is { } convidados)
        {
            novo.Privada = true;
            foreach (var id in convidados) novo.Marcar(id, true);
            _convidadosDaQueCaiu = null;
        }
        _rascunhoWeb = novo;
        InvalidarFontesWeb();
        return novo;
    }

    /// <summary>A lista guardada é velha (o "em tela cheia" de agora é outro): o rascunho novo só escolhe a fonte numa listagem pedida depois dele.</summary>
    void InvalidarFontesWeb()
    {
        _geracaoDasFontes++;
        _fontesWeb.Limpar();
        _fontesWebCarregadas = false;
        SoltarMiniaturasWeb();
    }

    void SoltarMiniaturasWeb()
    {
        _epocaDasMiniaturas++;
        _miniaturasWeb.Clear();
        _capturandoWeb.Clear();
    }

    void EscolherFonteInicialWeb(RascunhoDaTransmissao r)
    {
        var atual = r.Trocando ? _sender.Current?.Source : null;
        r.Selecionada = _fontesWeb.IdDe(r.FonteDesejada);
        if (r.Selecionada == null && !(r.FonteDesejada != null && r.DesejadaPelaPessoa)) // o que a pessoa escolheu na tela de reserva vale, mesmo que tenha fechado
            r.Selecionada = _fontesWeb.IdDe(RegrasDaFonte.Inicial(_fontesWeb.Fontes, atual, _state.GoLiveProcess));
        r.FonteDaPessoa |= r.FonteDesejada != null && r.DesejadaPelaPessoa;
        r.FonteDesejada = null;
        r.FonteEscolhida = true;
    }

    /// <summary>A casca voltou a ser a tela: o que a pessoa escolheu na tela de reserva do WinForms vira o rascunho da web, e a tela de reserva sai.</summary>
    void AdotarPreparacaoNativa()
    {
        if (_preparationBusy || _preparation is not { IsDisposed: false } nativa) return;
        var escolha = nativa.SelectedPreset;
        var r = RascunhoDaTransmissao.Novo(_preparationChanging, escolha.IsSource ? 0 : escolha.Height, escolha.Fps, nativa.AudioIndex);
        if (!r.Trocando)
        {
            r.Privada = nativa.Privada;
            foreach (var id in nativa.ConvidadosIds) r.Marcar(id, true);
        }
        r.FonteDesejada = nativa.SelectedSource;
        r.DesejadaPelaPessoa = nativa.EscolhidaPelaPessoa;
        _rascunhoWeb = r;
        InvalidarFontesWeb();
        _preparation = null;
        nativa.Dispose();
    }

    /// <summary>A live acabou (chamado antes de a privada morrer): se era privada e a pessoa estava trocando, o que vier a seguir nasce privado.</summary>
    void LembrarPrivadaDaTroca()
    {
        if (!Privada.Ligada || !_usouTransmitirWeb || !_editingTransmission || !(_preparationView || _preparationBusy)) return;
        _convidadosDaQueCaiu = Privada.Convidados.Select(c => c.Id).ToArray();
    }

    /// <summary>Do <see cref="OpenGoLive"/>: prepara o rascunho sem criar a tela WinForms; o amigo pedido (menu da foto, spec 013) já vem marcado em "Só convidados".</summary>
    void PrepararRascunhoWeb(bool changing, string? convidarId)
    {
        var r = GarantirRascunhoWeb(changing && _sender.Running);
        if (convidarId == null || r.Trocando || _room?.Friends.Any(f => f.Id == convidarId) != true) return;
        r.Privada = true;
        r.Marcar(convidarId, true);
    }

    JsonObject EstadoDoTransmitirWeb()
    {
        bool minha = MostraSuaTransmissao;
        var r = minha ? null : GarantirRascunhoWeb(_sender.Running && _editingTransmission);
        LigarVigiaDoTransmitir(); // só liga com a tela à vista; o primeiro laço já lista
        var membros = r is { Trocando: false } ? ComNomesDaTela(_room?.Friends ?? []) : [];
        if (r is { Trocando: false }) r.Marcados.IntersectWith(membros.Select(m => m.Id)); // quem saiu da sala sai da escolha, como na tela WinForms
        return TransmitirDaPonte.Montar(new EstadoDaTransmissao(
            Modo: r == null ? TransmitirDaPonte.ModoMinhaLive : r.Trocando ? TransmitirDaPonte.ModoTrocar : TransmitirDaPonte.ModoPreparar,
            Ocupado: _preparationBusy,
            Progresso: _sendStatus.Text,
            Falha: r?.Falha,
            SoAviso: r?.AvisoDaFonte == true,
            Coluna: _prepColumn,
            CarregandoFontes: !_fontesWebCarregadas,
            Fontes: _fontesWeb.ParaAPagina,
            Selecionada: r?.Selecionada,
            Geracao: _geracaoWeb,
            Altura: r?.Altura ?? 0,
            Fps: r?.Fps ?? 0,
            Som: r?.Som ?? 0,
            Privada: r is { Trocando: false } ? r.Privada : null,
            Amigos: membros.Select(m => new PessoaDaTransmissao(m.Id, m.Nick, r!.Marcados.Contains(m.Id))).ToList(),
            Avancados:
            [
                (TransmitirDaPonte.OpcaoOfertaNoJogo, _ofertaNoJogoOn.Text, "Desligado, o aviso de 30 FPS aparece só na janela do Streemu.", !_state.OfertaFpsSobreOJogoDesligada),
                (TransmitirDaPonte.OpcaoFpsSegueCaptura, TextoFpsSegueCaptura, NotaFpsSegueCaptura, !_state.FpsSegueCapturaDesligado),
            ],
            Live: r == null ? LiveParaAPagina() : null,
            SugestaoTipico: _sugestaoFps.Visivel ? _sugestaoFps.Tipico : null,
            PedidoDeConvidados: _pedidoDeConvidadosWeb));
    }

    LiveDaTransmissao LiveParaAPagina()
    {
        var fonte = _sender.Current?.Source;
        // a imagem é a miniatura que o vídeo já codificado gera (nada de PrintWindow no jogo que está no ar); a versão sobe quando ela muda
        var miniatura = _sender.LatestThumbnail;
        if (_versaoDaFonteNoArWeb == 0 || !ReferenceEquals(miniatura, _miniaturaNoArWeb))
        {
            _miniaturaNoArWeb = miniatura;
            _versaoDaFonteNoArWeb++;
        }
        var convidados = Privada.Ligada ? new ConvidadosDaLive(ListarPessoasParaConvite(), Privada.Convidados.Count + 1, Net.SalaPrivada.Limite) : null;
        return new LiveDaTransmissao(_liveGame, LiveQuality, WatchingCount, BadgeViewers().Select(v => (v.Id, v.Name, ArteParaAPagina.DoAvatar(v.Photo))).ToList(), _myLive?.Running == true, Privada.Ligada,
            fonte == null ? null : new FonteDaPagina(IdDaFonteNoAr, !fonte.IsWindow, TransmitirDaPonte.LimparTexto(_liveGame)), _versaoDaFonteNoArWeb, convidados, PodeCopiarLinkDaLive);
    }

    // ------------------------------------------------------------------ fontes e miniaturas

    /// <summary>
    /// O rascunho do painel nasce quando o app abre, antes do jogo: sem isto a escolha automática ficava na Tela 1 e a live saía com a tela inteira. Vale só para a próxima lista e só enquanto a
    /// pessoa não escolheu.
    /// </summary>
    bool _refazerEscolha;

    void AoVoltarAoPainel()
    {
        if (IsDisposed || !TransmitirAVista || !PainelNoInicio || PainelSemFoco || MostraSuaTransmissao || _preparationBusy) return;
        _refazerEscolha = true;
        ListarFontesWeb();
    }

    void LigarVigiaDoTransmitir()
    {
        if (!TransmitirAVista) return;
        bool ligou = !_vigiaTransmitirWeb.Enabled;
        if (ligou) _vigiaTransmitirWeb.Start();
        if (_telaDaVigia != _telaNaCasca) { _telaDaVigia = _telaNaCasca; _fontesWeb.RefazerOrdem(); ligou = true; }
        _refazerEscolha |= ligou;
        if ((ligou || !_fontesWebCarregadas) && !MostraSuaTransmissao && !_preparationBusy) ListarFontesWeb(); // rascunho novo: não espera o próximo laço
    }

    /// <summary>O <c>_watch</c> do GoLiveView: lista a cada 1,5 s e pede miniatura nova a cada 8 s, só com o Streemu em foco (um PrintWindow no jogo com o app atrás pode dar engasgo).</summary>
    void VigiarTransmitirWeb()
    {
        if (IsDisposed) return;
        if (!TransmitirAVista) { PararVigiaSeForaDaVista(); return; }
        // quem assiste, a prévia, os convidados e a sala mudam sem avisar a tela: o aviso só monta o estado à vista e só manda o que mudou
        if (_preparationBusy || MostraSuaTransmissao) { AvisarModulo(ModuloTransmitir); return; }
        if (PainelSemFoco) return;
        ListarFontesWeb();
        if (!_fontesWebCarregadas || !StreemuEmFoco || DateTime.Now - _ultimaMiniaturaWeb < TimeSpan.FromSeconds(8)) return;
        _ultimaMiniaturaWeb = DateTime.Now;
        _geracaoWeb++; // a página pede de novo só as que estão à vista
        AvisarModulo(ModuloTransmitir);
    }

    string? NomeDaFonteWeb(string? id) => id == null ? null : _fontesWeb.ParaAPagina.FirstOrDefault(f => f.Id == id)?.Nome;

    async void ListarFontesWeb() => await ListarFontesAsync();

    async Task ListarFontesAsync()
    {
        if (_listandoWeb || PainelSemFoco && !_conferindoAFonte) return; // quem clicou em Começar e já voltou ao jogo ainda espera a conferência
        _listandoWeb = true;
        int geracao = _geracaoDasFontes;
        try
        {
            var novas = SemCapturaDeTeste ? (_janelasDeTeste == null ? [] : await _janelasDeTeste()).Select(f => (f, f.Label)).ToList() : await Task.Run(() =>
            {
                var fontes = Sources.List();
                return fontes.Select(f => (f, RegrasDaFonte.Legenda(f, fontes))).ToList();
            });
            if (IsDisposed || geracao != _geracaoDasFontes) return; // pedida antes da invalidação: não vale
            string? nomeDaMarcada = NomeDaFonteWeb(_rascunhoWeb?.Selecionada); // antes da lista nova: se ela fechou, o aviso diz qual era
            bool eraJanela = _rascunhoWeb?.Selecionada is { } marcadaAntes && _fontesWeb.Fonte(marcadaAntes) is { IsWindow: true }; // o monitor que o Windows recria muda de id sem ter fechado
            bool mudou = _fontesWeb.Sincronizar(novas) || !_fontesWebCarregadas;
            _fontesWebCarregadas = true;
            if (_rascunhoWeb is { } r)
            {
                bool pode = !_preparationBusy || _conferindoAFonte; // a live já começando fica com a fonte dela
                bool fechou = r.Selecionada != null && _fontesWeb.Fonte(r.Selecionada) == null; // sem isto o jogo que fecha com o Streemu à frente deixava tudo desmarcado e o botão apagado
                bool esperando = r.EsperandoJanelaAte > DateTime.Now;
                bool refazer = (_refazerEscolha || fechou || esperando) && pode && r is { FonteDaPessoa: false, Trocando: false };
                if (pode && (!PainelSemFoco || _conferindoAFonte)) _refazerEscolha = false;
                if (!r.FonteEscolhida || refazer)
                {
                    var antes = r.Selecionada;
                    EscolherFonteInicialWeb(r);
                    if (fechou && eraJanela) r.EsperandoJanelaAte = DateTime.Now.AddMinutes(1);
                    if (r.Selecionada is { } marcada && _fontesWeb.Fonte(marcada) is { IsWindow: true }) r.EsperandoJanelaAte = null;
                    if (antes != r.Selecionada)
                    {
                        mudou = true;
                        r.EsquecerAvisoDaFonte();
                        // sem o aviso a pessoa podia mostrar a tela inteira achando que ainda era o jogo
                        if ((fechou && eraJanela || esperando) && NomeDaFonteWeb(r.Selecionada) is { } nova)
                        {
                            r.Falha = (fechou && eraJanela ? $"{nomeDaMarcada ?? "A janela"} fechou. " : "") + $"Agora está marcado: {nova}. Confira antes de começar.";
                            r.AvisoDaFonte = true;
                        }
                    }
                }
                else if (fechou) { r.Selecionada = null; r.EsquecerAvisoDaFonte(); } // o que a pessoa escolheu fechou: ela escolhe outro
            }
            if (mudou) AvisarModulo(ModuloTransmitir);
        }
        catch (Exception e) { Log.Info($"[transmitir] não consegui atualizar a lista de janelas: {e.Message}"); }
        finally
        {
            _listandoWeb = false;
            if (geracao != _geracaoDasFontes && !IsDisposed && TransmitirAVista) BeginInvoke(ListarFontesWeb);
        }
    }

    async Task<JsonObject?> MiniaturaWebAsync(LeitorDeDados d, CancellationToken cancelar)
    {
        string id = d.Texto("id", 16);
        int versao = d.Inteiro("versao", 0, int.MaxValue);
        if (id == IdDaFonteNoAr)
        {
            ExigirNoAr();
            var jpeg = _sender.LatestThumbnail; // sem ela a página fica com o ícone: o jogo no ar não é fotografado
            return new JsonObject { ["id"] = id, ["versao"] = versao, ["imagem"] = jpeg == null ? null : "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) };
        }
        var fonte = _fontesWeb.Fonte(id) ?? throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa tela ou janela fechou.");
        if ((!_miniaturasWeb.TryGetValue(id, out var guardada) || guardada.Versao < versao) && !PainelSemFoco) // no Início sem foco fica a imagem que havia; a próxima versão pede de novo
        {
            if (!_capturandoWeb.TryGetValue(id, out var captura) || captura.IsCompleted)
            {
                var nova = _capturandoWeb[id] = captura = CapturarParaAPaginaAsync(fonte);
                // a tarefa sai da lista quando acaba, mesmo que quem pediu tenha desistido
                _ = nova.ContinueWith(_ => Ui(() => { if (_capturandoWeb.TryGetValue(id, out var atual) && atual == nova) _capturandoWeb.Remove(id); }), TaskScheduler.Default);
            }
            int epoca = _epocaDasMiniaturas;
            guardada = (versao, await captura.WaitAsync(cancelar));
            if (epoca == _epocaDasMiniaturas && TransmitirAVista) _miniaturasWeb[id] = guardada;
        }
        return new JsonObject { ["id"] = id, ["versao"] = guardada.Versao, ["imagem"] = guardada.Imagem };
    }

    async Task<string?> CapturarParaAPaginaAsync(CaptureSource fonte)
    {
        if (SemCapturaDeTeste) return null;
        await MiniaturaDaFonte.Portao.WaitAsync();
        try
        {
            if (IsDisposed || PainelSemFoco || !TransmitirAVista) return null; // a pessoa voltou ao jogo enquanto o pedido esperava a vez
            return await Task.Run(() =>
            {
                using var imagem = MiniaturaDaFonte.Gerar(fonte, UiMetrics.SourceWidth, UiMetrics.SourceHeight);
                return imagem == null ? null : DataJpeg(imagem);
            });
        }
        catch (Exception e) { Log.Info("[transmitir] miniatura indisponível: " + e.Message); return null; }
        finally { MiniaturaDaFonte.Portao.Release(); }
    }

    static string DataJpeg(Bitmap imagem)
    {
        using var memoria = new MemoryStream();
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var opcoes = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L) } };
        imagem.Save(memoria, codec, opcoes);
        return "data:image/jpeg;base64," + Convert.ToBase64String(memoria.ToArray());
    }

    // ------------------------------------------------------------------ começar, convidar, encerrar

    /// <summary>"Começar a transmitir" e "Aplicar alteração": marca ocupado na hora (a página responde no mesmo quadro) e roda fora do evento dela.</summary>
    void ComecarPelaWeb(string modoNaPagina, string? fonteNaPagina)
    {
        // a live pode ter caído entre o desenho do botão e o clique: "Aplicar alteração" nunca começa outra live
        if (!MostraSuaTransmissao && !_preparationBusy && modoNaPagina != (_sender.Running && _editingTransmission ? TransmitirDaPonte.ModoTrocar : TransmitirDaPonte.ModoPreparar))
        {
            AvisarModulo(ModuloTransmitir);
            throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, modoNaPagina == TransmitirDaPonte.ModoTrocar
                ? "A sua live parou antes da alteração. Confira as opções e toque em Começar a transmitir."
                : "A tela mudou. Confira as opções e toque de novo.");
        }
        var r = RascunhoAberto();
        if (r.Selecionada == null || _fontesWeb.Fonte(r.Selecionada) is not { } fonte) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Escolha o que transmitir.");
        // do painel do Início não há tela de preparação de onde voltar: o "antes" guardado é de outra visita e levaria a pessoa para lá (o mesmo cuidado do SubmitPreparationAsync)
        bool doInicio = !_preparationView && PainelNoInicio;
        if (!_preparationView) { _beforePreparation = SideView.Home; _editingTransmission = false; } // um "Trocar" abandonado não vale para a live nova
        _preparationBusy = _conferindoAFonte = true;
        r.Falha = null; r.AvisoDaFonte = false;
        AvisarModulo(ModuloTransmitir);
        BeginInvoke(() => _ = ComecarPelaWebAsync(r, fonte, fonteNaPagina, doInicio));
    }

    /// <summary>O "Começar" está esperando a lista nova: ocupado, mas a escolha automática ainda pode se refazer.</summary>
    bool _conferindoAFonte;

    /// <summary>
    /// O clique em "Começar" que traz o Streemu de volta corre junto com a lista nova, em qualquer ordem. A página diz qual fonte estava à vista no aperto do botão: se a escolha automática já é
    /// outra (o jogo abriu), avisa em vez de começar com o que a pessoa não viu. A escolha feita por ela não passa por aqui.
    /// </summary>
    async Task<string?> FonteMudouSozinhaAsync(RascunhoDaTransmissao r, string? vista)
    {
        if (r.FonteDaPessoa || r.Trocando || vista == null) return null;
        for (int i = 0; _listandoWeb && i < 60; i++) await Task.Delay(50); // a lista pedida ao voltar o foco pode estar a caminho
        if (_refazerEscolha) await ListarFontesAsync();
        if (_refazerEscolha && PainelNoInicio) { r.AvisoDaFonte = true; return "Não consegui conferir o que está aberto agora. Clique de novo ou escolha na lista."; }
        if (r.Selecionada == vista) return null;
        r.AvisoDaFonte = true;
        return NomeDaFonteWeb(r.Selecionada) is { } nome
            ? $"A escolha mudou para {nome}. Confira e clique de novo."
            : "O que estava escolhido fechou. Escolha outra tela ou janela.";
    }

    async Task ComecarPelaWebAsync(RascunhoDaTransmissao r, CaptureSource fonte, string? fonteNaPagina, bool doInicio)
    {
        bool deuCerto = false;
        try
        {
            string? aviso;
            try { aviso = await FonteMudouSozinhaAsync(r, fonteNaPagina); }
            finally { _conferindoAFonte = false; }
            if (r.Selecionada != null && _fontesWeb.Fonte(r.Selecionada) is { } deAgora) fonte = deAgora;
            if (ContaBloqueia()) { }
            else if (aviso != null) r.Falha = aviso;
            else if (r.Trocando && !_sender.Running) r.Falha = "A transmissão parou durante a troca. Confira a fonte escolhida e tente começar novamente."; // nunca vira uma live nova sozinha
            else
            {
                r.AvisoDaFonte = false; // o que vier agora é falha de verdade
                r.Falha = await ExecutarPreparacaoAsync(fonte, Preset.Pick(r.Altura, r.Fps), r.Som, r.Trocando,
                    () => (r.Privada, r.Marcados.Where(id => _room?.Find(id) != null).ToList()));
                deuCerto = r.Falha == null;
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception e) { r.Falha = FalhaAoPreparar(e); }
        finally { _preparationBusy = false; }
        r.CaiuNaTroca = r.Trocando && !deuCerto && !_sender.Running;
        if (IsDisposed) return;
        // a casca caiu no meio: há uma tela de reserva montada, ocupada (MainForm.Transmitir.cs)
        var nativa = _preparation is { IsDisposed: false } n ? n : null;
        nativa?.SetBusy(false);
        nativa?.SetFailure(r.Falha);
        if (deuCerto)
        {
            if (doInicio && !_preparationView) ApplyView(); // começou pelo Início: fica onde a pessoa está
            else ReturnFromPreparation();
            _rascunhoWeb = null; // uma live nova sempre começa pública
            _preparation?.Dispose(); _preparation = null;
        }
        else if (nativa != null && !r.CaiuNaTroca) _rascunhoWeb = null; // quem manda na escolha agora é a tela de reserva
        PlacePreparation();
        AvisarModulo(ModuloTransmitir);
    }

    async Task<JsonObject?> ConvidarPelaWebAsync(LeitorDeDados d, CancellationToken cancelar)
    {
        string id = d.Texto("id", 64);
        ExigirNoAr();
        if (!Privada.Ligada) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Esta live é aberta ao grupo: não há convite.");
        var pessoa = ListarPessoasParaConvite().FirstOrDefault(p => p.Id == id)
            ?? throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa pessoa saiu da sala.");
        if (await ConvidarAsync(id, pessoa.Apelido).WaitAsync(cancelar) is { } motivo) throw new RecusaDaPonte(Ponte.Motivo.Falhou, motivo);
        return Feito();
    }

    /// <summary>"Convidados" de qualquer origem: com a interface nova a lista mora em "Sua transmissão", sem a janela <see cref="ConvidadosForm"/>.</summary>
    /// <returns>Falso quando, mesmo depois de abrir a tela, não é a casca que está à vista (queda, sem WebView2): quem chamou abre a janela de sempre.</returns>
    bool AbrirConvidadosNaWeb()
    {
        if (!Visible && IsHandleCreated) ShowMain();
        OpenTransmission();
        if (!_cascaCobre || _telaNaCasca != RotasDaCasca.Transmitir) return false;
        _convidadosForm?.Close();
        _pedidoDeConvidadosWeb++;
        AvisarModulo(ModuloTransmitir);
        return true;
    }

    /// <summary>
    /// A confirmação de encerrar na interface nova, de qualquer origem (barra, bandeja, página). É do app, não da tela (<c>Global</c>), e não troca de tela (tiraria a pessoa da live ou do filme): com a casca
    /// à vista a pergunta é nela; com a interface só web e a casca fora de vista, na janela de página (MainForm.MenusWeb.cs). Depois da resposta confere de novo: a live pode ter acabado ou ser outra.
    /// </summary>
    async Task PerguntarEEncerrarAsync(string origem, string pergunta)
    {
        if (_perguntandoEncerrar) return;
        _perguntandoEncerrar = true;
        try
        {
            long live = _liveSinceMs;
            if (IsHandleCreated && (!Visible || WindowState == FormWindowState.Minimized)) ShowMain();
            string? escolha = await Dialogos.PerguntarAsync(new DialogoWeb(UiBrand.Name, pergunta,
                [new("encerrar", "Encerrar", TipoDeBotao.Perigo), new("cancelar", "Cancelar")], "encerrar") { Global = true });
            if (escolha == "encerrar" && !IsDisposed && _sender.Running && _liveSinceMs == live) PararMinhaLive(origem);
        }
        catch (Exception e) { Log.Info($"Interface web: não deu para perguntar se encerra a live ({e.GetType().Name})."); }
        finally { _perguntandoEncerrar = false; }
    }

    /// <summary>
    /// "Transmitir" com o palco de lives aberto e janela larga: a casca vira a coluna à direita (a mesma medida da preparação WinForms) e os vídeos ficam com o resto
    /// (<see cref="VideoArea"/>). Fora disso ela volta a ocupar a área toda, no lugar de sempre no encaixe.
    /// </summary>
    void PlaceCascaAsColumnOrPage()
    {
        if (!_cascaNoLugar) return;
        if (_preparationView && _prepColumn && _cascaCobre && _telaNaCasca == RotasDaCasca.Transmitir)
        {
            _cascaHost.Dock = DockStyle.None;
            int topo = FaixasDoTopo.Where(f => f.Parent == this && f.Visible).Sum(f => f.Height), largura = PrepColumnWidth;
            _cascaHost.Bounds = new Rectangle(ClientSize.Width - largura, topo, largura, Math.Max(0, ClientSize.Height - topo));
            _cascaHost.BringToFront();
        }
        else if (_cascaHost.Dock != DockStyle.Fill)
        {
            _cascaHost.Dock = DockStyle.Fill;
            Controls.SetChildIndex(_cascaHost, Math.Max(0, Controls.GetChildIndex(_side) - 1));
        }
    }
}
