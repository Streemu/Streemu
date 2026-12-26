using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Streemu.Util;

[assembly: InternalsVisibleTo("PalcoPlayer")] // tests/PalcoPlayer confere o que o host faz por dentro (quantas vezes reposicionou)

namespace Streemu.Ui.Web;

/// <summary>O que a pessoa fez com o mouse numa peça. <c>naPeca</c> é o ponto na peça, menos em <see cref="ArrastoFim"/>: ali é o ponto no host (fora dele = sem alvo).</summary>
public enum GestoDaPeca { Clique, DuploClique, Roda, ArrastoComeco, ArrastoFim, Menu, Moveu }

/// <summary>Onde a peça fica, em px físicos da área cliente do <see cref="PalcoNativo"/>.</summary>
public sealed record PecaNoPalco(string Id, Rectangle Onde, bool Visivel);

/// <summary>
/// A superfície das lives na casca web: um controle nativo, irmão da WebView2 e acima dela, com uma janela-filha NOSSA por peça. Cada player abre dentro da sua (<c>--wid</c>); o mpv
/// ocupa a janela inteira que recebe, então quatro lives pedem quatro janelas. A região do host é só a das peças visíveis: o resto da página continua clicável.
/// <para>
/// A janela do mpv fica desabilitada para o mouse cair na peça, que vira <see cref="Gesto"/>. Trocar de pai (<see cref="MoverPara"/>, janela pequena) mantém o HWND da peça, então o mpv não
/// reabre. Todos os membros são da thread da tela, menos <see cref="Peca"/>, que o player chama de thread de fundo ao reabrir.
/// </para>
/// <para>
/// Quem tira uma peça chama <c>Viewer.Stop()</c> antes: <see cref="Remover"/> destrói a janela, e o mpv que ainda estiver nela se encerra sozinho (conferido em tests/PalcoPlayer).
/// </para>
/// </summary>
public sealed class PalcoNativo : Control
{
    /// <summary>De quanto em quanto tempo, no máximo, o <see cref="GestoDaPeca.Moveu"/> sai.</summary>
    internal const int IntervaloDoMoveuMs = 100;
    const int EsperaDaPecaMs = 2000;

    readonly Dictionary<string, PecaDoPalco> _pecas = new(StringComparer.Ordinal);
    // o que a página pediu, mesmo para peça que ainda não existe: ela nasce já no lugar (a página só manda layout quando ele muda)
    readonly Dictionary<string, PecaNoPalco> _pedido = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, IntPtr> _alcas = new(StringComparer.Ordinal);
    readonly int _threadDaTela = Environment.CurrentManagedThreadId;
    // nulo = recalcular mesmo que os retângulos sejam os mesmos (o DPI ou o tamanho do host mudou)
    Rectangle[]? _naRegiao = [];
    PecaNoPalco[] _ultimo = [];
    // criações pedidas por outra thread que a tela ainda não atendeu: Remover, descartar e o estouro da espera as cancelam, para não nascer peça órfã
    readonly List<Pedido> _pendentes = [];
    sealed class Pedido(string id) { public readonly string Id = id; public volatile bool Cancelado; public IntPtr Criada; }
    // o empilhamento pedido no último Aplicar, de baixo para cima
    string[] _ordem = [];
    bool _descartado;

    /// <summary>Chamado na thread da tela. <c>roda</c> só vem no <see cref="GestoDaPeca.Roda"/> (o delta do Windows, 120 por dente).</summary>
    public event Action<string, GestoDaPeca, Point, int>? Gesto;

    /// <summary>Quantas vezes <see cref="Aplicar"/> mexeu de fato em janela (o teste confere que não repete).</summary>
    internal int Reposicionamentos { get; private set; }

    public PalcoNativo()
    {
        SetStyle(ControlStyles.Selectable, false); // clicar numa peça não tira o foco da página
        TabStop = false;
        BackColor = Theme.VideoMargin;
        Region = new Region(Rectangle.Empty); // sem peça, o host não cobre nada
    }

    /// <summary>
    /// O HWND da peça, criada na primeira vez. Vale de qualquer thread: fora da tela devolve a já criada ou pede à tela e espera até 2 s; zero se não deu (o player abre em janela própria).
    /// </summary>
    public IntPtr Peca(string id)
    {
        if (_descartado) return IntPtr.Zero;
        if (Environment.CurrentManagedThreadId == _threadDaTela) return Criar(id);
        if (_alcas.TryGetValue(id, out var h) && IsWindow(h)) return h;
        if (!IsHandleCreated) return IntPtr.Zero;
        var pedido = new Pedido(id);
        lock (_pendentes) _pendentes.Add(pedido);
        try
        {
            // o resultado vai no Pedido: o valor de um lambda solto no BeginInvoke(Action) se perde
            var chamada = BeginInvoke(() => { lock (pedido) { if (!pedido.Cancelado) pedido.Criada = Criar(id); } });
            if (!chamada.AsyncWaitHandle.WaitOne(EsperaDaPecaMs)) pedido.Cancelado = true;
            lock (pedido) return pedido.Criada; // se a tela já estava criando no estouro, espera terminar e devolve a peça (não sobra órfã)
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { return IntPtr.Zero; } // a janela está fechando
        finally { lock (_pendentes) _pendentes.Remove(pedido); }
    }

    /// <summary>Cancela as criações pendentes do id (nulo = todas). Na thread da tela, então nenhuma delas está rodando agora.</summary>
    void Cancelar(string? id)
    {
        lock (_pendentes)
            foreach (var p in _pendentes)
                if (id == null || p.Id == id) p.Cancelado = true;
    }

    IntPtr Criar(string id)
    {
        if (_descartado || IsDisposed) return IntPtr.Zero;
        if (!_pecas.TryGetValue(id, out var p) || p.IsDisposed)
        {
            _ = Handle; // a peça precisa nascer filha do host, não da janela de estacionamento
            var pedido = _pedido.GetValueOrDefault(id);
            p = new PecaDoPalco(this, id)
            {
                Bounds = pedido?.Onde is { Width: > 0, Height: > 0 } onde ? onde : new Rectangle(0, 0, 640, 360),
                Mostrada = pedido is { Visivel: true, Onde: { Width: > 0, Height: > 0 } },
            };
            _pecas[id] = p;
            Controls.Add(p);
            _ = p.Handle;
            p.Mostrar(p.Mostrada);
            Empilhar();
            AtualizarRegiao();
        }
        return _alcas[id] = p.Handle;
    }

    /// <summary>Tira a peça e destrói a janela dela. Id desconhecido não faz nada.</summary>
    public void Remover(string id)
    {
        Cancelar(id);
        _pedido.Remove(id);
        _ultimo = _ultimo.Where(q => q.Id != id).ToArray();
        _alcas.TryRemove(id, out _);
        if (!_pecas.Remove(id, out var p)) return;
        bool fora = p.Fora != null;
        p.SoltarPai();
        var filhos = p.FilhosDeOutroProcesso();
        if (_descartado || filhos.Count == 0) Destruir(p);
        else Aposentar(p, fora, filhos);
        if (!_descartado) AtualizarRegiao();
    }

    static void Destruir(PecaDoPalco p)
    {
        if (p.IsDisposed) return;
        p.Parent?.Controls.Remove(p);
        p.Dispose();
    }

    /// <summary>
    /// Destruir a janela com o mpv dentro espera o processo dele responder: travado, prendia a interface (medido em tests/PalcoPlayer). A peça some na hora e é destruída
    /// quando o filho responder ou deixar de existir (o <c>Viewer.Stop</c> encerra o processo, e a janela dele morre junto).
    /// </summary>
    void Aposentar(PecaDoPalco p, bool fora, List<IntPtr> filhos)
    {
        if (fora) { p.Dock = DockStyle.None; Controls.Add(p); } // a outra janela pode ser destruída antes; trocar o pai não espera o mpv
        p.Mostrada = false;
        p.Mostrar(false);
        _ = Task.Run(async () =>
        {
            foreach (var filho in filhos)
                while (IsWindow(filho) && SendMessageTimeout(filho, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 200, out _) == IntPtr.Zero)
                    await Task.Delay(100).ConfigureAwait(false);
            try { if (IsHandleCreated) BeginInvoke(() => Destruir(p)); }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } // o host fechou: já levou a peça
        });
    }

    /// <summary>
    /// Posiciona, mostra, esconde e empilha todas as peças de uma vez (um <c>DeferWindowPos</c>). A ordem da lista é o empilhamento: a primeira é a de baixo (na Janelinha as
    /// miniaturas vêm depois da grande e ficam por cima). Peça do host que não está na lista é escondida; a que está em outra janela (<see cref="MoverPara"/>) guarda o pedido
    /// para a volta. Se nada mudou, nenhuma janela é tocada.
    /// </summary>
    public void Aplicar(IReadOnlyList<PecaNoPalco> pecas)
    {
        if (_descartado) return;
        _ultimo = pecas.ToArray();
        _pedido.Clear();
        foreach (var q in _ultimo) _pedido[q.Id] = q;
        _ordem = _ultimo.Select(q => q.Id).Distinct(StringComparer.Ordinal).ToArray();

        // nulo = a ordem das janelas já é a pedida; senão, quem vai logo abaixo de quem
        var depoisDe = NovaOrdem();
        var mudancas = new List<(PecaDoPalco Peca, Rectangle Onde, bool Mostrada)>();
        foreach (var p in _pecas.Values)
        {
            p.DesabilitarFilhos(); // barato quando já está
            if (p.Fora != null) continue;
            var q = _pedido.GetValueOrDefault(p.Id);
            bool mostrada = q is { Visivel: true, Onde: { Width: > 0, Height: > 0 } };
            var onde = q?.Onde is { Width: > 0, Height: > 0 } r ? r : p.Bounds;
            // compara com a janela de verdade, não com o último pedido: uma troca de DPI pode ter mexido nos filhos
            if (p.Bounds != onde || p.Mostrada != mostrada || depoisDe?.ContainsKey(p) == true) mudancas.Add((p, onde, mostrada));
        }
        // no lote, cada uma entra abaixo da anterior: de cima para baixo
        if (depoisDe != null) mudancas = mudancas.OrderBy(m => Array.IndexOf(_ordem, m.Peca.Id) is var i && i < 0 ? int.MaxValue : _ordem.Length - i).ToList();
        if (mudancas.Count > 0)
        {
            Reposicionamentos++;
            var lote = BeginDeferWindowPos(mudancas.Count);
            foreach (var (p, onde, mostrada) in mudancas)
            {
                if (lote == IntPtr.Zero) break;
                var (depois, z) = Camada(depoisDe, p);
                lote = DeferWindowPos(lote, p.Handle, depois, onde.X, onde.Y, onde.Width, onde.Height, Bandeiras(mostrada) | z);
            }
            if (lote == IntPtr.Zero || !EndDeferWindowPos(lote)) // sem recurso para o lote: uma a uma
                foreach (var (p, onde, mostrada) in mudancas)
                {
                    var (depois, z) = Camada(depoisDe, p);
                    Native.SetWindowPos(p.Handle, depois, onde.X, onde.Y, onde.Width, onde.Height, Bandeiras(mostrada) | z);
                }
            foreach (var (p, _, mostrada) in mudancas) p.Mostrada = mostrada;
        }
        AtualizarRegiao();

        static uint Bandeiras(bool mostrada) => Native.SWP_NOACTIVATE | (mostrada ? SWP_SHOWWINDOW : SWP_HIDEWINDOW);
    }

    static (IntPtr Depois, uint Flag) Camada(Dictionary<PecaDoPalco, IntPtr>? ordem, PecaDoPalco p) =>
        ordem != null && ordem.TryGetValue(p, out var depois) ? (depois, 0) : (IntPtr.Zero, Native.SWP_NOZORDER);

    /// <summary>
    /// Se o empilhamento das janelas do host difere do pedido, devolve para cada peça a janela logo acima dela (zero = topo); nulo = já está certo. Compara com as janelas de
    /// verdade, porque criar uma peça ou devolvê-la de outra janela a põe no fundo.
    /// </summary>
    Dictionary<PecaDoPalco, IntPtr>? NovaOrdem()
    {
        var deCima = new List<PecaDoPalco>();
        for (int i = _ordem.Length - 1; i >= 0; i--)
            if (_pecas.TryGetValue(_ordem[i], out var p) && p.Fora == null && p.IsHandleCreated) deCima.Add(p);
        if (deCima.Count < 2) return null;
        var querem = deCima.Select(p => p.Handle).ToList();
        var estao = new List<IntPtr>(querem.Count);
        for (var h = GetWindow(Handle, GW_CHILD); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            if (querem.Contains(h)) estao.Add(h);
        if (estao.SequenceEqual(querem)) return null;
        var ordem = new Dictionary<PecaDoPalco, IntPtr>();
        for (int i = 0; i < deCima.Count; i++) ordem[deCima[i]] = i == 0 ? IntPtr.Zero : querem[i - 1];
        return ordem;
    }

    void Empilhar()
    {
        if (NovaOrdem() is not { } ordem) return;
        // o dicionário nasce de cima para baixo: cada uma entra abaixo da que já foi posta
        foreach (var (p, depois) in ordem)
            Native.SetWindowPos(p.Handle, depois, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Põe a peça (o NOSSO HWND, com o mpv dentro) em outra janela, ocupando-a inteira. Se essa janela for destruída sem <see cref="Devolver"/>, a peça volta sozinha
    /// para o host, para o mpv não morrer junto.
    /// </summary>
    public void MoverPara(string id, Control novoPai)
    {
        if (_descartado || novoPai.IsDisposed || Criar(id) == IntPtr.Zero) return;
        var p = _pecas[id];
        p.SoltarPai();
        _ = novoPai.Handle;
        novoPai.Controls.Add(p); // o WinForms usa SetParent: o HWND não muda
        p.Entrar(novoPai, () => Devolver(id));
        p.Dock = DockStyle.Fill;
        p.BringToFront();
        p.Mostrada = true;
        p.Mostrar(true);
        AtualizarRegiao();
    }

    /// <summary>Traz a peça de volta para o host, no último lugar pedido. Peça que não saiu não muda.</summary>
    public void Devolver(string id)
    {
        if (_descartado || !_pecas.TryGetValue(id, out var p) || p.Fora == null) return;
        p.SoltarPai();
        p.Dock = DockStyle.None;
        Controls.Add(p);
        var q = _pedido.GetValueOrDefault(id);
        if (q?.Onde is { Width: > 0, Height: > 0 } onde) p.Bounds = onde;
        p.Mostrada = q is { Visivel: true, Onde: { Width: > 0, Height: > 0 } };
        p.Mostrar(p.Mostrada);
        Empilhar();
        AtualizarRegiao();
    }

    /// <summary>O retângulo da peça na tela (px físicos), para a janela seguida (ffplay); vale o pedido da página mesmo sem a peça criada. Vazio = id desconhecido.</summary>
    public Rectangle RetanguloNaTela(string id)
    {
        if (_pecas.TryGetValue(id, out var p) && p.IsHandleCreated && Native.GetWindowRect(p.Handle, out var r))
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        return _pedido.TryGetValue(id, out var q) && IsHandleCreated ? RectangleToScreen(q.Onde) : Rectangle.Empty;
    }

    void AtualizarRegiao()
    {
        var rects = _pecas.Values.Where(p => p.Fora == null && p.Mostrada).Select(p => p.Bounds).OrderBy(r => r.X).ThenBy(r => r.Y).ToArray();
        if (_naRegiao != null && rects.SequenceEqual(_naRegiao)) return;
        _naRegiao = rects;
        var nova = new Region(Rectangle.Empty);
        foreach (var r in rects) nova.Union(r);
        var antiga = Region;
        Region = nova;
        antiga?.Dispose();
    }

    void Emitir(string id, GestoDaPeca tipo, Point ponto, int roda = 0) => Gesto?.Invoke(id, tipo, ponto, roda);

    /// <summary>
    /// O DPI ou o tamanho do host mudou: o WinForms pode ter escalado os filhos e a região ficou na conta antiga. Refaz o último pedido (ainda em px do host: quem junta
    /// reaplica depois o convertido).
    /// </summary>
    void Reaplicar()
    {
        if (_descartado || IsDisposed) return;
        _naRegiao = null;
        Aplicar(_ultimo);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Reaplicar();
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_DPICHANGED_AFTERPARENT = 0x2E3;
        base.WndProc(ref m);
        // depois de o WinForms e os filhos tratarem a troca
        if (m.Msg == WM_DPICHANGED_AFTERPARENT && IsHandleCreated) BeginInvoke(Reaplicar);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_descartado)
        {
            // as que estão em outra janela não são filhas do host: sem isto sobrariam
            _descartado = true;
            Cancelar(null);
            foreach (var id in _pecas.Keys.ToArray()) Remover(id);
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>A janela de uma live: preta até o player desenhar nela, e quem recebe o mouse.</summary>
    sealed class PecaDoPalco : Control
    {
        const int WM_PARENTNOTIFY = 0x210, WM_CREATE = 0x1, WM_MOUSEWHEEL = 0x20A;

        readonly PalcoNativo _host;
        Point? _baixo;
        Point _ultimoPonto = new(int.MinValue, int.MinValue);
        long _moveuEm;
        bool _arrastando, _duplo;
        EventHandler? _paiDestruido;

        public string Id { get; }
        /// <summary>O estado que o host quer (o WinForms não sabe do SWP_HIDEWINDOW, então quem guarda é a peça).</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Mostrada { get; set; }
        /// <summary>A outra janela onde a peça está; nulo = no host.</summary>
        public Control? Fora { get; private set; }

        public PecaDoPalco(PalcoNativo host, string id)
        {
            _host = host;
            Id = id;
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = Theme.VideoMargin;
        }

        public void Mostrar(bool sim)
        {
            if (IsHandleCreated) Native.ShowWindow(Handle, sim ? SW_SHOWNA : SW_HIDE);
        }

        public void Entrar(Control pai, Action voltar)
        {
            Fora = pai;
            _paiDestruido = (_, _) => { if (!pai.RecreatingHandle) voltar(); };
            pai.HandleDestroyed += _paiDestruido;
        }

        public void SoltarPai()
        {
            if (Fora != null && _paiDestruido != null) Fora.HandleDestroyed -= _paiDestruido;
            _paiDestruido = null;
            Fora = null;
        }

        public List<IntPtr> FilhosDeOutroProcesso()
        {
            var achados = new List<IntPtr>();
            if (!IsHandleCreated) return achados;
            int eu = Environment.ProcessId;
            EnumChildWindows(Handle, (h, _) =>
            {
                Native.GetWindowThreadProcessId(h, out uint dono);
                if (dono != 0 && dono != eu) achados.Add(h);
                return true;
            }, IntPtr.Zero);
            return achados;
        }

        int _desabilitando, _deNovo;

        /// <summary>
        /// O player embutido não recebe clique nem tecla: o mouse cai na peça. Reaplicado porque o mpv pode recriar a janela dele. Fora da thread da tela: o
        /// <c>EnableWindow</c> manda mensagens ao processo do mpv e espera, e um mpv travado prenderia a interface (no máximo uma thread presa por peça).
        /// </summary>
        public void DesabilitarFilhos()
        {
            if (!IsHandleCreated) return;
            Volatile.Write(ref _deNovo, 1);
            if (Interlocked.CompareExchange(ref _desabilitando, 1, 0) != 0) return;
            var peca = Handle;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                do
                {
                    while (Interlocked.Exchange(ref _deNovo, 0) != 0)
                        EnumChildWindows(peca, (h, _) =>
                        {
                            if (IsWindowEnabled(h)) EnableWindow(h, false);
                            return true;
                        }, IntPtr.Zero);
                    Volatile.Write(ref _desabilitando, 0);
                }
                // um pedido que chegou entre o fim do laço e a liberação não se perde
                while (Volatile.Read(ref _deNovo) != 0 && Interlocked.CompareExchange(ref _desabilitando, 1, 0) == 0);
            });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Mostrada) Mostrar(false); // um handle recriado nasce visível
        }

        protected override void WndProc(ref Message m)
        {
            // depois que o filho terminou de nascer (o processo dele está esperando esta resposta)
            if (m.Msg == WM_PARENTNOTIFY && ((long)m.WParam & 0xFFFF) == WM_CREATE && IsHandleCreated) BeginInvoke(DesabilitarFilhos);
            if (m.Msg == WM_MOUSEWHEEL)
            {
                var tela = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                _host.Emitir(Id, GestoDaPeca.Roda, PointToClient(tela), (short)(((long)m.WParam >> 16) & 0xFFFF));
                m.Result = IntPtr.Zero;
                return; // sem repassar: o pai não rola junto
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _baixo = e.Location;
            _arrastando = false;
            _duplo = e.Clicks == 2;
            if (_duplo) _host.Emitir(Id, GestoDaPeca.DuploClique, e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Location == _ultimoPonto) return; // o Windows repete a posição quando as janelas mudam
            _ultimoPonto = e.Location;
            // sem olhar e.Button: _baixo só existe entre o apertar e o soltar (ou a perda da captura)
            if (_baixo is { } de && !_arrastando && !_duplo
                && (Math.Abs(e.X - de.X) > SystemInformation.DragSize.Width / 2 || Math.Abs(e.Y - de.Y) > SystemInformation.DragSize.Height / 2))
            {
                _arrastando = true;
                _host.Emitir(Id, GestoDaPeca.ArrastoComeco, de);
            }
            long agora = Environment.TickCount64;
            if (agora - _moveuEm < IntervaloDoMoveuMs) return;
            _moveuEm = agora;
            _host.Emitir(Id, GestoDaPeca.Moveu, e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) { _host.Emitir(Id, GestoDaPeca.Menu, e.Location); return; }
            if (e.Button != MouseButtons.Left || _baixo == null) return;
            bool arrastou = _arrastando, duplo = _duplo;
            _baixo = null; _arrastando = false; _duplo = false;
            if (arrastou) _host.Emitir(Id, GestoDaPeca.ArrastoFim, _host.PointToClient(PointToScreen(e.Location)));
            else if (!duplo && ClientRectangle.Contains(e.Location)) _host.Emitir(Id, GestoDaPeca.Clique, e.Location); // soltar fora desiste, como na página
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            // o botão foi tomado (Alt+Tab, outra janela) sem o soltar: esquece; um arrasto em curso termina sem alvo, para a página não ficar presa nele
            bool arrastava = _arrastando;
            _baixo = null; _arrastando = false; _duplo = false;
            if (arrastava) _host.Emitir(Id, GestoDaPeca.ArrastoFim, new Point(-1, -1));
        }
    }

    const uint SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    const uint GW_HWNDNEXT = 2, GW_CHILD = 5;
    const int SW_HIDE = 0, SW_SHOWNA = 8;
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int n);
    [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr lote, IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr lote);
    const uint SMTO_ABORTIFHUNG = 0x2;
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint prazoMs, out IntPtr resposta);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint qual);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr pai, EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr h, bool ligar);
}
