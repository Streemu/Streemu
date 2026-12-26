namespace Streemu.Ui.Web;

/// <summary>O que a conferência da página diz quando o prazo do <c>barra.pronta</c> vence.</summary>
internal enum SondagemDaBarra
{
    /// <summary>O navegador dá a página por escondida (coberta por um jogo, por exemplo): ela espera para avisar (<c>web/src/barra-quadros.ts</c>).</summary>
    Escondida,
    /// <summary>A página se diz visível e não avisou, ou nem o script respondeu.</summary>
    Ruim,
}

/// <summary>
/// Quando desistir da barra web que carregou e nunca mandou <c>barra.pronta</c>. Sem WinForms: o relógio e o resultado da conferência entram por parâmetro.
/// Uma conferência ruim sozinha não basta (com o jogo pesando a CPU ou a janela recém-descoberta, a página ainda não desenhou os dois quadros): são duas seguidas,
/// separadas por um intervalo à vista. Só conta o tempo à vista, aos pedaços (o PC que dormiu não gasta o prazo), e sair de vista recomeça do zero.
/// </summary>
internal sealed class PrazoDaBarraPronta(int prazoMs = 10_000, int entreConferenciasMs = 2_000)
{
    const int PassoMaximoMs = 500;
    long _ultimo;
    int _esperaMs, _ruins;
    bool _conferindo;

    public void Iniciar(long agora)
    {
        _ultimo = agora;
        Zerar();
    }

    /// <summary>Um tique do relógio. Verdadeiro = hora de conferir a página (e informar o resultado por <see cref="Conferiu"/>).</summary>
    public bool Tique(long agora, bool aVista)
    {
        long passo = agora - _ultimo;
        _ultimo = agora;
        if (!aVista) { Zerar(); return false; }
        if (_conferindo) return false;
        _esperaMs += (int)Math.Clamp(passo, 0, PassoMaximoMs);
        if (_esperaMs < (_ruins == 0 ? prazoMs : entreConferenciasMs)) return false;
        return _conferindo = true;
    }

    /// <summary>O resultado da conferência pedida. Verdadeiro = desistir da barra web.</summary>
    public bool Conferiu(SondagemDaBarra resultado)
    {
        if (!_conferindo) return false; // a janela saiu de vista no meio da conferência: o resultado é velho
        if (resultado == SondagemDaBarra.Escondida) { Zerar(); return false; }
        _conferindo = false;
        _esperaMs = 0;
        return ++_ruins >= 2;
    }

    void Zerar()
    {
        _esperaMs = _ruins = 0;
        _conferindo = false;
    }
}
