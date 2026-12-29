using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.ReacoesNaTela;

/// <summary>
/// As imagens dos emotes para o cartão: a arte embutida dos da reserva e, dos outros, o que o <see cref="ServicoDeEmotes"/> já tem. Só na thread da tela; quem pede não descarta nem guarda para o próximo desenho.
/// Nulo = ainda não chegou (o cartão mostra o código). Nada aqui lança nem leva nome de emote ao log.
/// </summary>
internal static class ImagensDosEmotes
{
    /// <summary>Abaixo disso vai o arquivo "-pequeno" (96 px), de traços mais grossos: reduzido do grande, o contorno some.</summary>
    const int LadoDoGrande = 56;
    const long TetoDasTiras = 32 << 20, TiraParadaMs = 15_000;
    const int TetoDosDoServidor = 200;

    sealed class NaMemoria(Task<Bitmap> pronta) { public readonly Task<Bitmap> Pronta = pronta; public long Usada; public bool Falhou; }

    static readonly Dictionary<string, Bitmap> _cache = [];
    static readonly Dictionary<(string Id, ParteDoEmote Parte), NaMemoria> _doServidor = [];
    static readonly Dictionary<(string Id, int Lado), NaMemoria> _tiras = [];
    static readonly Dictionary<string, string> _reserva = EmotesDaReserva.Lista.ToDictionary(e => e.Id, e => e.Nome, StringComparer.Ordinal);

    /// <summary>Quem busca o catálogo e as imagens; até o app saber qual é o servidor, só o que veio no app.</summary>
    public static ServicoDeEmotes Servico { get; set; } = new(null, null, ArteDaReserva);
    /// <summary>Quem resolve um código agora.</summary>
    public static IResolvedorDeEmotes Emotes => Servico.Conjunto;
    /// <summary>Sobe a cada catálogo ou imagem nova: cartão com emote desenhado antes disso é refeito.</summary>
    public static int Versao { get; private set; }
    public static event Action? Mudaram;

    /// <summary>Do <see cref="ServicoDeEmotes.Mudou"/>, já na thread da tela.</summary>
    public static void Avisar()
    {
        Versao++;
        Mudaram?.Invoke();
    }

    static string Sufixo(ParteDoEmote parte) => parte switch { ParteDoEmote.G => "", ParteDoEmote.P => "-pequeno", ParteDoEmote.Ga => "-anim", _ => "-anim-pequeno" };

    /// <summary>Os bytes da arte embutida de um emote da reserva, ou nulo.</summary>
    public static byte[]? ArteDaReserva(string nome, ParteDoEmote parte)
    {
        using var fluxo = typeof(ImagensDosEmotes).Assembly.GetManifestResourceStream($"Streemu.Arte.emote-{nome}{Sufixo(parte)}.png");
        if (fluxo == null) return null;
        var bytes = new byte[fluxo.Length];
        fluxo.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>O emote parado, ou nulo enquanto não chegou. Cada um é decodificado uma vez, quando aparece pela primeira vez, e fica: são poucos e pequenos.</summary>
    public static Bitmap? Imagem(Emote e, int lado)
    {
        if (_reserva.TryGetValue(e.Id, out var nome))
        {
            string arquivo = $"emote-{nome}{(lado < LadoDoGrande ? "-pequeno" : "")}.png";
            if (!_cache.TryGetValue(arquivo, out var imagem))
                try { _cache[arquivo] = imagem = UiBrand.LoadArt(arquivo); }
                catch (Exception erro) { Log.Info($"[emotes] uma imagem do app não carregou ({erro.GetType().Name})."); return null; }
            return imagem;
        }
        // o grande só é baixado fora da live: até chegar, o pequeno ampliado serve
        return lado >= LadoDoGrande && DoServidor(e, ParteDoEmote.G) is { } grande ? grande : DoServidor(e, ParteDoEmote.P);
    }

    static Bitmap? DoServidor(Emote e, ParteDoEmote parte)
    {
        if (!_doServidor.TryGetValue((e.Id, parte), out var m))
        {
            if (Servico.Bytes(e.Id, parte) is not { } bytes) return null;
            if (_doServidor.Count >= TetoDosDoServidor) _doServidor.Clear(); // os bitmaps soltos vão com o coletor: um desenho pode estar usando
            _doServidor[(e.Id, parte)] = m = new(Task.Run(() => Decodificar(bytes)));
            // decodificar leva milissegundos: avisa quando pronto, senão o cartão parado ficaria com o código
            var tela = SynchronizationContext.Current;
            m.Pronta.ContinueWith(_ => tela?.Post(_ => Avisar(), null), TaskScheduler.Default);
        }
        if (m.Pronta.IsCompletedSuccessfully) return m.Pronta.Result;
        if (m.Pronta.IsFaulted && !m.Falhou) { m.Falhou = true; Log.Info($"[emotes] uma imagem não abriu ({m.Pronta.Exception!.InnerException!.GetType().Name})."); }
        return null;
    }

    static Bitmap Decodificar(byte[] bytes)
    {
        using var fluxo = new MemoryStream(bytes);
        using var lida = new Bitmap(fluxo);
        var copia = new Bitmap(lida.Width, lida.Height, PixelFormat.Format32bppPArgb); // solta do fluxo
        using var g = Graphics.FromImage(copia);
        g.DrawImage(lida, new Rectangle(0, 0, lida.Width, lida.Height));
        return copia;
    }

    /// <summary>Os quadros do emote lado a lado, já com <paramref name="lado"/> px cada; nulo enquanto carrega (fora da thread da tela: são dezenas de ms), se falhou ou se não se mexe.</summary>
    public static Bitmap? Tira(Emote e, int lado)
    {
        if (!e.Animado) return null;
        long agora = Environment.TickCount64;
        if (!_tiras.TryGetValue((e.Id, lado), out var t))
        {
            Func<Bitmap> abrir;
            if (_reserva.TryGetValue(e.Id, out var nome)) abrir = () => UiBrand.LoadArt($"emote-{nome}-anim{(lado < LadoDoGrande ? "-pequeno" : "")}.png");
            else if ((lado >= LadoDoGrande ? Servico.Bytes(e.Id, ParteDoEmote.Ga) : null) is { } grande) abrir = () => Decodificar(grande);
            else if (Servico.Bytes(e.Id, ParteDoEmote.Pa) is { } pequena) abrir = () => Decodificar(pequena);
            else return null; // na live a animação fica para depois
            SoltarAsParadas(agora);
            int quadros = e.Quadros;
            _tiras[(e.Id, lado)] = t = new(Task.Run(() => Reduzir(abrir, quadros, lado)));
        }
        t.Usada = agora;
        if (t.Pronta.IsCompletedSuccessfully) return t.Pronta.Result;
        if (t.Pronta.IsFaulted && !t.Falhou)
        {
            t.Falhou = true;
            Log.Info($"[emotes] um emote fica parado: não consegui carregar os quadros ({t.Pronta.Exception!.InnerException!.GetType().Name}).");
        }
        return null;
    }

    /// <summary>Não há quadro novo a esperar: a tira não carregou, ou o app não a tem. A que está só no disco está a caminho (a janela pergunta de novo no quadro seguinte).</summary>
    public static bool NaoVem(Emote e, int lado) => _tiras.TryGetValue((e.Id, lado), out var t) ? t.Pronta.IsFaulted : !Servico.Pronto(e, ParteDoEmote.Pa);

    // cada tamanho de vídeo pede um lado diferente: sem isto, redimensionar a janela acumularia tiras
    static void SoltarAsParadas(long agora)
    {
        if (_tiras.Values.Where(t => t.Pronta.IsCompletedSuccessfully).Sum(t => 4L * t.Pronta.Result.Width * t.Pronta.Result.Height) < TetoDasTiras) return;
        foreach (var (chave, t) in _tiras.Where(t => t.Value.Pronta.IsCompletedSuccessfully && agora - t.Value.Usada > TiraParadaMs).ToList())
        {
            _tiras.Remove(chave);
            t.Pronta.Result.Dispose();
        }
    }

    static Bitmap Reduzir(Func<Bitmap> abrir, int quadros, int lado)
    {
        using var inteira = abrir();
        if (inteira.Width != inteira.Height * quadros) throw new InvalidDataException("a tira não tem a medida dos quadros");
        var tira = new Bitmap(lado * quadros, lado, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(tira);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        for (int i = 0; i < quadros; i++)
        {
            g.SetClip(new Rectangle(i * lado, 0, lado, lado)); // a redução não pode vazar para o quadro ao lado
            g.DrawImage(inteira, new Rectangle(i * lado, 0, lado, lado), i * inteira.Height, 0, inteira.Height, inteira.Height, GraphicsUnit.Pixel);
        }
        return tira;
    }
}
