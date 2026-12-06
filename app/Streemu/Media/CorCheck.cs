using Streemu.Util;

namespace Streemu.Media;

/// <summary>
/// Confere, com o ffmpeg de verdade, que o pipeline que o automático escolhe não troca vermelho e azul: --cor-check.
/// Motivo (2026-12-05, Intel sem NVIDIA/AMD): o h264_mf na GPU lia a textura BGRA com R e B trocados e quem assistia via a imagem azulada;
/// nenhum teste de lógica percebe isso, só decodificar o que o encoder produziu. Usa os MESMOS argumentos do app (<see cref="StreamSender.ChoosePipeline"/>,
/// <see cref="StreamSender.VideoFilter"/>, <see cref="StreamSender.EncoderArgs"/>) com uma fonte lavfi subida para D3D11 como a captura entrega.
/// Sem janela, captura de tela, rede nem áudio. Grava cor-check.txt ao lado do .exe.
/// Código de saída: 0 = cores certas; 1 = cor trocada ou erro; 77 = pulado (sem ffmpeg ou nenhum encoder abriu neste PC).
/// </summary>
static class CorCheck
{
    const int W = 1280, H = 720;

    public static int Run()
    {
        var lines = new List<string>();
        int code = Executar(lines);
        try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "cor-check.txt"), lines, new System.Text.UTF8Encoding(true)); } catch { }
        return code;
    }

    static int Executar(List<string> lines)
    {
        string? ffmpeg = Tools.FfmpegOuNulo;
        if (ffmpeg == null) { lines.Add("PULEI sem o ffmpeg do Streemu"); return 77; }
        var preset = Preset.All[0]; // 720p30: o tamanho não importa para a cor
        int falhas = 0;
        foreach (var (nome, hex, esperado) in new[] { ("vermelho", "FF0000", (255, 0, 0)), ("azul", "0000FF", (0, 0, 255)) })
        {
            // como a captura entrega: textura BGRA na GPU (D3D11), sem passar pela CPU
            var cap = new CaptureSpec("ddagrab", "teste de cor", true, $"color=c=0x{hex}:s={W}x{H}:r={preset.Fps},format=bgra,hwupload", 0, W, H);
            StreamSender.Pipeline pipe;
            try { pipe = StreamSender.ChoosePipeline(EncoderChoice.Auto, preset, cap, (W, H), (W, H)); }
            catch (Exception ex) { lines.Add($"PULEI nenhum encoder abriu a fonte de teste: {ex.Message}"); return 77; }

            string tmp = Path.Combine(Path.GetTempPath(), "streemu-cor-" + Guid.NewGuid().ToString("N"));
            try
            {
                var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
                var outputs = new List<string>();
                cap.Args(StreamSender.VideoFilter(pipe, (W, H), (W, H)), args, outputs);
                args.AddRange(outputs);
                args.AddRange(StreamSender.EncoderArgs(pipe, preset));
                args.AddRange(new[] { "-frames:v", "10", "-f", "mpegts", tmp + ".ts" });
                string? erro = Rodar(ffmpeg, args);
                if (erro != null) { falhas++; lines.Add($"FALHA {nome} com {pipe}: ao codificar: {erro}"); continue; }
                // o centro da imagem, em rgb24, do último quadro (3 bytes por quadro). rgb24 ANTES do crop: o crop de 1 pixel falha em yuv420p (croma de largura 0)
                erro = Rodar(ffmpeg, new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", tmp + ".ts",
                    "-vf", $"format=rgb24,crop=1:1:{W / 2}:{H / 2}", "-f", "rawvideo", tmp + ".rgb" });
                if (erro != null) { falhas++; lines.Add($"FALHA {nome} com {pipe}: ao decodificar: {erro}"); continue; }
                var rgb = File.ReadAllBytes(tmp + ".rgb");
                if (rgb.Length < 3) { falhas++; lines.Add($"FALHA {nome} com {pipe}: nenhum quadro decodificado"); continue; }
                int r = rgb[^3], g = rgb[^2], b = rgb[^1];
                // YUV limitado e 8 bits: perto de 255 e de 0, não exatamente; o que não pode é o canal certo ficar baixo ou o errado alto
                static bool Perto(int medido, int quer, int alto, int baixo) => quer > 128 ? medido >= alto : medido <= baixo;
                bool Dentro(int alto, int baixo) => Perto(r, esperado.Item1, alto, baixo) && Perto(g, esperado.Item2, alto, baixo) && Perto(b, esperado.Item3, alto, baixo);
                // O QSV na GPU é nosso (faixa e matriz no vpp_qsv): ali exige a cor quase exata, que pega também a matriz errada (vermelho a 232 em
                // vez de 253, 2026-12-05). Nos outros encoders só a troca reprova; desbotado vira aviso (não medimos NVENC/AMF assim ainda).
                bool estrito = pipe == new StreamSender.Pipeline("h264_qsv", StreamSender.Path.Gpu);
                bool ok = estrito ? Dentro(240, 20) : Dentro(180, 60);
                bool desbotado = ok && !estrito && !Dentro(240, 20);
                if (!ok) falhas++;
                lines.Add($"{(ok ? (desbotado ? "AVISO" : "OK   ") : "FALHA")} {nome} 0x{hex} com {pipe}: medido ({r},{g},{b})"
                    + (ok ? (desbotado ? ", um pouco longe da cor pura (matriz ou faixa de cor?)" : "")
                          : $", esperado perto de ({esperado.Item1},{esperado.Item2},{esperado.Item3}): " + (estrito ? "R e B trocados ou matriz de cor errada?" : "R e B trocados?")));
            }
            finally
            {
                foreach (var ext in new[] { ".ts", ".rgb" }) { try { File.Delete(tmp + ext); } catch { } }
            }
        }
        return falhas == 0 ? 0 : 1;
    }

    /// <summary>Roda o ffmpeg até 60 s; devolve null se saiu com 0, senão a última linha do erro.</summary>
    static string? Rodar(string ffmpeg, List<string> args)
    {
        var linhas = new List<string>();
        using var proc = Tools.Start(ffmpeg, args, "cor-check", redirectStdin: false, onStderr: l => { lock (linhas) linhas.Add(l); });
        bool saiu = proc.WaitForExit(60000);
        if (!saiu) { Tools.KillQuietly(proc); return "demorou mais de 60 s"; }
        proc.WaitForExit(1000);
        if (proc.ExitCode == 0) return null;
        lock (linhas) return linhas.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? $"código {proc.ExitCode}";
    }
}
