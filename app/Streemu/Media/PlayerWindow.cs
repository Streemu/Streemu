using System.Drawing;
using System.Runtime.InteropServices;
using Streemu.Util;

namespace Streemu.Media;

/// <summary>
/// A janela do ffplay vista de fora: onde está, e como movê-la ou deixá-la no topo.
/// O ffplay desenha com a placa e não aceita ser filho de outra janela (spike de 2026-11-06: a imagem sai
/// fora da janela hospedeira), então os controles do Streemu ficam em outra janela que acompanha esta.
///
/// Redimensionar por fora só escala a imagem se o ffplay foi aberto SEM -noborder (spike de 2026-11-07; com -noborder a
/// janela muda de tamanho mas a imagem fica cortada, medido em 2026-11-06). A moldura sai depois, por estilo (<see cref="SetFrame"/>).
/// Uso: <c>viewer.Window.MoveTo(new Point(1600, 800)); viewer.Window.SetTopMost(true);</c>
/// <para>
/// <b>Modo hospedado</b> (<see cref="Hospedar"/>): o mpv está dentro de uma janela-filha NOSSA (a peça do palco). A "janela do player" passa a ser a peça: nada de procurar
/// janela de topo por PID, minimizada vem da raiz (<c>GA_ROOT</c>; num filho o <c>IsIconic</c> é sempre falso), escondida vem da visibilidade da peça com os ancestrais,
/// e mover, emoldurar, ter dono ou ficar no topo não se aplicam (quem manda na geometria é o palco).
/// </para>
/// </summary>
public sealed class PlayerWindow
{
    readonly Func<int?> _processId;
    IntPtr _hwnd;

    // zero = janela própria; lido também da thread do stdout do player (a vigia): IntPtr, escrita atômica
    IntPtr _peca;

    public PlayerWindow(Func<int?> processId) => _processId = processId;

    /// <summary>Liga o modo hospedado na peça dada; zero volta à janela própria do player.</summary>
    public void Hospedar(IntPtr peca)
    {
        _peca = peca;
        if (peca != IntPtr.Zero) _hwnd = IntPtr.Zero; // o cache da janela própria não vale mais
    }

    /// <summary>O player está dentro de uma peça nossa.</summary>
    public bool Hospedada => _peca != IntPtr.Zero;

    /// <summary>Retângulo da janela em pixels de tela, ou falso se o ffplay ainda não abriu a janela.</summary>
    public bool TryGetBounds(out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        var hwnd = Resolve();
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return false;
        bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        return true;
    }

    /// <summary>Área do vídeo (sem barra de título nem borda) em pixels de tela.</summary>
    public bool TryGetClientBounds(out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        var hwnd = Resolve();
        var origin = new Native.POINT();
        if (hwnd == IntPtr.Zero || !Native.GetClientRect(hwnd, out var r) || !Native.ClientToScreen(hwnd, ref origin)) return false;
        bounds = new Rectangle(origin.X, origin.Y, r.Width, r.Height);
        return true;
    }

    /// <summary>Janela atual do ffplay (zero se ainda não abriu), para outra janela do app se tornar "dona" dela.</summary>
    public IntPtr Handle => Resolve();

    public bool IsMinimized => Resolve() is var h && h != IntPtr.Zero && Native.IsIconic(Hospedada ? Raiz(h) : h);

    /// <summary>
    /// O ffplay está escondido? Minimizar o app esconde (não minimiza) o ffplay, que é filho da janela principal; as posições que o palco guarda continuam
    /// válidas, e sem esta checagem a barra e o cabeçalho eram reabertos sozinhos, flutuando sobre a área de trabalho sem vídeo.
    /// </summary>
    /// <remarks>
    /// Hospedado vale a visibilidade do PAI da peça (o host ou a janela pequena) e dos ancestrais, não a da própria peça: o palco a esconde enquanto abre ou conserta, e isso não é
    /// "janela fora" (a vigia e o conserto ficariam parados para sempre). Quem tira o vídeo da vista avisa por <see cref="Viewer.ForaDeVista"/>.
    /// </remarks>
    public bool IsHidden => Resolve() is var h && h != IntPtr.Zero && !Native.IsWindowVisible(Hospedada ? GetParent(h) : h);

    /// <summary>
    /// Aperta uma tecla no ffplay (ex.: F alterna a tela cheia). Posta a mensagem direto na janela dele: não precisa de foco,
    /// e `keybd_event` com foco NÃO funcionou (medido em 2026-11-06: 1302 → 1920 com PostMessage; sem efeito com foco + keybd_event).
    /// Recebe o código de tecla virtual (VK_*) como int, não o <c>Keys</c> do WinForms, para o Media não depender do WinForms.
    /// Uso: <c>viewer.Window.PressKey((int)Keys.F);</c>
    /// </summary>
    public void PressKey(int virtualKey)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return; // o mpv hospedado não lê teclado; quem trata as teclas é o palco
        uint scan = Native.MapVirtualKey((uint)virtualKey, Native.MAPVK_VK_TO_VSC);
        Native.PostMessage(hwnd, Native.WM_KEYDOWN, (IntPtr)virtualKey, (IntPtr)(1 | (scan << 16)));
        Native.PostMessage(hwnd, Native.WM_KEYUP, (IntPtr)virtualKey, (IntPtr)(1 | (scan << 16) | (1 << 30) | (1u << 31)));
    }

    /// <summary>A janela do ffplay ainda tem título e borda do Windows? (Sai da tela cheia do ffplay com moldura de volta.)</summary>
    public bool HasFrame => !Hospedada && Resolve() is var h && h != IntPtr.Zero && (Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64() & 0xC00000L) != 0;

    /// <summary>
    /// Tira (ou devolve) a moldura da janela já aberta. O ffplay aberto SEM -noborder escala a imagem quando o tamanho muda por fora
    /// mesmo depois disso (spike de 2026-11-07, spec 006); com -noborder a janela não aceita mudar de tamanho.
    /// Uso: <c>viewer.Window.SetFrame(false); viewer.Window.SetBounds(new Rectangle(1400, 780, 480, 270));</c>
    /// </summary>
    public void SetFrame(bool on, bool seguida = false)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        long style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        style = on ? style | Native.WS_FRAME_BITS : style & ~Native.WS_FRAME_BITS;
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (IntPtr)style);
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED | (seguida ? DaSeguida : 0));
    }

    /// <summary>
    /// Os pedidos de posição, ordem e visibilidade da janela seguida do palco da casca (chamados pela tela a cada passo): entram na fila da janela do player, sem a tela esperar um player lento, e não
    /// arrastam a dona. Sem o <c>SWP_NOOWNERZORDER</c>, mostrar ou tirar do TopMost uma janela com dona sobe o app inteiro por cima de outro programa (medido em 2026-12-24, DESCOBERTAS).
    /// Trocar a dona, a moldura ou o estilo (<c>SetWindowLongPtr</c>) ainda espera o outro processo, mas só quando algo muda.
    /// </summary>
    internal const uint DaSeguida = Native.SWP_ASYNCWINDOWPOS | 0x200 /* SWP_NOOWNERZORDER */;

    /// <summary>Mostra ou esconde a janela seguida sem ativar e sem mudar a ordem.</summary>
    public void Mostrar(bool sim)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | (sim ? 0x40u /* SHOWWINDOW */ : 0x80u /* HIDEWINDOW */) | DaSeguida);
    }

    /// <summary>Desfaz o minimizar feito por fora (outro programa, atalho do Windows), sem ativar e sem esperar o player.</summary>
    public void DesfazerMinimizar()
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero || !Native.IsIconic(hwnd)) return;
        Native.ShowWindowAsync(hwnd, Native.SW_SHOWNOACTIVATE);
    }

    /// <summary>
    /// O mouse atravessa a janela própria e cai no que está embaixo dela (a peça do palco, que trata os gestos), e a janela deixa de tomar o foco. Entre processos o
    /// <c>WS_EX_TRANSPARENT</c> só vale junto de <c>WS_EX_LAYERED</c>; opaca (alfa 255) a imagem não muda. Repetir é barato: só mexe se o estilo faltar.
    /// </summary>
    public void DeixarOMousePassar()
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        const long Camada = 0x80000 /* LAYERED */, Atravessa = Camada | 0x20 /* TRANSPARENT */ | 0x08000000 /* NOACTIVATE */;
        long estilo = Native.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        if ((estilo & Atravessa) == Atravessa) return;
        Native.SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)(estilo | Atravessa));
        // LAYERED sem os atributos deixa a janela invisível: se o Windows recusar, sai o LAYERED e o passo seguinte tenta de novo
        if (!SetLayeredWindowAttributes(hwnd, 0, 255, 0x2 /* LWA_ALPHA */)) Native.SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)((estilo | Atravessa) & ~Camada));
    }

    const int GwlExStyle = -20;
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint cor, byte alfa, uint flags);

    /// <summary>Move e redimensiona sem esperar a janela responder (síncrono custa ~38 ms por janela; assíncrono ~0,3 ms).</summary>
    public void SetBounds(Rectangle bounds)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
    }

    /// <summary>
    /// Faz a janela do ffplay DEPENDENTE de outra (some, minimiza e fica sempre por cima dela). Zero solta o vínculo. É o mesmo truque que a barra de
    /// controles já usa com o ffplay (o ffplay não aceita ser filho, spec 002).
    /// </summary>
    public void SetOwner(IntPtr owner)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        Native.SetWindowLongPtr(hwnd, Native.GWLP_HWNDPARENT, owner);
    }

    public void MoveTo(Point topLeft)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, topLeft.X, topLeft.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <remarks><paramref name="seguida"/>: ver <see cref="DaSeguida"/>.</remarks>
    public void SetTopMost(bool on, bool seguida = false)
    {
        var hwnd = Resolve();
        if (Hospedada || hwnd == IntPtr.Zero) return;
        var after = on ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST;
        Native.SetWindowPos(hwnd, after, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | (seguida ? DaSeguida : 0));
    }

    // Se o player cair para a CPU o Viewer abre outro ffplay (outro PID e outra janela): por isso a janela é
    // reencontrada sempre que a antiga some, e não guardada para sempre.
    // Chamado também da thread do stdout/stderr do player (a vigia): só Win32 sobre a janela de outro processo, sem Control e sem trava. O cache é um IntPtr (escrita atômica),
    // lido uma vez numa local. Só se acha janela à vista: quem enumerou antes e não achou nada não pode apagar o que outra thread achou (e a tela já escondeu), senão a janela
    // escondida nunca mais seria encontrada. Por isso zero nunca é gravado; o valor velho é conferido a cada leitura.
    IntPtr Resolve()
    {
        // hospedado: a peça, enquanto o processo do player vive (igual à janela própria, que some com ele)
        var peca = _peca;
        if (peca != IntPtr.Zero) return _processId() != null && Native.IsWindow(peca) ? peca : IntPtr.Zero;
        var atual = _hwnd;
        if (atual != IntPtr.Zero && Native.IsWindow(atual) && OwnerIs(atual, _processId())) return atual;
        var achada = _processId() is int pid ? FindVisibleWindowOf(pid) : IntPtr.Zero;
        if (achada != IntPtr.Zero) return _hwnd = achada;
        var outra = _hwnd;
        return outra != IntPtr.Zero && Native.IsWindow(outra) && OwnerIs(outra, _processId()) ? outra : IntPtr.Zero;
    }

    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hWnd);
    const uint GA_ROOT = 2;

    static IntPtr Raiz(IntPtr hwnd) => hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_ROOT);

    static bool OwnerIs(IntPtr hwnd, int? pid)
    {
        Native.GetWindowThreadProcessId(hwnd, out uint owner);
        return pid != null && owner == pid;
    }

    static IntPtr FindVisibleWindowOf(int pid)
    {
        IntPtr found = IntPtr.Zero;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || !OwnerIs(h, pid)) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }
}
