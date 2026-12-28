using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Streemu.Util;

namespace Streemu.Ui.ReacoesNaTela;

/// <summary>As imagens dos emotes para o cartão. Só na thread da tela; quem pede não descarta nem guarda para o próximo desenho.</summary>
internal static class ImagensDosEmotes
{
    /// <summary>Abaixo disso vai o arquivo "-pequeno" (96 px), de traços mais grossos: reduzido do grande, o contorno some.</summary>
    const int LadoDoGrande = 56;
    const long TetoDasTiras = 32 << 20, TiraParadaMs = 15_000;

    sealed class NaMemoria(Task<Bitmap> pronta) { public readonly Task<Bitmap> Pronta = pronta; public long Usada; public bool Falhou; }

    static readonly Dictionary<string, Bitmap> _cache = [];
    static readonly Dictionary<(string Id, int Lado), NaMemoria> _tiras = [];

    /// <summary>O emote parado. Cada arquivo é decodificado uma vez, quando aparece pela primeira vez, e fica: são poucos e pequenos.</summary>
    public static Bitmap Imagem(string id, int lado)
    {
        string arquivo = $"emote-{id}{Tamanho(lado)}.png";
        if (!_cache.TryGetValue(arquivo, out var imagem)) _cache[arquivo] = imagem = UiBrand.LoadArt(arquivo);
        return imagem;
    }

    static string Tamanho(int lado) => lado < LadoDoGrande ? "-pequeno" : "";

    /// <summary>Os quadros do emote lado a lado, já com <paramref name="lado"/> px cada; nulo enquanto carrega (fora da thread da tela: são dezenas de ms) ou se falhou.</summary>
    public static Bitmap? Tira(string id, int lado)
    {
        long agora = Environment.TickCount64;
        if (!_tiras.TryGetValue((id, lado), out var t))
        {
            SoltarAsParadas(agora);
            _tiras[(id, lado)] = t = new(Task.Run(() => Reduzir(id, lado)));
        }
        t.Usada = agora;
        if (t.Pronta.IsCompletedSuccessfully) return t.Pronta.Result;
        if (t.Pronta.IsFaulted && !t.Falhou)
        {
            t.Falhou = true;
            Log.Info($"[reações] o emote '{id}' fica parado: não consegui carregar os quadros ({t.Pronta.Exception!.InnerException!.GetType().Name}).");
        }
        return null;
    }

    /// <summary>A tira não carregou: o emote fica parado e não há quadro novo a esperar.</summary>
    public static bool NaoVem(string id, int lado) => _tiras.TryGetValue((id, lado), out var t) && t.Pronta.IsFaulted;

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

    static Bitmap Reduzir(string id, int lado)
    {
        int quadros = Net.Reacoes.Animados[id].Quadros;
        using var inteira = UiBrand.LoadArt($"emote-{id}-anim{Tamanho(lado)}.png");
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
