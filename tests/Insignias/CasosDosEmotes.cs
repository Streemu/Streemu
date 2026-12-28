using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;
using Streemu.Util;

// Os emotes da Mumu nas reações (spec 041, 4.1): a lista é a mesma no app, na página e em quem serve a página, e o Direct2D põe a imagem no meio do texto. Sem janela.
static class CasosDosEmotes
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("reacoes-emotes-paridade", () =>
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "site", "montar-app.mjs"))) d = d.Parent;
            Exige(d != null, "não achei a raiz do repositório (site/montar-app.mjs)");
            void Igual(string arquivo, string lista, string separador)
            {
                var achado = Regex.Match(File.ReadAllText(Path.Combine(d!.FullName, arquivo)), lista);
                var ids = achado.Groups[1].Value.Split(separador, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().Trim('"')).Where(s => s.Length > 0);
                Exige(achado.Success && ids.SequenceEqual(Reacoes.Emotes), $"{arquivo} tem outra lista de emotes: {string.Join(',', ids)}");
            }
            Igual("web/src/telas/reacoes-modelo.ts", "EMOTES[^=]*= \\[([^\\]]*)\\]", ",");
            Igual("site/montar-app.mjs", "EMOTES = \\[([^\\]]*)\\]", ",");
            Igual("web/servir.mjs", "emote-\\(\\?:([a-z|]*)\\)-pequeno", "|");

            // os que se mexem (spec 060): a mesma tabela na página, e as mesmas tiras em quem a serve
            var tabela = Regex.Match(File.ReadAllText(Path.Combine(d!.FullName, "web/src/telas/reacoes-modelo.ts")), "ANIMADOS[^=]*= \\{([^}]*)\\}").Groups[1].Value;
            var naPagina = Regex.Matches(tabela, "([a-z]+): \\[(\\d+), (\\d+)\\]").ToDictionary(m => m.Groups[1].Value, m => (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)));
            Exige(naPagina.Count == Reacoes.Animados.Count && Reacoes.Animados.All(a => naPagina.GetValueOrDefault(a.Key) == a.Value), "a tabela dos animados da página é outra");
            var noServidor = Regex.Match(File.ReadAllText(Path.Combine(d.FullName, "web/servir.mjs")), "emote-\\(\\?:([a-z|]*)\\)-anim-pequeno").Groups[1].Value.Split('|');
            Exige(noServidor.ToHashSet().SetEquals(Reacoes.Animados.Keys), "web/servir.mjs tem outra lista de animados");
            var parados = Regex.Match(File.ReadAllText(Path.Combine(d.FullName, "site/montar-app.mjs")), "PARADOS = \\[([^\\]]*)\\]").Groups[1].Value.Split(',').Select(s => s.Trim().Trim('"'));
            Exige(parados.ToHashSet().SetEquals(Reacoes.Emotes.Except(Reacoes.Animados.Keys)), "site/montar-app.mjs tem outra lista de parados");
            foreach (var (id, (quadros, _)) in Reacoes.Animados)
            {
                Exige(Reacoes.Emotes.Contains(id), $"{id} se mexe e não está na lista");
                foreach (var (arquivo, lado) in new[] { ($"emote-{id}-anim.png", 192), ($"emote-{id}-anim-pequeno.png", 96) })
                {
                    using var tira = UiBrand.LoadArt(arquivo);
                    Exige(tira.Height == lado && tira.Width == lado * quadros, $"{arquivo}: {tira.Width}x{tira.Height} não são {quadros} quadros de {lado}");
                    Exige(tira.GetPixel(0, 0).A < 32, $"{arquivo}: o fundo não é transparente");
                }
                Exige(ArtesDaCasca.Ler($"arte/emote-{id}-anim-pequeno.png") is { Length: > 1000 }, $"{id}: a página não recebe a tira");
            }

            foreach (var id in Reacoes.Emotes)
            {
                Exige(ImagensDosEmotes.Imagem(id, 28).Width == 96 && ImagensDosEmotes.Imagem(id, 56).Width == 192, $"{id}: o pequeno tem 96 px e o grande 192");
                Exige(ArtesDaCasca.Ler($"arte/emote-{id}-pequeno.png") is { Length: > 1000 }, $"{id}: a página não recebe o pequeno");
                Exige(ArtesDaCasca.Ler($"arte/emote-{id}.png") == null, $"{id}: a lista da página é só a dos pequenos");
            }
        });

        caso("reacoes-emote-que-se-mexe", () =>
        {
            var m = new MensagemDeReacao("ana", "Ana", "olha :jam: e :nerd:");
            var lugares = new List<EmoteNoLugar>();
            using var parado = CartaoDeReacao.Desenhar(m, 1, Color.White, null, 1, 340);
            using var cartao = CartaoDeReacao.Desenhar(m, 1, Color.White, null, 1, 340, lugares);
            Exige(parado.Size == cartao.Size, "o cartão mudou de tamanho");
            Exige(lugares.Count == 1 && lugares[0].Id == "jam" && lugares[0].Onde.Size == new Size(28, 28) && new Rectangle(Point.Empty, cartao.Size).Contains(lugares[0].Onde), $"só o jam se mexe, dentro do cartão: {string.Join(',', lugares)}");
            int Diferentes(Rectangle r, bool dentro)
            {
                int n = 0;
                for (int y = 0; y < cartao.Height; y++) for (int x = 0; x < cartao.Width; x++) if (r.Contains(x, y) == dentro && parado.GetPixel(x, y) != cartao.GetPixel(x, y)) n++;
                return n;
            }
            Exige(Diferentes(lugares[0].Onde, true) > 200 && Diferentes(lugares[0].Onde, false) == 0, "só o quadrado do jam fica por desenhar");

            Bitmap? tira = null;
            for (int i = 0; i < 200 && (tira = ImagensDosEmotes.Tira("jam", 28)) == null; i++) Thread.Sleep(25);
            Exige(tira is { Width: 28 * 16, Height: 28 }, "a tira do jam, já reduzida");
            int mudou = 0;
            for (int y = 0; y < 28; y++) for (int x = 0; x < 28; x++) if (tira!.GetPixel(x, y) != tira.GetPixel(x + 28 * 4, y)) mudou++;
            Exige(mudou > 100, "os quadros são iguais");
        });

        caso("reacoes-emote-no-meio-do-texto", () =>
        {
            using var vermelha = new Bitmap(96, 96, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(vermelha)) g.Clear(Color.Red);
            for (int vez = 0; vez < 20; vez++) // o objeto do .NET que o DirectWrite segura não pode sumir com a coleta
            {
                using var bmp = TextoColorido.Desenhar([new("antes ", Color.White, 15), new("\uFFFC", Color.White, 28, Imagem: vermelha), new(" depois", Color.White, 15)], 320)!;
                GC.Collect();
                if (vez % 19 != 0) continue;
                int minX = bmp.Width, maxX = 0, quantos = 0;
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                        if (bmp.GetPixel(x, y) is { R: > 240, G: < 15, B: < 15, A: > 240 }) { quantos++; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); }
                Exige(TextoColorido.Colorido, "o Direct2D desistiu");
                Exige(quantos > 600 && maxX - minX <= 28 && minX > 20 && maxX < bmp.Width - 20, $"a imagem devia estar entre as palavras: {quantos} px de {minX} a {maxX} em {bmp.Width}");
            }
        });
    }
}
