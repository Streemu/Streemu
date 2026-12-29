using Streemu.Media;
using Streemu.Ui.Avatars;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>As reações de uma live (spec 041): se dá para mandar agora, mandar (a recusa sai como <see cref="RecusaDaPonte"/>), se o botão ainda é novidade nela e o aviso de que o campo abriu.</summary>
/// <param name="Emotes">O que vale nesta live (spec 061: os grupos em comum); nulo = o de agora.</param>
internal sealed record GanchoDeReacoes(Func<bool> Pode, Action<string> Mandar, Func<bool> Novidade, Action AbriuOCampo, Func<Net.ConjuntoDeEmotes>? Emotes = null);

/// <summary>
/// As mensagens sobre cada vídeo do palco. O vídeo é uma janela nativa por cima da página, então elas também são: uma por live, colada na peça, no canto de baixo à esquerda. Nascem na primeira
/// mensagem e somem quando a peça sai da vista.
/// </summary>
internal sealed partial class PalcoWeb
{
    /// <summary>Peça mais baixa que isto (miniatura) não mostra mensagem: taparia o vídeo.</summary>
    const int AlturaMinimaParaReacoes = 150;

    internal void Reagir(string id, string texto)
    {
        if (Exigir(id) is not { Viewer.IsPreview: false, Dados.Reacoes: { } r } || !r.Pode()) throw Recusa("Esta live não está aceitando reações agora.");
        r.Mandar(texto);
    }

    static bool PodeReagir(Live l) => !l.Viewer.IsPreview && l.Dados?.Reacoes?.Pode() == true;
    static bool ReagirENovo(Live l) => PodeReagir(l) && l.Dados!.Reacoes!.Novidade();

    /// <summary>O campo de escrever está na faixa solta (tela cheia, janela pequena): ela aparece, ganha o teclado e recebe o gesto que abre o campo.</summary>
    internal void Compor(string id)
    {
        if (Achar(id) is not { } live || !PodeReagir(live)) return; // chega pela fila da tela: a live pode ter acabado antes
        var faixa = id == _cheia ? _faixaCheia : id == _pequena ? _faixaPequena : null;
        if (faixa != null) { MostrarFaixa(id); faixa.Focar(); }
        Publicar(id, TipoDeGesto.Reagir, Point.Empty);
    }

    string? _emotesDe;
    int _pedidosDeEmote;

    /// <summary>O menu de emotes, acima do botão da barra (na página do palco ou na faixa solta) que o pediu.</summary>
    internal async Task<string?> EscolherEmoteAsync(string id, Rectangle botao, string? papel, CancellationToken encerrou)
    {
        if (Achar(id) is not { } live || !PodeReagir(live)) return null;
        var faixa = papel switch { "cheia" => _faixaCheia, "pequena" => _faixaPequena, _ => null };
        if (papel != null && faixa is not { IsDisposed: false, Visible: true }) return null;
        double e = _dono.PxDaPagina;
        Control pagina = faixa ?? _dono.Casca;
        var ancora = pagina.RectangleToScreen(new((int)Math.Round(botao.X * e), (int)Math.Round(botao.Y * e), (int)Math.Round(botao.Width * e), (int)Math.Round(botao.Height * e)));
        int pedido = ++_pedidosDeEmote;
        _emotesDe = id;
        bool Vale() => !_descartado && pedido == _pedidosDeEmote && !encerrou.IsCancellationRequested && Achar(id) != null && faixa is null or { IsDisposed: false, Visible: true };
        // a página que pediu morreu: o menu dela não fica na tela sem ter a quem responder
        using var fim = encerrou.Register(() => { if (_dono.Janela is { IsHandleCreated: true, IsDisposed: false } j) j.BeginInvoke(() => { if (pedido == _pedidosDeEmote) _dono.FecharEmotes(); }); });
        try { return await _dono.EscolherEmoteAsync(id, ancora, () => DevolverTecladoABarra(faixa), Vale, live.Dados?.Reacoes?.Emotes?.Invoke()); }
        finally { if (pedido == _pedidosDeEmote) _emotesDe = null; }
    }

    void DevolverTecladoABarra(FaixaDoPalco? faixa)
    {
        if (_descartado) return;
        if (faixa is { IsDisposed: false, Visible: true }) { faixa.Focar(); return; }
        if (faixa != null && faixa == _faixaPequena) { _janelaPequena?.Activate(); return; }
        _dono.Janela.Activate();
        _dono.FocarAPagina();
    }

    /// <summary>Chegou uma mensagem desta live (ou a minha saiu).</summary>
    internal void Reagiram(Viewer viewer, MensagemDeReacao m, Color cor, AvatarImage? foto)
    {
        if (_descartado || _reserva != null || !_dono.MostrarReacoes || _lives.FirstOrDefault(l => l.Viewer == viewer) is not { } live) return;
        // cada live desenha só com os emotes que valem nela (os grupos em comum): o que chegar depois, de outro grupo, segue como código (spec 061, 4.1)
        live.Reacoes ??= new JanelaDeReacoes(sobreOJogo: false, 4, () => _dono.AnimarEmotes, () => live.Dados?.Reacoes?.Emotes?.Invoke() ?? ImagensDosEmotes.Emotes);
        SeguirReacoes(live, _dono.PalcoAVista);
        live.Reacoes.Acrescentar(m, cor, foto);
        SeguirReacoes(live, _dono.PalcoAVista);
    }

    internal void MudouOMostrar()
    {
        if (!_dono.MostrarReacoes) foreach (var l in _lives) SoltarReacoes(l);
        Publicar();
    }

    static void SoltarReacoes(Live l)
    {
        l.Reacoes?.Dispose();
        l.Reacoes = null;
        l.DonoDasReacoes = null;
    }

    void SeguirReacoes(bool aVista)
    {
        foreach (var live in _lives) if (live.Reacoes != null) SeguirReacoes(live, aVista);
    }

    void SeguirReacoes(Live live, bool aVista)
    {
        if (live.Reacoes is not { IsDisposed: false } j) return;
        bool pequena = live.Id == _pequena, solta = pequena || live.Id == _cheia;
        var video = _reserva != null ? Rectangle.Empty : NaTela(live, aVista);
        if (video.Height < AlturaMinimaParaReacoes || !live.Viewer.VideoSeen) { j.Posicionar(Rectangle.Empty, LugarDasReacoes.EsquerdaBaixo, 1, 340, int.MaxValue, 4); return; }

        // segue a janela em que o vídeo está: some e minimiza com ela
        Form dona = pequena && _janelaPequena is { IsDisposed: false } janela ? janela : _dono.Janela;
        if (live.DonoDasReacoes != dona)
        {
            j.Acompanhar(dona, noTopo: pequena);
            live.DonoDasReacoes = dona;
        }
        double escala = Math.Clamp(video.Height / 1080.0, 0.75, 1.8);
        int margem = (int)Math.Round(16 * escala), largura = Math.Min((int)Math.Round(340 * escala), Math.Max(120, (int)(video.Width * 0.6)));
        int base_ = margem;
        // a faixa de controles fica embaixo e no meio: em vídeo estreito ela passaria por cima das mensagens
        double px = _dono.PxDaPagina;
        if (solta && video.Left + margem + largura > video.Left + (video.Width - 720 * px) / 2) base_ += (int)Math.Round(56 * px);
        var area = Rectangle.FromLTRB(video.Left + margem, video.Top + margem, video.Right - margem, Math.Max(video.Top + margem + 1, video.Bottom - base_));
        j.Posicionar(area, LugarDasReacoes.EsquerdaBaixo, escala, largura, (int)(video.Height * 0.6), video.Height < 360 ? 2 : 4);
        OrdenarReacoes(live, j, pequena);
    }

    /// <summary>
    /// Logo acima do vídeo dela, e não no topo de tudo: outra janela do app (um menu, uma pergunta) ou outro programa por cima do vídeo também fica por cima das mensagens. Com o player dentro da janela do
    /// app, logo acima dela. Vale também escondida: ela aparece já no lugar. A dona nunca se mexe (<see cref="PlayerWindow.DaSeguida"/>).
    /// </summary>
    void OrdenarReacoes(Live live, JanelaDeReacoes j, bool pequena)
    {
        var abaixo = Seguida(live) && live.JanelaSeguida != IntPtr.Zero ? live.JanelaSeguida : live.DonoDasReacoes!.Handle;
        // o "sempre no topo" do player da janela pequena ainda pode estar na fila: atrás de uma janela comum a nossa sairia do topo. O passo seguinte ordena
        if (pequena && !NoTopo(abaixo)) return;
        // entre ela e o vídeo só podem estar as faixas e as mensagens das outras lives: qualquer ordem entre nós serve, e ninguém fica trocando de lugar
        var acima = Native.GetWindow(abaixo, Native.GW_HWNDPREV);
        var h = acima;
        for (int voltas = 0; h != IntPtr.Zero && voltas < TetoDeJanelas; voltas++, h = Native.GetWindow(h, Native.GW_HWNDPREV))
        {
            if (h == j.Handle) return;
            if (!EhNossa(h)) break;
        }
        // atrás de uma janela "sempre no topo" a nossa viraria "sempre no topo": aí o topo das comuns é o lugar certo
        if (acima != IntPtr.Zero && NoTopo(acima) && !NoTopo(abaixo)) acima = IntPtr.Zero;
        Native.SetWindowPos(j.Handle, acima, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | PlayerWindow.DaSeguida);
    }

    bool EhNossa(IntPtr h) => _lives.Any(l => l.Reacoes is { IsDisposed: false } r && r.Handle == h)
        || _faixaCheia is { IsDisposed: false, IsHandleCreated: true } c && c.Handle == h || _faixaPequena is { IsDisposed: false, IsHandleCreated: true } p && p.Handle == h;

    /// <summary>A janela do app andou: o vídeo dentro dela vai junto, e as mensagens também (o relógio do palco só passa uma vez por segundo).</summary>
    void AoMoverAJanela(object? sender, EventArgs e)
    {
        if (!_descartado) SeguirReacoes(_dono.PalcoAVista);
    }

    /// <summary>Onde estão as mensagens de cada live agora (sandbox e testes).</summary>
    internal IReadOnlyList<(string Id, Rectangle NaTela, int Quantas, IntPtr Janela, int Pinturas, int Quadros, string[] Emotes)> SituacaoDasReacoes() =>
        _lives.Where(l => l.Reacoes is { IsDisposed: false }).Select(l => (l.Id, l.Reacoes!.AVista ? l.Reacoes.RetanguloNaTela : Rectangle.Empty, l.Reacoes.NaPilha, l.Reacoes.Handle, l.Reacoes.Pinturas, l.Reacoes.QuadrosDosEmotes, l.Reacoes.EmotesDesenhados.ToArray())).ToList();
}
