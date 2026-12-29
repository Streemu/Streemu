using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Ui.Avatars;
using Streemu.Util;

namespace Streemu.Ui.ReacoesNaTela;

/// <summary>Na ordem gravada no estado e na lista da página (<c>reacoesCanto</c>).</summary>
public enum LugarDasReacoes { EsquerdaCima, EsquerdaMeio, EsquerdaBaixo, DireitaCima, DireitaMeio, DireitaBaixo }

/// <summary>
/// As mensagens da live por cima do jogo (host) ou do vídeo (quem assiste). O que ela garante a quem joga (spec 041, seção 3): nunca é ativada nem recebe clique ou tecla, fica fora da captura
/// (<c>WDA_EXCLUDEFROMCAPTURE</c>), tem o tamanho das mensagens e não o da tela, e sem mensagem não está na tela nem gasta relógio. Janela em camadas desenhada na CPU: nada de GPU por cima do
/// jogo. Os emotes que se mexem (spec 060) só animam sobre o vídeo: sobre o jogo, cada quadro a mais seria uma composição a mais, e o efeito no FPS não foi medido. Thread da tela.
/// </summary>
internal sealed class JanelaDeReacoes : Form
{
    const int QuadroMs = 33, SubirMs = 250, VerTelaCheiaMs = 1000, MinimizadaMs = 500;
    const int WsExNoActivate = 0x08000000, WsExToolWindow = 0x80, WsExTransparent = 0x20, WsExLayered = 0x80000, WsExTopMost = 0x8;
    const int WmShowWindow = 0x18, WmMouseActivate = 0x21, WmNcHitTest = 0x84, WmDpiChanged = 0x2E0;
    const int DonaVoltando = 3; // SW_PARENTOPENING
    const uint SemMexerNaDona = 0x200, Aparecer = 0x40, Sumir = 0x80; // SWP_NOOWNERZORDER, SWP_SHOWWINDOW, SWP_HIDEWINDOW

    sealed record Desenho(Bitmap Imagem, int Vezes, List<EmoteNoLugar> Emotes, Dictionary<string, Net.Emote> Usados, int Versao, List<string> ComImagem);

    readonly bool _sobreOJogo;
    readonly PilhaDeReacoes _pilha;
    readonly Dictionary<PilhaDeReacoes.Item, Desenho> _desenhos = [];
    readonly Dictionary<PilhaDeReacoes.Item, (Color Cor, AvatarImage? Foto)> _quem = [];
    readonly System.Windows.Forms.Timer _relogio = new(), _topo = new() { Interval = SubirMs };
    TelaDeMemoria? _tela;
    Rectangle _area;
    LugarDasReacoes _lugar = LugarDasReacoes.EsquerdaBaixo;
    double _escala = 1;
    int _largura = 340, _alturaMaxima = int.MaxValue;
    bool _foraDaCaptura, _exclusiva, _mostrada, _falhouAoDesenhar;
    long _conferiuExclusiva = long.MinValue / 2;
    /// <summary>Em quantos ms o próximo quadro de um emote; nulo = nada se mexe.</summary>
    int? _proximoQuadro;

    readonly Func<bool>? _podeAnimar;
    readonly Func<Net.IResolvedorDeEmotes> _emotes;
    /// <summary>Os cartões que estão inteiros na <see cref="_tela"/> e onde; nulo se algum entrava ou saía.</summary>
    List<(Desenho Desenho, Point Canto)>? _naTela;
    /// <summary>Só o sandbox de dev: os emotes que saíram como imagem (e não como código) nos cartões.</summary>
    internal IEnumerable<string> EmotesDesenhados => _desenhos.Values.SelectMany(d => d.ComImagem).Distinct().Order();
    /// <summary>Quantas vezes já desenhou (para a prova de que o emote anima sobre o vídeo e não sobre o jogo).</summary>
    internal int Pinturas { get; private set; }
    /// <summary>Em quantos desenhos algum emote mudou de quadro de verdade, com a tira pronta: redesenhar o parado não conta.</summary>
    internal int QuadrosDosEmotes { get; private set; }
    int _quadros, _quadrosAntes;
    bool _comTira;

    /// <summary>As que chegaram com o jogo em tela cheia exclusiva, onde nada aparece por cima.</summary>
    public int Perdidas { get; private set; }
    /// <summary>O jogo saiu da tela cheia exclusiva: quantas mensagens ele escondeu.</summary>
    public event Action<int>? VoltouDaTelaCheia;
    /// <summary>Entrou ou saiu da tela cheia exclusiva.</summary>
    public event Action? MudouOMotivo;

    /// <param name="sobreOJogo">A do host: sempre no topo, e só aparece se o Windows a deixar fora da captura (senão sairia na live).</param>
    /// <param name="maximo">Quantas mensagens cabem ao mesmo tempo.</param>
    /// <param name="podeAnimar">Se os emotes podem se mexer agora (a preferência da pessoa); só vale sobre o vídeo.</param>
    /// <param name="emotes">Quem resolve os códigos nesta live; nulo = o de agora.</param>
    public JanelaDeReacoes(bool sobreOJogo, int maximo, Func<bool>? podeAnimar = null, Func<Net.IResolvedorDeEmotes>? emotes = null)
    {
        _podeAnimar = podeAnimar;
        _emotes = emotes ?? (() => ImagensDosEmotes.Emotes);
        _sobreOJogo = sobreOJogo;
        _pilha = new PilhaDeReacoes(maximo, _emotes);
        ImagensDosEmotes.Mudaram += AoMudaremOsEmotes;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = $"{UiBrand.Name}: reações";
        _ = Handle; // a marca de "fora da captura" entra antes de a janela aparecer
        _relogio.Tick += (_, _) => Quadro();
        _topo.Tick += (_, _) => Subir();
    }

    // chegou a imagem que faltava (ou o catálogo mudou): quem está à vista é redesenhado agora
    void AoMudaremOsEmotes()
    {
        if (!IsDisposed && _pilha.Itens.Count > 0) Quadro();
    }

    /// <summary>Por que as mensagens não aparecem sobre o jogo agora; nulo = aparecem.</summary>
    public string? Motivo => _sobreOJogo && !_foraDaCaptura ? "Este Windows não deixa esconder as mensagens da transmissão, então elas ficam só aqui."
        : _sobreOJogo && _exclusiva ? "Seu jogo está em tela cheia exclusiva: nada aparece por cima dele. Use \"janela sem bordas\" para ver as mensagens no jogo." : null;

    public int NaPilha => _pilha.Itens.Count;
    /// <summary>Está na tela. O <c>Visible</c> do WinForms não serve: quem mostra e esconde é o <see cref="PorAVista"/>.</summary>
    public bool AVista => _mostrada && !IsDisposed && Native.IsWindowVisible(Handle);
    /// <summary>Há relógio correndo (para a prova de que parada ela não gasta nada).</summary>
    internal bool Trabalhando => _relogio.Enabled || _topo.Enabled;

    protected override bool ShowWithoutActivation => true;

    /// <summary>"Sempre no topo" pelo estilo, e nunca pelo <c>TopMost</c>: com ele o WinForms dá o teclado à janela ao mostrá-la, e o campo em que a pessoa escreve o perderia.</summary>
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WsExNoActivate | WsExToolWindow | WsExTransparent | WsExLayered; if (_sobreOJogo) cp.ExStyle |= WsExTopMost; return cp; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // o mesmo gancho do selo: só em teste, sem a marca, para a foto da tela mostrar a janela
        _foraDaCaptura = Environment.GetEnvironmentVariable("STREEMU_TEST_SELO") == "visivel" || SetWindowDisplayAffinity(Handle, 0x11);
        if (!_foraDaCaptura) Log.Info($"[reações] este Windows não deixou marcar a janela como fora da captura (erro {Marshal.GetLastWin32Error()}){(_sobreOJogo ? "; ela não será mostrada sobre o jogo" : "")}.");
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmShowWindow when m.LParam == DonaVoltando && !_mostrada: return; // a dona voltou de minimizada, mas as mensagens já saíram
            case WmMouseActivate: m.Result = 3; return; // MA_NOACTIVATE
            case WmNcHitTest: m.Result = -1; return; // HTTRANSPARENT
            case WmDpiChanged: return; // o tamanho é nosso, em px da tela: o ajuste automático tiraria a janela do lugar
        }
        base.WndProc(ref m);
    }

    /// <summary>
    /// Onde pode desenhar (px de tela; vazio = em lugar nenhum agora) e com que tamanho. Barato de repetir: só redesenha se algo mudou. Mensagem que já está à vista muda de tamanho junto.
    /// </summary>
    public void Posicionar(Rectangle area, LugarDasReacoes lugar, double escala, int largura, int alturaMaxima, int maximo)
    {
        if (IsDisposed) return;
        bool outroDesenho = Math.Abs(escala - _escala) > 0.02 || largura != _largura;
        if (!outroDesenho && area == _area && lugar == _lugar && alturaMaxima == _alturaMaxima && maximo == _pilha.Maximo) return;
        if (outroDesenho) { _escala = escala; _largura = largura; SoltarDesenhos(); }
        (_area, _lugar, _alturaMaxima, _pilha.Maximo) = (area, lugar, alturaMaxima, maximo);
        if (_pilha.Itens.Count > 0) Quadro();
    }

    public void Acrescentar(MensagemDeReacao m, Color corDoNome, AvatarImage? foto)
    {
        if (IsDisposed || _sobreOJogo && !_foraDaCaptura) return;
        ConferirTelaCheia(jaJa: true);
        if (_exclusiva)
        {
            // reposicionar janela sobre jogo em tela cheia exclusiva pode atrapalhá-lo, e nada apareceria: só conta
            Perdidas++;
            _relogio.Interval = VerTelaCheiaMs;
            _relogio.Start();
            return;
        }
        _pilha.Acrescentar(m, Environment.TickCount64);
        foreach (var i in _pilha.Itens) if (i.Mensagem == m) _quem.TryAdd(i, (corDoNome, foto));
        Quadro();
    }

    public void Limpar()
    {
        if (IsDisposed) return;
        _pilha.Limpar();
        Perdidas = 0;
        Quadro();
    }

    /// <summary>Olha agora se o jogo está em tela cheia exclusiva, para o <see cref="Motivo"/> valer neste instante.</summary>
    public void ConferirMotivo() { if (!IsDisposed) ConferirTelaCheia(jaJa: true); }

    void ConferirTelaCheia(bool jaJa = false)
    {
        if (!_sobreOJogo) return;
        long agora = Environment.TickCount64;
        if (!jaJa && agora - _conferiuExclusiva < VerTelaCheiaMs) return;
        _conferiuExclusiva = agora;
        bool exclusiva = SHQueryUserNotificationState(out int estado) == 0 && estado == 3;
        if (exclusiva == _exclusiva) return;
        _exclusiva = exclusiva;
        if (exclusiva) _pilha.Limpar();
        MudouOMotivo?.Invoke();
        if (exclusiva || Perdidas == 0) return;
        int quantas = Perdidas;
        Perdidas = 0;
        VoltouDaTelaCheia?.Invoke(quantas);
    }

    void Quadro()
    {
        if (IsDisposed) return;
        ConferirTelaCheia();
        int? espera = _pilha.Avancar(Environment.TickCount64);
        foreach (var velho in _quem.Keys.Except(_pilha.Itens).ToList())
        {
            _quem.Remove(velho);
            if (_desenhos.Remove(velho, out var d)) d.Imagem.Dispose();
        }
        if (espera == null || _area.IsEmpty || _exclusiva)
        {
            Esconder();
            // fora de vista o tempo das mensagens continua a correr, mas sem quadros de animação
            // na tela cheia exclusiva continua olhando, mesmo sem mensagem perdida: o motivo está escrito em "Sua transmissão" e precisa sair de lá
            int? olhar = _exclusiva ? VerTelaCheiaMs : espera is { } e ? Math.Max(200, e) : null;
            if (olhar is { } o) { _relogio.Interval = o; _relogio.Start(); } else _relogio.Stop();
            return;
        }
        try { Pintar(); }
        catch (Exception e)
        {
            // sem memória ou GDI: a mensagem fica na conversa. Deixar o relógio correndo repetiria o erro a cada quadro
            if (!_falhouAoDesenhar) Log.Info($"[reações] não consegui desenhar as mensagens ({e.GetType().Name}, 0x{e.HResult:X8}).");
            _falhouAoDesenhar = true;
            _pilha.Limpar();
            _quem.Clear();
            SoltarDesenhos();
            Esconder();
        }
        if (_pilha.Itens.Count == 0) { _relogio.Stop(); return; } // não deu para desenhar
        int proximo = espera == 0 ? QuadroMs : espera.Value;
        // com a janela do vídeo minimizada não há o que animar, só esperar ela voltar
        if (_proximoQuadro is { } q) proximo = Math.Min(proximo, AVista ? Math.Max(QuadroMs, q) : MinimizadaMs);
        _relogio.Interval = proximo;
        _relogio.Start();
    }

    void Esconder()
    {
        _topo.Stop();
        if (_mostrada) PorAVista(false);
        _tela?.Dispose();
        _tela = null;
    }

    /// <summary>
    /// Mostra ou esconde sem ativar e sem mexer na ordem. O <c>Show</c> do WinForms sobe a dona junto: uma mensagem traria o Streemu inteiro para cima do jogo de quem assiste (o mesmo que o
    /// <see cref="Media.PlayerWindow"/> evita).
    /// </summary>
    void PorAVista(bool sim)
    {
        _mostrada = sim;
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | SemMexerNaDona | (sim ? Aparecer : Sumir));
    }

    /// <summary>A janela em que o vídeo está: some e minimiza com ela. <paramref name="noTopo"/>: a janela pequena, que fica sempre por cima.</summary>
    public void Acompanhar(Form dona, bool noTopo)
    {
        if (IsDisposed) return;
        Owner = dona;
        Native.SetWindowPos(Handle, noTopo ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | SemMexerNaDona);
    }

    Desenho DesenhoDe(PilhaDeReacoes.Item i)
    {
        if (_desenhos.TryGetValue(i, out var d))
        {
            if (d.Vezes == i.Vezes && (d.Versao == ImagensDosEmotes.Versao || !i.Mensagem.Texto.Contains(':'))) return d;
            d.Imagem.Dispose();
        }
        var (cor, foto) = _quem.TryGetValue(i, out var q) ? q : (Color.White, null);
        var lugares = new List<EmoteNoLugar>();
        var usados = new Dictionary<string, Net.Emote>();
        var comImagem = new List<string>();
        int versao = ImagensDosEmotes.Versao;
        var nova = CartaoDeReacao.Desenhar(i.Mensagem, i.Vezes, cor, foto, _escala, _largura, _sobreOJogo ? null : lugares, _emotes(), usados, comImagem);
        return _desenhos[i] = new(nova, i.Vezes, lugares, usados, versao, comImagem);
    }

    void RefazerEmotes(Graphics g, Desenho d, Point canto, long idade, bool anima)
    {
        if (d.Emotes.Count == 0) return;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var (_, onde) in d.Emotes) g.DrawImage(d.Imagem, onde with { X = onde.X + canto.X, Y = onde.Y + canto.Y }, onde, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        DesenharEmotes(g, d, canto, idade, anima, null);
    }

    /// <summary>O quadro deste instante de cada emote do cartão, por cima dele; parado enquanto a tira não carrega e quando a pessoa pediu menos animação.</summary>
    void DesenharEmotes(Graphics g, Desenho d, Point canto, long idade, bool anima, ImageAttributes? alfa)
    {
        foreach (var (id, onde) in d.Emotes)
        {
            var alvo = onde with { X = onde.X + canto.X, Y = onde.Y + canto.Y };
            var emote = d.Usados[id];
            int quadros = emote.Quadros, ms = emote.Ms;
            var tira = anima ? ImagensDosEmotes.Tira(emote, onde.Width) : null;
            if (anima && !ImagensDosEmotes.NaoVem(emote, onde.Width)) _proximoQuadro = Math.Min(_proximoQuadro ?? int.MaxValue, ms - (int)(idade % ms));
            var imagem = tira ?? ImagensDosEmotes.Imagem(emote, onde.Width);
            if (imagem == null) continue;
            int quadro = tira == null ? -1 : (int)(idade / ms % quadros);
            _quadros = HashCode.Combine(_quadros, quadro);
            _comTira |= tira != null;
            var pedaco = tira == null ? new Rectangle(Point.Empty, imagem.Size) : new Rectangle(quadro * onde.Width, 0, onde.Width, onde.Width);
            g.InterpolationMode = tira == null ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor; // a tira já está no tamanho
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(imagem, alvo, pedaco.X, pedaco.Y, pedaco.Width, pedaco.Height, GraphicsUnit.Pixel, alfa);
            g.InterpolationMode = InterpolationMode.Default;
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
    }

    void Pintar()
    {
        long agora = Environment.TickCount64;
        int vao = Math.Max(2, (int)Math.Round(6 * _escala)), largura = 1, altura = 0;
        var linhas = new List<(Desenho Desenho, double Presenca, int Altura, long Idade)>();
        bool anima = !_sobreOJogo && _podeAnimar?.Invoke() != false;
        _proximoQuadro = null;
        Pinturas++;
        (_quadros, _comTira) = (0, false);
        // da mais nova para a mais antiga: o que não couber na altura é o mais antigo
        for (int n = _pilha.Itens.Count - 1; n >= 0; n--)
        {
            var item = _pilha.Itens[n];
            var desenho = DesenhoDe(item);
            var imagem = desenho.Imagem;
            double suave = 1 - Math.Pow(1 - item.Presenca(agora), 3);
            int ocupa = (int)Math.Round((imagem.Height + vao) * suave);
            if (linhas.Count > 0 && altura + ocupa > _alturaMaxima) break;
            linhas.Add((desenho, suave, ocupa, agora - item.Nasceu));
            largura = Math.Max(largura, imagem.Width);
            altura += ocupa;
        }
        altura = Math.Max(1, altura);
        linhas.Reverse();

        // a tela só cresce enquanto há mensagem: a animação muda a altura a cada quadro e não pode realocar sempre
        if (_tela == null || _tela.Tamanho.Width < largura || _tela.Tamanho.Height < altura)
        {
            var tamanho = new Size(Math.Max(largura, _tela?.Tamanho.Width ?? 0), Math.Max(altura + 80, _tela?.Tamanho.Height ?? 0));
            _tela?.Dispose();
            _tela = null;
            _tela = new TelaDeMemoria(tamanho);
            _naTela = null;
        }
        bool direita = _lugar >= LugarDasReacoes.DireitaCima;
        List<(Desenho Desenho, Point Canto)>? inteiros = null;
        if (linhas.TrueForAll(l => l.Presenca >= 1))
        {
            int topo = 0;
            inteiros = [];
            foreach (var l in linhas) { inteiros.Add((l.Desenho, new Point(direita ? largura - l.Desenho.Imagem.Width : 0, topo))); topo += l.Altura; }
        }
        // nada mudou de lugar desde o último desenho: só o quadrado de cada emote é refeito
        bool soEmotes = inteiros != null && _naTela != null && inteiros.Count == _naTela.Count && inteiros.Zip(_naTela).All(p => ReferenceEquals(p.First.Desenho, p.Second.Desenho) && p.First.Canto == p.Second.Canto);
        _naTela = null; // se o desenho falhar no meio, o próximo é inteiro
        using (var alvo = _tela.Imagem())
        using (var g = Graphics.FromImage(alvo))
        {
            if (soEmotes)
                for (int i = 0; i < linhas.Count; i++) RefazerEmotes(g, linhas[i].Desenho, inteiros![i].Canto, linhas[i].Idade, anima);
            else
            {
                g.Clear(Color.Transparent);
                int y = 0;
                foreach (var (desenho, presenca, ocupa, idade) in linhas)
                {
                    var imagem = desenho.Imagem;
                    // entra e sai pela borda de baixo do lugar dela: a pilha desliza em vez de pular
                    var onde = new Rectangle(direita ? largura - imagem.Width : 0, y, imagem.Width, imagem.Height);
                    if (presenca >= 1) { g.DrawImage(imagem, onde); DesenharEmotes(g, desenho, onde.Location, idade, anima, null); }
                    else if (ocupa > 0)
                    {
                        using var alfa = new ImageAttributes();
                        alfa.SetColorMatrix(new ColorMatrix { Matrix33 = (float)presenca });
                        g.SetClip(new Rectangle(0, y, largura, ocupa));
                        g.DrawImage(imagem, onde, 0, 0, imagem.Width, imagem.Height, GraphicsUnit.Pixel, alfa);
                        DesenharEmotes(g, desenho, onde.Location, idade, anima, alfa);
                        g.ResetClip();
                    }
                    y += ocupa;
                }
            }
        }
        _naTela = inteiros;
        if (_comTira && _quadros != _quadrosAntes) QuadrosDosEmotes++;
        _quadrosAntes = _quadros;

        var destino = new Point(direita ? _area.Right - largura : _area.Left, _lugar switch
        {
            LugarDasReacoes.EsquerdaCima or LugarDasReacoes.DireitaCima => _area.Top,
            LugarDasReacoes.EsquerdaMeio or LugarDasReacoes.DireitaMeio => _area.Top + (_area.Height - altura) / 2,
            _ => _area.Bottom - altura,
        });
        var origem = Point.Empty;
        var medida = new Size(largura, altura);
        var mistura = new Mistura { Alfa = 255, Formato = 1 };
        if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref destino, ref medida, _tela.Dc, ref origem, 0, ref mistura, 2))
        {
            Log.Info($"[reações] o Windows recusou o desenho da janela (erro {Marshal.GetLastWin32Error()}).");
            _pilha.Limpar();
            Esconder();
            return;
        }
        if (_mostrada) return;
        PorAVista(true);
        Subir();
        if (_sobreOJogo) _topo.Start();
    }

    /// <summary>
    /// De volta para cima se outra janela a cobriu (o jogo sem bordas se põe no topo a cada volta ao foco, ver <see cref="LiveBadge"/>). Sem ativar nada, e só quando há quem cubra: reposicionar
    /// à toa sobre o jogo não é de graça.
    /// </summary>
    void Subir()
    {
        if (!_sobreOJogo) return;
        if (!AVista) { _topo.Stop(); return; }
        ConferirTelaCheia();
        if (_exclusiva) { Quadro(); return; } // o jogo acabou de entrar: sai de cima dele já, sem disputar o topo
        if (LiveBadge.QuemCobre(Handle, RetanguloNaTela) == IntPtr.Zero) return;
        // quem cobriu pode ser o jogo entrando em tela cheia exclusiva desde a última consulta: disputar o topo com ele o minimizaria
        ConferirTelaCheia(jaJa: true);
        if (_exclusiva) { Quadro(); return; }
        Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>Onde a janela está de verdade, em px de tela.</summary>
    public Rectangle RetanguloNaTela => IsHandleCreated && Native.GetWindowRect(Handle, out var r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;

    /// <summary>O que está desenhado agora (sandbox e testes: a janela fora da captura não sai em foto da tela).</summary>
    internal Bitmap? Foto() => AVista ? _tela?.Copiar() : null;

    void SoltarDesenhos()
    {
        foreach (var d in _desenhos.Values) d.Imagem.Dispose();
        _desenhos.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ImagensDosEmotes.Mudaram -= AoMudaremOsEmotes;
            _relogio.Dispose();
            _topo.Dispose();
            SoltarDesenhos();
            _tela?.Dispose();
            _tela = null;
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Mistura { public byte Operacao, Sinais, Alfa, Formato; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint afinidade);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dcDaTela, ref Point destino, ref Size tamanho, IntPtr dc, ref Point origem, int cor, ref Mistura mistura, int sinais);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int estado);
}
