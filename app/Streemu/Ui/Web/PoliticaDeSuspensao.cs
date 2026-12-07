using Microsoft.Web.WebView2.Core;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que a política de suspensão precisa de um navegador (a WebView2 de verdade em <see cref="AlvoWebView2"/>; um falso nos testes).</summary>
internal interface IAlvoDaSuspensao
{
    /// <summary>Memória baixa (<c>true</c>) ou normal (<c>false</c>): <c>MemoryUsageTargetLevel</c>.</summary>
    void DefinirMemoriaBaixa(bool baixa);
    /// <summary>Suspende o navegador (<c>TrySuspendAsync</c>; só funciona com ele escondido). Devolve se ficou suspenso.</summary>
    Task<bool> SuspenderAsync();
    /// <summary>Volta do suspenso (<c>Resume</c>).</summary>
    void Retomar();
}

/// <summary>
/// A política única de suspensão da WebView2 (spec 048, 3.3): janela minimizada ou escondida na bandeja, e depois de uns 5 s sem ninguém olhando, o navegador é suspenso (CPU zerada, medida
/// da F0) e a memória vai para o nível baixo; ao voltar, <c>Resume</c> e nível normal. Uma volta antes do prazo cancela a suspensão; uma volta durante a suspensão desfaz o que ela fez.
/// Vale para a casca web (F2); no modo WinForms o aquecimento de 45 s da insígnia (<c>InsigniaInterativa</c>) continua como era. Não lança: falha do navegador vai ao log e a página segue como estava.
/// Chame <see cref="AoEsconder"/> e <see cref="AoMostrar"/> na thread da tela, quando a visibilidade mudar.
/// </summary>
internal sealed class PoliticaDeSuspensao : IDisposable
{
    public static readonly TimeSpan EsperaPadrao = TimeSpan.FromSeconds(5);

    readonly IAlvoDaSuspensao _alvo;
    readonly TimeSpan _espera;
    readonly Func<TimeSpan, Action, IDisposable> _agendar;
    IDisposable? _prazo;
    int _geracao;
    bool _escondida, _suspensa, _descartada;

    /// <param name="agendar">Chama a ação uma vez depois do prazo e devolve quem a cancela. Por padrão, um relógio que volta para a thread da tela; os testes passam um relógio de mentira.</param>
    public PoliticaDeSuspensao(IAlvoDaSuspensao alvo, TimeSpan? espera = null, Func<TimeSpan, Action, IDisposable>? agendar = null)
    {
        _alvo = alvo;
        _espera = espera ?? EsperaPadrao;
        _agendar = agendar ?? RelogioNaThreadAtual();
    }

    /// <summary>A página está escondida (minimizada, na bandeja) e continua assim.</summary>
    public bool Escondida => _escondida;
    /// <summary>O navegador está suspenso agora.</summary>
    public bool Suspensa => _suspensa;

    /// <summary>Ninguém está olhando a página: começa a contar o prazo. Chamar de novo com ela já escondida não reinicia a contagem.</summary>
    public void AoEsconder()
    {
        if (_descartada || _escondida) return;
        _escondida = true;
        int geracao = ++_geracao;
        _prazo = _agendar(_espera, () => _ = SuspenderAsync(geracao));
    }

    /// <summary>A página voltou à vista: cancela o prazo e, se já suspendeu, retoma e volta a memória ao normal.</summary>
    public void AoMostrar()
    {
        if (_descartada || !_escondida) return;
        _escondida = false;
        _geracao++;
        _prazo?.Dispose(); _prazo = null;
        if (_suspensa) Retomar();
    }

    async Task SuspenderAsync(int geracao)
    {
        if (_descartada || geracao != _geracao || !_escondida) return;
        try
        {
            _alvo.DefinirMemoriaBaixa(true);
            bool ok = await _alvo.SuspenderAsync();
            _suspensa = ok;
            if (!ok) _alvo.DefinirMemoriaBaixa(false); // não suspendeu (o navegador estava visível ou ocupado): não fica com a memória baixa à toa
            if (ok && (_descartada || geracao != _geracao || !_escondida)) Retomar(); // a página voltou enquanto o navegador suspendia: desfaz
        }
        catch (Exception e)
        {
            Log.Info($"Web: a suspensão não valeu ({e.GetType().Name}).");
            _suspensa = false;
            try { _alvo.DefinirMemoriaBaixa(false); } catch (Exception) { /* o navegador já caiu */ }
        }
    }

    void Retomar()
    {
        _suspensa = false;
        try { _alvo.Retomar(); _alvo.DefinirMemoriaBaixa(false); }
        catch (Exception e) { Log.Info($"Web: a retomada não valeu ({e.GetType().Name})."); }
    }

    public void Dispose()
    {
        if (_descartada) return;
        _descartada = true;
        _prazo?.Dispose(); _prazo = null;
    }

    static Func<TimeSpan, Action, IDisposable> RelogioNaThreadAtual()
    {
        var contexto = SynchronizationContext.Current;
        return (espera, acao) => new System.Threading.Timer(_ =>
        {
            if (contexto != null) contexto.Post(_ => acao(), null); else acao();
        }, null, espera, Timeout.InfiniteTimeSpan);
    }
}

/// <summary>A <see cref="IAlvoDaSuspensao"/> de verdade: o <see cref="CoreWebView2"/> de uma página. Só funciona com o controle escondido (<c>Visible = false</c>: <c>IsVisible</c> falso).</summary>
internal sealed class AlvoWebView2 : IAlvoDaSuspensao
{
    readonly CoreWebView2 _web;
    public AlvoWebView2(CoreWebView2 web) => _web = web;

    public void DefinirMemoriaBaixa(bool baixa) =>
        _web.MemoryUsageTargetLevel = baixa ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;

    public Task<bool> SuspenderAsync() => _web.TrySuspendAsync();

    public void Retomar() => _web.Resume();
}
