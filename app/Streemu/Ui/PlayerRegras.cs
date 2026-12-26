using Streemu.Media;

namespace Streemu.Ui;

// Regras do player que moravam dentro do PlayerOverlay, do PlayerInput e do PlayerStage, sem controle nenhum: o palco de sempre e o da casca web (Ui/Web/PalcoWeb.cs) usam as mesmas, para a regra não se duplicar.

/// <summary>A frase de um vídeo que ainda não mostrou imagem.</summary>
public static class EsperaDaImagem
{
    /// <summary>Sem o primeiro quadro depois disto, a frase de espera vira o motivo provável e o que fazer (a prévia sai em 1 a 2 s; a conexão com um amigo pode levar mais).</summary>
    public static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);

    public const string Direct3D = "Ajustando o player para a sua placa de vídeo...";

    public static string Frase(string quem, bool previa, bool atrasada) =>
        previa
            ? (atrasada ? "A prévia não chegou. A live pode ter pausado ou o encoder travou: feche a prévia e abra de novo." : "Abrindo sua prévia...")
            : quem.Length == 0
                ? (atrasada ? "A imagem não chegou. A live pode ter pausado ou a conexão caiu: feche e abra de novo." : "Abrindo a live...")
                : (atrasada ? $"A imagem de {quem} não chegou. A live pode ter pausado ou a conexão caiu: feche e abra de novo." : $"Abrindo a live de {quem}...");
}

/// <summary>O que o botão de conserto diz agora (dica e nome acessível no palco de sempre; a frase na barra da casca).</summary>
public static class ConsertoNaTela
{
    public const string Dica = "Travou? Tentar consertar";

    public static string Frase(bool ativo, ResultadoDoConserto? resultado, long desdeMs, VisaoDoHost host)
    {
        if (ativo) return resultado == ResultadoDoConserto.CedoDemais && desdeMs < ConsertoManual.MensagemMs ? ConsertoManual.Mensagem(ResultadoDoConserto.CedoDemais) : ConsertoManual.MensagemConsertando; // clique recusado com a chave girando: a dica avisa por 3 s e volta
        if (host.Frase != null) return host.Frase; // a resposta do host (fase B) só vai na dica e no nome acessível, nunca como texto na barra
        return resultado is { } r && r != ResultadoDoConserto.Interrompido && desdeMs < ConsertoManual.MensagemMs ? ConsertoManual.Mensagem(r) : Dica;
    }
}

/// <summary>A amostra de 2 s do aviso de qualidade de UMA live: o túnel da ligação dela e o player dela. O <see cref="Avaliador"/> diz quando o que a tela mostra muda.</summary>
public sealed class MedidorDaLive
{
    /// <summary>De quanto em quanto tempo a qualidade da live é amostrada (a janela das contas do <see cref="AvaliadorDeQualidade"/>: 2 s, como no Android).</summary>
    public const int AmostraMs = 2000;

    readonly Viewer _viewer;
    readonly Func<string> _qualidade;
    readonly Func<LeituraDeRede> _rede;
    long _em;

    public QualidadeDaLive Avaliador { get; }

    /// <param name="qualidade">A qualidade anunciada pela live ("1080p 60 FPS"): o plano B da vigia do player quando o mpv não mede o fps do fluxo.</param>
    public MedidorDaLive(Viewer viewer, Func<string> qualidade, Func<LeituraDeRede> rede, Action<string> log, string rotulo)
    {
        _viewer = viewer; _qualidade = qualidade; _rede = rede;
        Avaliador = new QualidadeDaLive(log, rotulo);
        _em = Environment.TickCount64;
    }

    /// <summary>Há quanto tempo foi a última amostra.</summary>
    public long DesdeMs => Environment.TickCount64 - _em;

    /// <summary>Uma amostra. Reabrir o player (janela pequena, volta para a CPU) zera o avaliador, que só volta a medir quando a imagem volta.</summary>
    public void Amostrar()
    {
        long agora = Environment.TickCount64;
        double segundos = Math.Clamp((agora - _em) / 1000.0, 0.5, 10);
        _em = agora;
        _viewer.FpsAnunciado = PlayerPorFps.FpsDaQualidade(_qualidade());
        Avaliador.Passo(new LeituraDeQualidade(_rede(), _viewer.Running && !_viewer.Reopening, _viewer.VideoSeen, _viewer.SrtDiscarded,
            _viewer.PlayerTravado, _viewer.PlayerDesistiu), segundos);
    }
}

/// <summary>A roda do mouse sobre um vídeo muda o volume: 5% por dente (as rodas de alta resolução mandam frações: acumula) e subir tira do mudo.</summary>
public sealed class RodaDoVolume
{
    public const int Passo = 5;
    const int Dente = 120;
    int _resto;

    /// <summary>Soma o delta do Windows e devolve quantos dentes inteiros saíram agora (negativo = para baixo).</summary>
    public int Acumular(int delta)
    {
        _resto += delta;
        int dentes = _resto / Dente;
        _resto -= dentes * Dente;
        return dentes;
    }

    public void Zerar() => _resto = 0;

    public static void Aplicar(PlayerAudio audio, int dentes)
    {
        audio.SetPercent(Math.Clamp(audio.Percent + dentes * Passo, 0, 100));
        if (dentes > 0 && audio.Muted && audio.Percent > 0) audio.SetMuted(false); // como arrastar o controle de volume
    }

    /// <summary>O volume escolhido num controle (arrastar): desmuta, como no Discord.</summary>
    public static void Escolher(PlayerAudio audio, int porcento)
    {
        audio.SetPercent(porcento);
        if (audio.Muted && porcento > 0) audio.SetMuted(false);
    }
}

/// <summary>A janela pequena de uma live (plano 002, T5): onde abrir, quando dá e o que lembrar.</summary>
public static class JanelaPequenaRegra
{
    /// <summary>Com várias streams o palco manda no tamanho de cada uma (voltar ao normal sempre dá).</summary>
    public static bool PodeAlternar(bool pequena, int lives) => pequena || lives < 2;

    public static Rectangle Alvo(Rectangle? salvo, IEnumerable<Rectangle> areas, Point cursor, double escala, double? proporcao)
    {
        var alvo = MiniPlayerPlacement.Choose(salvo, areas, cursor, escala);
        return proporcao is { } p ? MiniPlayerPlacement.MatchAspect(alvo, p) : alvo;
    }

    /// <summary>Guarda a posição, a não ser que ela cubra a tela (em tela cheia não há o que lembrar).</summary>
    public static void Lembrar(IMiniPlayerStore? onde, Rectangle posicao, IEnumerable<Rectangle> areas)
    {
        if (onde == null || MiniPlayerPlacement.LooksFullscreen(posicao, areas)) return;
        onde.Save(posicao);
    }
}
