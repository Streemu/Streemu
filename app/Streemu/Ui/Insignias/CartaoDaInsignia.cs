using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Quem sabe se o app está ocupado com algo que não deve ser atrapalhado (a janela principal): o cartão da insígnia pergunta ao abrir e a cada segundo para ligar o modo leve da insígnia.
/// </summary>
public interface IModoLeveDaInsignia
{
    /// <summary>Minha live no ar, assistindo a live de alguém (ou ao Cinema) ou um jogo em tela cheia.</summary>
    bool ModoLeveDaInsignia { get; }
    /// <summary>A opção de sons do app deixa a insígnia tocar som: fora do teste automático e das notificações silenciadas (os mesmos sons de aviso).</summary>
    bool SomDaInsignia { get; }
}

/// <summary>
/// O cartão que abre ao clicar numa insígnia (spec 042, 8.1): a arte inteira (320 dp), o nome da insígnia e a frase. Abre com o recorte redondo do rosto, que o app
/// já tem, sobre um brilho na cor do nome da pessoa; quando a arte inteira chega do site, o círculo "abre" até o quadrado de cantos arredondados. O recorte foi tirado
/// da própria arte, então o rosto fica no mesmo lugar e a troca parece a arte se revelando. Se a arte não vem, fica o recorte e uma linha calma, sem janela de erro.
/// Janela sem borda como os popups do app (<see cref="ListaDeAmigosPopup"/>); fecha com Esc, com o X ou com um clique fora. Um cartão por vez: abrir outro fecha o anterior.
/// Insígnia com insígnia interativa (<see cref="CatalogoDeInsignias.Insignia"/>, spec 042, seção Insígnias): a janela é a mesma, mas o miolo é uma WebView2 com a insígnia inclinável em camadas
/// (<see cref="InsigniaInterativa"/>); o navegador é aquecido com o mouse em cima da insígnia e, ao fechar, fica escondido por 45 s para o próximo cartão abrir na hora. Sem o runtime da WebView2, ou se ela falhar, o cartão volta a ser este desenho em GDI.
/// Uso: <c>CartaoDaInsignia.Mostrar(this, RectangleToScreen(areaDaInsignia), vis.Insignia, vis);</c>
/// </summary>
public sealed class CartaoDaInsignia : Form
{
    // Medidas em dp (passam por UiScale.Dp do dono). Arte de 320 dp (spec 8.1); a margem de 16 dp deixa o brilho em volta da arte aparecer.
    const int MargemDp = 16, ArteDp = 320, RaioDp = 14, RaioDaArteDp = 10, EspacoNomeDp = 14, EspacoFraseDp = 4, EspacoFalhaDp = 10, MargemBaixoDp = 18;
    const int BotaoDp = 32, FolgaDoBotaoDp = 8, DistanciaDaAncoraDp = 8, SubidaDp = 8, AnelDp = 2, FolgaDoAnelDp = 4, PassoDoHaloDp = 2, PassosDoHalo = 6;
    /// <summary>O recorte de 128 px é o rosto tirado da arte inteira com 44,9 % do lado dela (medido no PNG de 1024 px): 320 x 0,449 = 144 dp mantém a mesma escala.</summary>
    const int RecorteDp = 144;

    const int AberturaMs = 160, RevelarMs = 380, VoltaDoCarregandoMs = 1100, EsperaDoCarregandoMs = 200, QuadroMs = 15, CliqueQueFechouMs = 2000;
    /// <summary>Largura da insígnia interativa (a mesma da arte do cartão simples); a altura segue a proporção 1000x1400 da insígnia. Com o modo leve conferido a cada segundo.</summary>
    const int InsigniaDp = ArteDp, LeveMs = 1000;
    /// <summary>Folga em volta da insígnia interativa. Inclinada ao máximo (40 graus, perspectiva 1100 px) a borda que se aproxima cresce uns 10 % e a Mumu sai da moldura (escala 1,08, camada solta para cima): sem esta folga a WebView2 cortava a moldura, o brilho e a Mumu.
    /// Mantenha igual ao cálculo em Insignias/motor/pagina.css (a insígnia ocupa 320 de 432 dp de largura e 448 de 560 dp de altura).</summary>
    const int FolgaDaInsigniaDp = 56;
    const double ProporcaoDaInsignia = 1.4;

    // Transparências (0 a 255) sobre as cores do tema; não são cores novas. O claro pede menos brilho: o lilás do claro é escuro e pesaria no fundo claro.
    const int Transparente = 0, AlfaBrilhoEscuro = 120, AlfaBrilhoClaro = 70, AlfaHaloEscuro = 16, AlfaHaloClaro = 10, AlfaAnel = 150, AlfaFundoDoBotao = 215;

    static CartaoDaInsignia? _aberto;
    /// <summary>O cartão aberto agora (nulo se não há); a vitrine de teste o fotografa.</summary>
    internal static CartaoDaInsignia? Aberto => _aberto is { IsDisposed: false } a ? a : null;
    // O clique na própria insígnia com o cartão aberto: a desativação fecha o cartão no "mouse down", e o clique (no "mouse up") o reabriria; vira só "fechar".
    // Guarda onde estava o mouse ao fechar: só conta se o mouse down foi em cima da mesma insígnia (um clique lento, segurando o botão, também só fecha).
    static (long Quando, string? Id, Point Mouse) _fechouPorFora;

    readonly Control _dono;
    readonly string _id;
    readonly Rectangle _ancora;
    readonly VisualPublico _visDoRecorte;
    readonly Color? _corDoNome;
    readonly CancellationTokenSource _cancelar = new();
    readonly System.Windows.Forms.Timer _quadro = new() { Interval = QuadroMs };
    readonly Stopwatch _desdeQueAbriu = new();
    readonly Stopwatch _desdeQueChegou = new();
    readonly BotaoFechar _fechar;
    readonly ToolTip _dica = new();
    readonly System.Windows.Forms.Timer _leveTick = new() { Interval = LeveMs };
    readonly CatalogoDeInsignias.DadosDaInsignia? _dadosDaInsignia;
    InsigniaInterativa? _insignia;
    bool _modoInsignia, _leveAplicado;
    Font? _fonteNome, _fonteFrase, _fonteFalha;
    Bitmap? _arte; // já no tamanho da área da arte, em pixels reais
    bool _carregando = true, _falhou, _fechando;
    int _topoFinal;
    long _esperaDaRevelacaoMs; // quanto a abertura do círculo espera o cartão terminar de aparecer
    double _revelado; // 0 = só o recorte redondo; 1 = a arte inteira no quadrado
    Rectangle _areaDaArte, _areaDoRecorte, _areaDoNome, _areaDaFrase, _areaDaFalha;

    /// <summary>Abre o cartão da insígnia perto de <paramref name="ancoraNaTela"/> (o retângulo da insígnia clicada, em coordenadas de tela).
    /// Se já houver um cartão aberto, ele fecha antes. Id fora do catálogo não abre nada.</summary>
    public static void Mostrar(Control dono, Rectangle ancoraNaTela, string? insigniaId, VisualPublico? vis = null)
    {
        if (!CatalogoDeInsignias.Conhece(insigniaId) || dono.IsDisposed) return;
        InsigniaInterativa.MarcarClique();
        var (quando, idFechado, mouse) = _fechouPorFora;
        _fechouPorFora = default;
        if (Environment.TickCount64 - quando < CliqueQueFechouMs && idFechado == insigniaId && ancoraNaTela.Contains(mouse)) return;
        if (_aberto is { IsDisposed: false } anterior) anterior.Close();
        var cartao = new CartaoDaInsignia(dono, insigniaId!, ancoraNaTela, vis);
        _aberto = cartao;
        cartao.Abrir();
    }

    CartaoDaInsignia(Control dono, string id, Rectangle ancora, VisualPublico? vis)
    {
        _dono = dono; _id = id; _ancora = ancora;
        _visDoRecorte = new VisualPublico(id, null, null, null); // sem nível: a fase 1 não mostra moldura nem faixa no cartão (spec 8.1)
        _corDoNome = CatalogoDeInsignias.CorDoNome(vis?.Cor);
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None; // as medidas vêm do dono (UiScale.Dp); escalar de novo dobraria o tamanho num monitor de outro DPI
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        Text = CatalogoDeInsignias.Nome(id);
        AccessibleName = Text;
        AccessibleDescription = CatalogoDeInsignias.Frase(id);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        _fechar = new BotaoFechar { AccessibleName = UiBrand.FecharCartaoDaInsignia };
        _fechar.Click += (_, _) => Close();
        _dica.SetToolTip(_fechar, UiBrand.FecharCartaoDaInsignia);
        _dadosDaInsignia = CatalogoDeInsignias.Insignia(id);
        _modoInsignia = _dadosDaInsignia != null && InsigniaInterativa.Disponivel();
        if (!_modoInsignia) Controls.Add(_fechar); // na insígnia interativa o X é da própria página (a WebView2 cobre a janela: nenhum controle do WinForms aparece por cima dela)
        _quadro.Tick += (_, _) => Quadro();
        _leveTick.Tick += (_, _) => AtualizarModoLeve();
        Deactivate += (_, _) =>
        {
            if (_fechando || FocoNoProprioCartao()) return;
            _fechouPorFora = (Environment.TickCount64, _id, Cursor.Position);
            BeginInvoke(new Action(() => { if (!IsDisposed && !_fechando && !FocoNoProprioCartao()) Close(); })); // fechar dentro do próprio Deactivate deixa a troca de janela ativa pela metade
        };
    }

    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    const uint GaRoot = 2;

    /// <summary>
    /// Com a insígnia interativa, clicar ou arrastar na WebView2 pode passar o foco para a janela do navegador, que é filha do cartão: o Windows avisa o Deactivate, mas quem está na frente
    /// ainda é o próprio cartão (a raiz da janela ativa é ele). Só clique realmente fora fecha.
    /// </summary>
    bool FocoNoProprioCartao()
    {
        if (!IsHandleCreated) return false;
        var frente = Native.GetForegroundWindow();
        if (frente != IntPtr.Zero && (frente == Handle || GetAncestor(frente, GaRoot) == Handle)) return true;
        return _modoInsignia && ContainsFocus;
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } // WS_EX_TOOLWINDOW: fora do Alt+Tab; sem CS_DROPSHADOW (a sombra do Windows é quadrada)
    }

    int Dp(int v) => UiScale.Dp(_dono, v);

    /// <summary>Fonte em pixels, a partir dos pontos do <see cref="UiTypography"/>: segue o DPI do monitor do dono e a escala do usuário, não o DPI do sistema.</summary>
    Font Fonte(float pontos, FontStyle estilo = FontStyle.Regular) =>
        UiTypography.Create((float)(pontos / 72 * _dono.DeviceDpi * UiScale.Factor(_dono)), estilo, GraphicsUnit.Pixel);

    void Abrir()
    {
        _fonteNome = Fonte(UiTypography.Heading, FontStyle.Bold);
        _fonteFrase = Fonte(UiTypography.Body);
        _fonteFalha = Fonte(UiTypography.Caption);
        var tamanho = Medir();
        var dono = _dono.FindForm();
        var tela = Screen.FromControl(dono ?? _dono).WorkingArea;
        int distancia = Dp(DistanciaDaAncoraDp);
        // ao lado da insígnia (ela costuma estar na barra lateral, à esquerda), com o alto da arte perto da altura dela; sem espaço dos lados, embaixo ou em cima
        int x = _ancora.Right + distancia, y = _ancora.Top - Dp(MargemDp);
        if (x + tamanho.Width > tela.Right) x = _ancora.Left - distancia - tamanho.Width;
        if (x < tela.Left)
        {
            x = _ancora.Left + (_ancora.Width - tamanho.Width) / 2;
            y = _ancora.Bottom + distancia + tamanho.Height <= tela.Bottom ? _ancora.Bottom + distancia : _ancora.Top - distancia - tamanho.Height;
        }
        x = Math.Clamp(x, tela.Left, Math.Max(tela.Left, tela.Right - tamanho.Width));
        _topoFinal = Math.Clamp(y, tela.Top, Math.Max(tela.Top, tela.Bottom - tamanho.Height));
        // foto de teste (STREEMU_TEST_FOTO): a janela principal está fora da tela e o cartão também, para o teste não aparecer na tela de quem usa o PC
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_FOTO") is { Length: > 0 }) x = -5000 + Dp(16);
        // a insígnia interativa (WebView2) abre já opaca e parada: janela em camadas (Opacity) com navegador dentro pode piscar ou ficar preta
        Bounds = new Rectangle(x, _topoFinal + (_modoInsignia ? 0 : Dp(SubidaDp)), tamanho.Width, tamanho.Height); // antes de criar a janela, para ela nascer no DPI do monitor certo
        Arredondar();
        if (!_modoInsignia) { Opacity = 0; _desdeQueAbriu.Start(); }
        if (dono != null) Show(dono); else Show();
        Activate();
        if (_modoInsignia) { IniciarInsignia(); return; }
        _quadro.Start();
        _ = CarregarAsync();
    }

    /// <summary>Sobe a WebView2 com a insígnia. A janela já está na tela, no mesmo fundo da página: a insígnia aparece quando o navegador termina de abrir.</summary>
    void IniciarInsignia()
    {
        var insignia = _insignia = InsigniaInterativa.TomarAquecida() ?? new InsigniaInterativa(this); // a página que o mouse sobre a insígnia já deixou pronta (InsigniaInterativa.Aquecer), ou uma do zero
        insignia.PedeFechar += () => { if (!IsDisposed && !_fechando) Close(); };
        insignia.Falhou += _ => { if (!IsDisposed && !_fechando && ReferenceEquals(_insignia, insignia)) VoltarAoCartaoSimples(); };
        insignia.Aberta += () => _ = FotografarParaTesteAsync(insignia);
        _leveAplicado = ModoLeveAgora();
        _leveTick.Start();
        if (insignia.EstaAquecida) insignia.Adotar(this, _dadosDaInsignia!, Theme.SurfaceRaised, _leveAplicado, SomAgora());
        else _ = insignia.IniciarAsync(_dadosDaInsignia!, Theme.SurfaceRaised, _leveAplicado, SomAgora());
    }

    /// <summary>
    /// O mouse está em cima de uma insígnia que tem insígnia interativa: deixa a página da insígnia carregada em segundo plano, para o clique abrir na hora (a WebView2 do zero leva uns 2 s).
    /// Descartada sozinha se ninguém abrir o cartão; nada acontece com a live no ar, assistindo ou com jogo em tela cheia.
    /// </summary>
    public static void Aquecer(string? insigniaId)
    {
        if (Insignias07.Ligado && CatalogoDeInsignias.Insignia(insigniaId) != null && InsigniaInterativa.Disponivel()) InsigniaInterativa.Aquecer(); // a espera da WebView2 em segundo plano é da 0.7.0: sem a chave, o cartão abre como sempre
    }

    /// <summary>A WebView2 não abriu (ou caiu): descarta o navegador e faz o cartão simples, em GDI, com a arte embutida da insígnia.</summary>
    void VoltarAoCartaoSimples()
    {
        _modoInsignia = false;
        _leveTick.Stop();
        _insignia?.Dispose();
        _insignia = null;
        Controls.Add(_fechar);
        var tamanho = Medir();
        var tela = Screen.FromControl(this).WorkingArea;
        _topoFinal = Math.Clamp(Top, tela.Top, Math.Max(tela.Top, tela.Bottom - tamanho.Height));
        Opacity = 0; // o mesmo começo da abertura normal (transparente e um pouco abaixo), para a troca para o cartão simples não dar tranco
        Bounds = new Rectangle(Left, _topoFinal + Dp(SubidaDp), tamanho.Width, tamanho.Height);
        Arredondar();
        _desdeQueAbriu.Restart();
        _quadro.Start();
        Invalidate(true);
        _ = CarregarAsync();
    }

    /// <summary>Live no ar, assistindo ou jogo em tela cheia (<see cref="IModoLeveDaInsignia"/>): a insígnia fica sem foil, efeitos animados e partículas, para não pesar no que importa.</summary>
    static bool ModoLeveAgora()
    {
        foreach (Form janela in Application.OpenForms)
            if (janela is IModoLeveDaInsignia provedor) return provedor.ModoLeveDaInsignia;
        return false;
    }

    static bool SomAgora()
    {
        foreach (Form janela in Application.OpenForms)
            if (janela is IModoLeveDaInsignia provedor) return provedor.SomDaInsignia;
        return false;
    }

    /// <summary>A cada segundo: o modo leve mudou com a insígnia aberta (a live começou, o jogo abriu)? Só então manda para a página. Aproveita para acompanhar uma troca de tema.</summary>
    void AtualizarModoLeve()
    {
        _insignia?.DefinirFundo(Theme.SurfaceRaised); // no-op se a cor é a mesma; troca de tema com a insígnia aberta
        bool leve = ModoLeveAgora();
        if (leve == _leveAplicado) return;
        _leveAplicado = leve;
        _insignia?.DefinirLeve(leve);
    }

    /// <summary>
    /// Teste (só em Debug ou teste automático): com STREEMU_TEST_INSIGNIA_FOTO=&lt;a.png&gt; fotografa a insígnia (o conteúdo da WebView2) depois de aberta; com STREEMU_TEST_INSIGNIA_INCLINAR=1
    /// inclina a insígnia com o mouse de mentira e fotografa de novo em &lt;a&gt;-inclinada.png; com STREEMU_TEST_INSIGNIA_FECHAR=1 fecha o cartão no fim.
    /// </summary>
    async Task FotografarParaTesteAsync(InsigniaInterativa insignia)
    {
        if (!Binarios.SubstituicaoLiberada || Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_FOTO") is not { Length: > 0 } arquivo) return;
        try
        {
            await Task.Delay(900);
            // STREEMU_TEST_INSIGNIA_INCLINACAO=<x>,<y> (-1 a 1; -0.9,-0.9 = mouse no canto de cima à esquerda): fixa a inclinação antes da foto. A carta do motor Costura mora num shadow root (aberto),
            // que o querySelector da página não alcança: o mouse de mentira vai direto na .cena dele e fica ali (a carta só desinclina no pointerleave)
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_INCLINACAO")?.Split(',') is { Length: 2 } xy
                && double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ix)
                && double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var iy))
            {
                string fx = Math.Clamp(ix, -1, 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), fy = Math.Clamp(iy, -1, 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                await insignia.ExecutarAsync("(()=>{const h=document.getElementById('insignia');const r=[h,...h.querySelectorAll('*')].map(e=>e.shadowRoot).find(Boolean);const c=r?r.querySelector('.cena'):document.querySelector('.mc-cena');if(!c)return 'sem cena';const b=c.getBoundingClientRect();"
                    + $"c.dispatchEvent(new PointerEvent('pointermove',{{clientX:b.left+b.width*({fx}+1)/2,clientY:b.top+b.height*({fy}+1)/2,bubbles:true}}));return 'ok'}})()");
                await Task.Delay(1500);
            }
            // STREEMU_TEST_INSIGNIA_LENTE=<p>[,<ms>]: segura a força da lente da Mumu brilhante em p (0 a 1 do pico; o motor Costura ignora o movimento) e espera <ms> (padrão 1500) antes da foto;
            // 0,45 e 40 pega o meio da troca A-B. Sem lente na carta, não faz nada
            // =leve[,<ms>]: o modo leve do app (a cena ganha a classe leve) e um clique, que no modo estático troca para o B
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_LENTE")?.Split(',') is { Length: >= 1 } lente
                && (lente[0] == "leve" || double.TryParse(lente[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
            {
                double forcaLente = lente[0] == "leve" ? 0 : double.Parse(lente[0], System.Globalization.CultureInfo.InvariantCulture);
                int esperaLente = lente.Length > 1 && int.TryParse(lente[1], out var ms) ? Math.Clamp(ms, 0, 10000) : 1500;
                string fl = Math.Clamp(forcaLente, 0, 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                string resultadoLente = await insignia.ExecutarAsync("(()=>{const h=document.getElementById('insignia');const r=[h,...h.querySelectorAll('*')].map(e=>e.shadowRoot).find(Boolean);const c=r?r.querySelector('.cena'):document.querySelector('.mc-cena');if(!c||!c.lenteTeste)return 'sem lente';"
                    + (lente[0] == "leve" ? "c.classList.add('leve');c.click();return 'leve'})()" : $"return c.lenteTeste({fl})}})()"));
                Log.Info($"Insígnia: lente de teste em {fl}: {resultadoLente}");
                await Task.Delay(esperaLente);
            }
            await insignia.FotografarAsync(arquivo);
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_INCLINAR") == "1")
            {
                await insignia.ExecutarAsync("(()=>{const c=document.querySelector('.mc-cena');const b=c.getBoundingClientRect();c.dispatchEvent(new PointerEvent('pointermove',{clientX:b.left+b.width*0.85,clientY:b.top+b.height*0.2,bubbles:true}));return 'ok'})()");
                await Task.Delay(900);
                await insignia.FotografarAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arquivo))!, Path.GetFileNameWithoutExtension(arquivo) + "-inclinada.png"));
            }
        }
        catch (Exception e) { Log.Info($"Insígnia: foto de teste falhou ({e.GetType().Name})."); }
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_FECHAR") == "1" && !IsDisposed) Close();
    }

    /// <summary>Calcula as áreas (em pixels reais) e devolve o tamanho do cartão. A linha de falha só ocupa espaço depois que a arte falhou.</summary>
    Size Medir()
    {
        int margem = Dp(MargemDp), arte = Dp(ArteDp), largura = margem * 2 + arte;
        if (_modoInsignia) // a insígnia (WebView2) ocupa a janela inteira, com a margem em volta; o nome e a frase são da própria insígnia
        {
            int alturaDaInsignia = (int)Math.Round(Dp(InsigniaDp) * ProporcaoDaInsignia);
            int folgaInsignia = Dp(FolgaDaInsigniaDp);
            _areaDaArte = new Rectangle(folgaInsignia, folgaInsignia, arte, alturaDaInsignia);
            return new Size(arte + folgaInsignia * 2, alturaDaInsignia + folgaInsignia * 2);
        }
        _areaDaArte = new Rectangle(margem, margem, arte, arte);
        var (cx, cy) = CentroDoRosto(_id);
        int recorte = Dp(RecorteDp);
        _areaDoRecorte = new Rectangle(margem + (int)Math.Round(arte * cx) - recorte / 2, margem + (int)Math.Round(arte * cy) - recorte / 2, recorte, recorte);
        int botao = Dp(BotaoDp), folga = Dp(FolgaDoBotaoDp);
        _fechar.Bounds = new Rectangle(_areaDaArte.Right - folga - botao, _areaDaArte.Top + folga, botao, botao);
        int y = _areaDaArte.Bottom + Dp(EspacoNomeDp);
        _areaDoNome = new Rectangle(margem, y, arte, _fonteNome!.Height);
        y = _areaDoNome.Bottom + Dp(EspacoFraseDp);
        _areaDaFrase = new Rectangle(margem, y, arte, Altura(CatalogoDeInsignias.Frase(_id), _fonteFrase!, arte));
        y = _areaDaFrase.Bottom;
        if (_falhou)
        {
            y += Dp(EspacoFalhaDp);
            _areaDaFalha = new Rectangle(margem, y, arte, Altura(UiBrand.ArteDaInsigniaFalhou, _fonteFalha!, arte));
            y = _areaDaFalha.Bottom;
        }
        return new Size(largura, y + Dp(MargemBaixoDp));
    }

    const TextFormatFlags FlagsDoTexto = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;

    static int Altura(string texto, Font fonte, int largura) => TextRenderer.MeasureText(texto, fonte, new Size(largura, int.MaxValue), FlagsDoTexto).Height;

    /// <summary>
    /// Onde fica o centro do recorte do rosto dentro da arte inteira (fração do lado), para o círculo nascer em cima do rosto. Medido nos PNG das insígnias
    /// (2026-12-01 e 2026-12-02), casando o recorte de 128 px com a arte reduzida. Insígnia nova sem medida: o centro.
    /// </summary>
    internal static (double X, double Y) CentroDoRosto(string id) => id switch
    {
        CatalogoDeInsignias.MumuConvencida => (0.5, 0.5), // mumu-convencida-2.png: recorte quadrado com o rosto no centro
        CatalogoDeInsignias.MumuBrilhante => (0.5, 0.52), // o recorte quadrado embutido (Arte/insignia-mumu-shiny-gdi.png) tem o rosto um pouco abaixo do meio
        _ => (0.5, 0.5),
    };

    void Arredondar()
    {
        using var caminho = Theme.RoundedPath(new Rectangle(0, 0, Width, Height), Dp(RaioDp));
        Region = new Region(caminho); // o Control descarta a região antiga ao receber a nova (ver ListaDeAmigosPopup)
    }

    async Task CarregarAsync()
    {
        var ct = _cancelar.Token;
        int lado = _areaDaArte.Width;
        Bitmap? pronta = null;
        try
        {
            using var arte = await ObterArte(ct);
            if (arte != null && !ct.IsCancellationRequested) pronta = await Task.Run(() => NoTamanho(arte, lado), ct);
        }
        catch { pronta = null; } // a arte é enfeite: qualquer falha vira o recorte com a linha de falha, nunca janela de erro
        if (IsDisposed || ct.IsCancellationRequested) { pronta?.Dispose(); return; }
        _carregando = false;
        if (pronta == null)
        {
            _falhou = true;
            int altura = Medir().Height;
            var tela = Screen.FromControl(this).WorkingArea;
            if (_topoFinal + altura > tela.Bottom) _topoFinal = Math.Max(tela.Top, tela.Bottom - altura);
            Bounds = new Rectangle(Left, _topoFinal, Width, altura);
            Arredondar();
            Invalidate(true);
            return;
        }
        _arte = pronta;
        // O círculo abre na arte toda vez, também com a arte do cache (pedido de 2026-12-01: a abertura é o charme do cartão).
        // Arte que chega antes de o cartão terminar de aparecer espera a abertura acabar: com o cartão ainda transparente, a animação passaria sem ser vista.
        // Quem desligou as animações do Windows vê a arte direto, como os outros movimentos do app (UiMotion).
        if (!UiMotion.Enabled) { _revelado = 1; Invalidate(true); return; }
        _esperaDaRevelacaoMs = Math.Max(0, AberturaMs - _desdeQueAbriu.ElapsedMilliseconds);
        _desdeQueChegou.Restart();
        _quadro.Start();
        Invalidate(true);
    }

    Task<Bitmap?> ObterArte(CancellationToken ct)
    {
        // arte que vai dentro do exe (a Mumu brilhante, que não tem arte no site): é o cartão simples da insígnia que não abriu
        if (CatalogoDeInsignias.ArteInteiraEmbutida(_id) is { } embutida) return Task.Run(() => (Bitmap?)UiBrand.LoadArt(embutida), ct);
#if DEBUG
        // vitrine do cartão (docs/VARIAVEIS-DE-TESTE.md): um PNG local no lugar do site, ou "falha"; só existe no Debug, o Release sempre pede ao ArteInteira
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_ARTE_INTEIRA") is { Length: > 0 } teste)
            return Task.Run(async () =>
            {
                if (int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_ARTE_INTEIRA_ATRASO"), out int atraso) && atraso > 0) await Task.Delay(atraso, ct);
                if (teste.Equals("falha", StringComparison.OrdinalIgnoreCase) || !File.Exists(teste)) return null;
                using var imagem = Image.FromStream(new MemoryStream(File.ReadAllBytes(teste)));
                return (Bitmap?)new Bitmap(imagem);
            }, ct);
#endif
        return ArteInteira.ObterAsync(_id, ct);
    }

    /// <summary>A arte reduzida uma vez para o lado da área (o quadrado do centro, se não vier quadrada): reduzir 1024 px a cada quadro da animação pesaria.</summary>
    static Bitmap NoTamanho(Bitmap arte, int lado)
    {
        int menor = Math.Min(arte.Width, arte.Height);
        var origem = new Rectangle((arte.Width - menor) / 2, (arte.Height - menor) / 2, menor, menor);
        var pronta = new Bitmap(lado, lado, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(pronta);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        using var atributos = new ImageAttributes();
        atributos.SetWrapMode(WrapMode.TileFlipXY); // sem a borda clara que o bicúbico puxa de fora da imagem
        g.DrawImage(arte, new Rectangle(0, 0, lado, lado), origem.X, origem.Y, origem.Width, origem.Height, GraphicsUnit.Pixel, atributos);
        return pronta;
    }

    static double Suave(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    void Quadro()
    {
        double abertura = Suave(_desdeQueAbriu.Elapsed.TotalMilliseconds / AberturaMs);
        if (Opacity < 1)
        {
            Opacity = abertura;
            Top = _topoFinal + (int)Math.Round(Dp(SubidaDp) * (1 - abertura));
        }
        if (_desdeQueChegou.IsRunning) _revelado = Suave((_desdeQueChegou.Elapsed.TotalMilliseconds - _esperaDaRevelacaoMs) / RevelarMs);
        bool girando = _carregando && _desdeQueAbriu.ElapsedMilliseconds >= EsperaDoCarregandoMs;
        if (girando || _desdeQueChegou.IsRunning) Invalidate(true);
        if (_revelado >= 1) _desdeQueChegou.Reset();
        if (abertura >= 1 && !_carregando && !_desdeQueChegou.IsRunning) _quadro.Stop(); // nada fica animando depois de pronto
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) => e.Cancel = true; // as medidas são as do monitor do dono; o cartão nasce nele e não se arrasta

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _fechando = true;
        _quadro.Stop();
        _leveTick.Stop();
        _cancelar.Cancel();
        base.OnFormClosing(e);
        var insignia = _insignia;
        _insignia = null;
        if (Insignias07.Ligado) insignia?.Devolver(); else insignia?.Dispose(); // o navegador esvaziado espera (escondido, por pouco tempo) o próximo cartão; sem condições para isso, morre junto com o cartão
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (ReferenceEquals(_aberto, this)) _aberto = null;
        base.OnFormClosed(e);
    }

    // ------------------------------------------------------------------ pintura

    /// <summary>O brilho segue a cor do nome de quem tem a insígnia (é o cartão dela); sem cor, o lilás suave do tema.</summary>
    Color CorDoBrilho => _corDoNome ?? Theme.AccentSoft;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Theme.SurfaceRaised);
        if (_modoInsignia) { DesenharContorno(g); return; } // a WebView2 cobre o resto
        if (_revelado < 1) DesenharMedalha(g, 1 - _revelado);
        if (_arte != null && _revelado > 0) DesenharArte(g, _revelado);
        TextRenderer.DrawText(g, CatalogoDeInsignias.Nome(_id), _fonteNome, _areaDoNome, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, CatalogoDeInsignias.Frase(_id), _fonteFrase, _areaDaFrase, Theme.TextMuted, FlagsDoTexto);
        if (_falhou) TextRenderer.DrawText(g, UiBrand.ArteDaInsigniaFalhou, _fonteFalha, _areaDaFalha, Theme.TextMuted, FlagsDoTexto);
        DesenharContorno(g);
    }

    void DesenharContorno(Graphics g)
    {
        using var contorno = Theme.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), Dp(RaioDp));
        using var caneta = new Pen(Theme.Border, Math.Max(1, Dp(1)));
        g.DrawPath(caneta, contorno);
    }

    /// <summary>O recorte redondo sobre um brilho na cor do nome, com um anel fino; enquanto a arte não chega, um arco curto corre pelo anel.</summary>
    void DesenharMedalha(Graphics g, double forca)
    {
        var cor = CorDoBrilho;
        var circulo = _areaDoRecorte;
        int raioBrilho = (int)(circulo.Width * 0.95);
        var brilho = new Rectangle(circulo.X + circulo.Width / 2 - raioBrilho, circulo.Y + circulo.Height / 2 - raioBrilho, raioBrilho * 2, raioBrilho * 2);
        using (var caminho = new GraphicsPath())
        {
            caminho.AddEllipse(brilho);
            using var pincel = new PathGradientBrush(caminho)
            {
                CenterColor = Color.FromArgb((int)((Theme.IsLight ? AlfaBrilhoClaro : AlfaBrilhoEscuro) * forca), cor),
                SurroundColors = [Color.FromArgb(Transparente, cor)],
            };
            g.FillEllipse(pincel, brilho);
        }
        var anel = Rectangle.Inflate(circulo, Dp(FolgaDoAnelDp), Dp(FolgaDoAnelDp));
        bool girando = _carregando && _desdeQueAbriu.ElapsedMilliseconds >= EsperaDoCarregandoMs;
        // carregando, o anel fica mais apagado e só o arco que corre tem a cor cheia (no claro, um arco em Accent sobre o anel lilás não se via)
        using (var caneta = new Pen(Color.FromArgb((int)(AlfaAnel * forca / (girando ? 2 : 1)), cor), Dp(AnelDp))) g.DrawEllipse(caneta, anel);
        if (girando)
        {
            float angulo = (float)(_desdeQueAbriu.Elapsed.TotalMilliseconds % VoltaDoCarregandoMs / VoltaDoCarregandoMs * 360) - 90;
            using var arco = new Pen(cor, Dp(AnelDp)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(arco, anel, angulo, 70);
        }
        if (CatalogoDeInsignias.Imagem(_visDoRecorte, circulo.Width) is { } recorte) // o bitmap é do catálogo: só desenha, nunca descarta
        {
            var antes = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; // a arte do rosto vai até 128 px; em 150 % o círculo tem 216 px
            g.DrawImage(recorte, circulo, 0, 0, recorte.Width, recorte.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = antes;
        }
    }

    /// <summary>A arte inteira, recortada por uma forma que vai do círculo do rosto (0) ao quadrado de cantos arredondados (1), com um halo suave por trás.</summary>
    void DesenharArte(Graphics g, double t)
    {
        var de = _areaDoRecorte; var para = _areaDaArte;
        var forma = new Rectangle(Lerp(de.X, para.X, t), Lerp(de.Y, para.Y, t), Lerp(de.Width, para.Width, t), Lerp(de.Height, para.Height, t));
        int raio = Lerp(de.Width / 2, Dp(RaioDaArteDp), t);
        var cor = CorDoBrilho;
        int alfaHalo = (int)((Theme.IsLight ? AlfaHaloClaro : AlfaHaloEscuro) * t);
        using (var pincelHalo = new SolidBrush(Color.FromArgb(alfaHalo, cor)))
            for (int i = PassosDoHalo; i >= 1; i--) // contornos crescentes e quase transparentes somam um brilho que esmaece para fora
            {
                int crescer = Dp(PassoDoHaloDp) * i;
                using var halo = Theme.RoundedPath(Rectangle.Inflate(forma, crescer, crescer), raio + crescer);
                g.FillPath(pincelHalo, halo);
            }
        using var caminho = Theme.RoundedPath(forma, raio);
        using var textura = new TextureBrush(_arte!, WrapMode.Clamp); // pintar pelo pincel (e não com SetClip) deixa a borda da forma sem serrilhado
        textura.TranslateTransform(para.X, para.Y);
        g.FillPath(textura, caminho);
    }

    static int Lerp(int a, int b, double t) => (int)Math.Round(a + (b - a) * t);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _insignia?.Dispose(); _insignia = null;
            _quadro.Dispose(); _leveTick.Dispose(); _dica.Dispose(); _cancelar.Dispose();
            _fonteNome?.Dispose(); _fonteFrase?.Dispose(); _fonteFalha?.Dispose();
            _arte?.Dispose(); _arte = null;
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// O X do cartão: um controle de verdade (foco pelo teclado, Enter e espaço, nome acessível) pintado à mão por cima da arte, com o fundo do cartão quase opaco
    /// para o X aparecer em qualquer parte da ilustração.
    /// </summary>
    sealed class BotaoFechar : Control
    {
        bool _emCima;

        public BotaoFechar()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _emCima = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _emCima = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); }
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new Acessivel(this);

        void Pressionar() => OnClick(EventArgs.Empty);

        sealed class Acessivel(BotaoFechar botao) : ControlAccessibleObject(botao)
        {
            public override string DefaultAction => "Pressionar";
            public override void DoDefaultAction() => botao.Pressionar();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var fundo = new SolidBrush(_emCima ? Theme.NeutralHover : Color.FromArgb(AlfaFundoDoBotao, Theme.SurfaceRaised))) g.FillEllipse(fundo, area);
            if (Focused && ShowFocusCues)
            {
                using var foco = new Pen(Theme.Accent, Math.Max(2, Width / 16f));
                g.DrawEllipse(foco, Rectangle.Inflate(area, -1, -1));
            }
            float meio = Width / 2f, braco = Width * 0.16f;
            using var x = new Pen(Theme.Text, Math.Max(1.5f, Width / 18f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(x, meio - braco, meio - braco, meio + braco, meio + braco);
            g.DrawLine(x, meio - braco, meio + braco, meio + braco, meio - braco);
        }
    }
}
