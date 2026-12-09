using System.Globalization;

namespace Streemu.Media;

/// <summary>O que o túnel da ligação diz agora: totais desde que ele abriu (a conta da janela de 2 s é a diferença entre duas leituras).</summary>
public readonly record struct LeituraDeRede(bool Conectado, long BytesRecebidos, long PacotesRecebidos, long PacotesPerdidos, double RttMs);

/// <summary>
/// A leitura de rede mais o que o player de quem assiste diz: rodando, já mostrou vídeo e quantos pacotes o SRT desistiu de esperar (total).
/// <paramref name="PlayerTravado"/>/<paramref name="PlayerDesistiu"/>: o que a <see cref="VigiaDoPlayer"/> concluiu (a imagem travou no PC com a rede limpa; recuperando / desistiu).
/// </summary>
public readonly record struct LeituraDeQualidade(LeituraDeRede Rede, bool PlayerAtivo, bool VideoVisto, long Descartados, bool PlayerTravado = false, bool PlayerDesistiu = false);

/// <summary>
/// O aviso de qualidade de UMA live vista por este app (rede ruim ou ligação reconectando): monta a amostra de 2 s a partir de duas leituras dos totais,
/// entrega ao <see cref="AvaliadorDeQualidade"/> (o mesmo do app Android; aqui só valem Rede, Reconectando e, vindo da <see cref="VigiaDoPlayer"/>, Aparelho) e avisa quando o que a tela mostra muda.
/// Cada live tem o seu: nunca divida um com outra ligação. Só informa; não mexe na transmissão. Não conhece janela nem relógio: quem chama
/// (<c>PlayerOverlay</c>) lê as fontes a cada ~2 s e chama <see cref="Passo"/>.
/// Uso: <c>q.Mudou += r =&gt; pilula.Present(r); q.Passo(leitura, 2.0);</c>
/// </summary>
public sealed class QualidadeDaLive
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    readonly AvaliadorDeQualidade _avaliador = new(somenteRede: true);
    readonly Action<string> _log;
    readonly string _rotulo;
    LeituraDeQualidade? _anterior;
    (EstadoDoAviso Estado, CausaDaQualidade Causa, string Frase) _exibido = (EstadoDoAviso.Bom, CausaDaQualidade.Nenhuma, "");
    double _perdaPct;
    long _descartadosNaJanela;

    /// <param name="log">Recebe uma linha só quando o estado exibido muda (nunca uma por amostra). Sem IP nem nome de pessoa.</param>
    /// <param name="rotulo">Identifica a ligação no log (o id da sessão, que já vai na telemetria); vazio = não aparece.</param>
    public QualidadeDaLive(Action<string> log, string rotulo = "") { _log = log; _rotulo = rotulo; }

    /// <summary>O estado exibido mudou (Bom, Alerta, Ruim, Recolhido ou Normalizado, ou a causa de um aviso visível).</summary>
    public event Action<ResultadoDaQualidade>? Mudou;

    public ResultadoDaQualidade Atual => _avaliador.Atual;

    /// <summary>
    /// Uma leitura nova, <paramref name="segundos"/> depois da anterior. Sem player rodando e com vídeo à vista, esquece tudo (o player reabriu ou fechou: vale
    /// de novo a espera dos primeiros 4 s). A primeira leitura com vídeo só marca o ponto de partida; os totais que voltam atrás (túnel novo) fazem o mesmo.
    /// </summary>
    public void Passo(in LeituraDeQualidade leitura, double segundos)
    {
        if (!leitura.PlayerAtivo || !leitura.VideoVisto)
        {
            if (_anterior != null) { _anterior = null; _avaliador.Reiniciar(); Publicar(); }
            return;
        }
        var antes = _anterior;
        _anterior = leitura;
        if (antes is not { } a) return;
        long bytes = leitura.Rede.BytesRecebidos - a.Rede.BytesRecebidos, recebidos = leitura.Rede.PacotesRecebidos - a.Rede.PacotesRecebidos;
        long perdidos = leitura.Rede.PacotesPerdidos - a.Rede.PacotesPerdidos, descartados = leitura.Descartados - a.Descartados;
        if (bytes < 0 || recebidos < 0 || perdidos < 0 || descartados < 0) { _avaliador.Reiniciar(); Publicar(); return; }
        long total = recebidos + perdidos;
        (_perdaPct, _descartadosNaJanela) = (total == 0 ? 0 : 100.0 * perdidos / total, descartados);
        _avaliador.Avaliar(new AmostraDeQualidade(
            Conectado: leitura.Rede.Conectado, SrtAberto: true, PrimeiroVideoVisto: true, BytesNoIntervalo: bytes,
            SrtRecebidos: recebidos, SrtPerdidos: perdidos, SrtDescartados: descartados, BuracosNoIntervalo: 0, RttMs: Math.Max(0, leitura.Rede.RttMs),
            EntreguesPorS: 0, MostradosPorS: 0, FpsDaLive: 0, RcvbufErrosNoIntervalo: 0, FilaCheiaAumentou: false, Termico: "", Segundos: segundos,
            PlayerTravado: leitura.PlayerTravado, PlayerDesistiu: leitura.PlayerDesistiu));
        Publicar();
    }

    static bool Visivel(EstadoDoAviso e) => e is EstadoDoAviso.Alerta or EstadoDoAviso.Ruim or EstadoDoAviso.Normalizado;

    void Publicar()
    {
        var r = _avaliador.Atual;
        // a causa só conta enquanto o aviso está à vista: recolhido e Bom são "nada na tela" e não mudam por causa do diagnóstico guardado
        // a frase entra na chave: "recuperando" e "feche e abra de novo" são a mesma causa (Aparelho) com textos diferentes
        var chave = (r.Estado, Visivel(r.Estado) ? r.Causa : CausaDaQualidade.Nenhuma, Visivel(r.Estado) ? r.Frase : "");
        if (chave == _exibido) return;
        _exibido = chave;
        _log(Linha(r));
        Mudou?.Invoke(r);
    }

    /// <summary>A linha do log, ex.: <c>Aviso de qualidade: Ruim (Rede): Rede instável: partes da imagem chegam atrasadas (perda 3,1%, descartados 12, ligação abc)</c>.</summary>
    string Linha(ResultadoDaQualidade r)
    {
        string fim = $"perda {_perdaPct.ToString("0.0", Br)}%, descartados {_descartadosNaJanela}" + (_rotulo.Length > 0 ? $", ligação {_rotulo}" : "");
        return r.Estado switch
        {
            EstadoDoAviso.Alerta or EstadoDoAviso.Ruim => $"Aviso de qualidade: {(r.Estado == EstadoDoAviso.Ruim ? "Ruim" : "Alerta")} ({NomeDaCausa(r.Causa)}): {r.Frase} ({fim})",
            EstadoDoAviso.Recolhido => $"Aviso de qualidade: recolhido depois de 30 s no mesmo estado ({NomeDaCausa(r.Causa)}; {fim})",
            EstadoDoAviso.Normalizado => $"Aviso de qualidade: {r.Frase} (o problema durou {_avaliador.DuracaoDoEpisodioS.ToString("0", Br)} s; {fim})",
            _ => $"Aviso de qualidade: Bom ({fim})",
        };
    }

    static string NomeDaCausa(CausaDaQualidade c) => c switch { CausaDaQualidade.Rede => "Rede", CausaDaQualidade.Reconectando => "Reconectando", CausaDaQualidade.Aparelho => "Aparelho", _ => "?" };
}
