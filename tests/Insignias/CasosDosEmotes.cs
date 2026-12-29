using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;
using Streemu.Util;

// Os emotes nas reações (spec 041, 4.1; spec 061): a arte que o app embute e a página recebe é a da fonte única (emotes/emotes.json), e o Direct2D põe a imagem no meio do texto. Sem janela.
// A lista em C# e em TypeScript é gerada: quem confere que está em dia é o caso emotes-conferir (scripts/emotes.mjs).
static class CasosDosEmotes
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static Emote DaReserva(string nome) => EmotesDaReserva.Lista.Single(e => e.Nome == nome);

    public static void Registrar(Action<string, Action> caso)
    {
        caso("reacoes-emotes-paridade", () =>
        {
            foreach (var e in EmotesDaReserva.Lista)
            {
                var servico = ImagensDosEmotes.Servico;
                Exige(ImagensDosEmotes.Imagem(e, 28)!.Width == 96 && ImagensDosEmotes.Imagem(e, 56)!.Width == 192, $"{e.Nome}: o pequeno tem 96 px e o grande 192");
                // a página pede pela rota do catálogo, e até ele responder usa o caminho antigo da arte
                foreach (var caminho in new[] { $"emotes/{e.Id}/p", $"arte/emote-{e.Nome}-pequeno.png" })
                    Exige(ArtesDaCasca.Ler(caminho) is { Length: > 1000 }, $"{e.Nome}: a página não recebe {caminho}");
                Exige(ArtesDaCasca.Ler($"arte/emote-{e.Nome}.png") == null, $"{e.Nome}: a arte solta da página é só a dos pequenos");
                foreach (var (parte, arquivo, lado) in new[] { (ParteDoEmote.G, $"emote-{e.Nome}.png", 192), (ParteDoEmote.P, $"emote-{e.Nome}-pequeno.png", 96),
                    (ParteDoEmote.Ga, $"emote-{e.Nome}-anim.png", 192), (ParteDoEmote.Pa, $"emote-{e.Nome}-anim-pequeno.png", 96) })
                {
                    if (RegrasDeEmotes.Animada(parte) && !e.Animado) { Exige(servico.Bytes(e.Id, parte) == null, $"{e.Nome}: parado não tem tira"); continue; }
                    // as regras que valem para o que vem do servidor valem para o que vem no app
                    Exige(RegrasDeEmotes.ConferirPng(servico.Bytes(e.Id, parte), parte, e.Quadros), $"{arquivo} não passa na conferência");
                    using var imagem = UiBrand.LoadArt(arquivo);
                    Exige(imagem.Height == lado && imagem.Width == lado * (RegrasDeEmotes.Animada(parte) ? e.Quadros : 1), $"{arquivo}: {imagem.Width}x{imagem.Height}");
                    if (RegrasDeEmotes.Animada(parte)) Exige(imagem.GetPixel(0, 0).A < 32, $"{arquivo}: o fundo não é transparente");
                }
                if (e.Animado) Exige(ArtesDaCasca.Ler($"arte/emote-{e.Nome}-anim-pequeno.png") is { Length: > 1000 }, $"{e.Nome}: a página não recebe a tira");
            }
            Exige(ArtesDaCasca.Ler($"emotes/{new string('0', 32)}/p") == null && ArtesDaCasca.Ler($"emotes/{DaReserva("jam").Id}/x") == null, "id ou parte que não existe");
        });

        caso("reacoes-emote-que-se-mexe", () =>
        {
            var m = new MensagemDeReacao("ana", "Ana", "olha :jam: e :nerd:");
            var lugares = new List<EmoteNoLugar>();
            using var parado = CartaoDeReacao.Desenhar(m, 1, Color.White, null, 1, 340);
            using var cartao = CartaoDeReacao.Desenhar(m, 1, Color.White, null, 1, 340, lugares);
            Exige(parado.Size == cartao.Size, "o cartão mudou de tamanho");
            Exige(lugares.Count == 1 && lugares[0].Id == DaReserva("jam").Id && lugares[0].Onde.Size == new Size(28, 28) && new Rectangle(Point.Empty, cartao.Size).Contains(lugares[0].Onde), $"só o jam se mexe, dentro do cartão: {string.Join(',', lugares)}");
            int Diferentes(Rectangle r, bool dentro)
            {
                int n = 0;
                for (int y = 0; y < cartao.Height; y++) for (int x = 0; x < cartao.Width; x++) if (r.Contains(x, y) == dentro && parado.GetPixel(x, y) != cartao.GetPixel(x, y)) n++;
                return n;
            }
            Exige(Diferentes(lugares[0].Onde, true) > 200 && Diferentes(lugares[0].Onde, false) == 0, "só o quadrado do jam fica por desenhar");

            Bitmap? tira = null;
            for (int i = 0; i < 200 && (tira = ImagensDosEmotes.Tira(DaReserva("jam"), 28)) == null; i++) Thread.Sleep(25);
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
