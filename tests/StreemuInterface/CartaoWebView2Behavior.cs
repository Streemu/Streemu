using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --cartao-webview2 &lt;pasta&gt; (spec 053, 4.10): o cartão que instala o WebView2, com o instalador todo falso (nada é baixado nem executado). Percorre os estados nos dois temas, confere que
/// nenhum texto sai cortado, que o cartão não rouba o foco e que fechar só é recusa quando é a pessoa, e salva um PNG de cada estado na pasta. Fora da tela (x=-8000), sem player.
/// </summary>
static class CartaoWebView2Behavior
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    sealed record Roteiro(Exception? ErroAoBaixar = null, bool Autentico = true, bool InstaladorNaoVolta = false);

    public static void Run(string? pasta)
    {
        pasta ??= Path.Combine(Path.GetTempPath(), "streemu-cartao-webview2");
        Directory.CreateDirectory(pasta);
        var raiz = Path.Combine(pasta, "tmp");
        Directory.CreateDirectory(raiz);
        // sem Application.Run o contexto da tela some a cada DoEvents e o andamento (Progress) cairia em outra thread; no app o clique sempre vem de dentro do laço
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var dono = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(900, 600), ShowInTaskbar = false };
        dono.Show();
        foreach (bool claro in new[] { false, true })
        {
            Theme.Use(claro);
            string tema = claro ? "claro" : "escuro";
            Estado(dono, raiz, new(), clicar: false, EstadoDoCartao.Oferta, null, Path.Combine(pasta, $"oferta-{tema}.png"),
                ConviteInterfaceNova.TextoSemRuntime, [ConviteInterfaceNova.InstalarEUsar, ConviteInterfaceNova.Recusar]);
            Estado(dono, raiz, new(InstaladorNaoVolta: true), clicar: true, EstadoDoCartao.Trabalhando, ConviteInterfaceNova.Instalando, Path.Combine(pasta, $"instalando-{tema}.png"),
                ConviteInterfaceNova.Instalando, [ConviteInterfaceNova.Cancelar]);
            var falha = new[] { ConviteInterfaceNova.TentarDeNovo, ConviteInterfaceNova.AbrirPagina, ConviteInterfaceNova.Recusar };
            Estado(dono, raiz, new(ErroAoBaixar: new HttpRequestException(HttpRequestError.NameResolutionError, "x")), clicar: true, EstadoDoCartao.Falhou, null,
                Path.Combine(pasta, $"falha-sem-internet-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.SemInternet), falha);
            Estado(dono, raiz, new(Autentico: false), clicar: true, EstadoDoCartao.Falhou, null,
                Path.Combine(pasta, $"falha-assinatura-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.Assinatura), falha);
            Estado(dono, raiz, new(), clicar: true, EstadoDoCartao.Reiniciando, null, Path.Combine(pasta, $"reiniciando-{tema}.png"), ConviteInterfaceNova.Reiniciando, []);
        }
        Theme.Use(false);
        Fechar(dono, raiz);
        dono.Close();
        Directory.Delete(raiz, true);
        Console.WriteLine($"cartao-webview2 OK: estados nos dois temas sem texto cortado, sem roubar o foco, e recusa só pela pessoa. Capturas em {pasta}");
    }

    static (CartaoDoWebView2 Cartao, FluxoDoWebView2 Fluxo, Func<int> Recusas) Montar(Form dono, string raiz, Roteiro r, Func<bool>? appSaindo = null)
    {
        bool runtime = false;
        int recusas = 0;
        var nunca = new TaskCompletionSource<int>();
        var instalador = new InstaladorDoWebView2(
            async (destino, andamento, token) =>
            {
                if (r.ErroAoBaixar != null) throw r.ErroAoBaixar;
                andamento.Report(40);
                await File.WriteAllTextAsync(destino, "falso", token);
            },
            _ => r.Autentico,
            _ => { if (r.InstaladorNaoVolta) return nunca.Task; runtime = true; return Task.FromResult(0); },
            () => runtime,
            new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20)), raiz);
        // gravar nunca volta: é o "O app vai reiniciar..." à vista
        var fluxo = new FluxoDoWebView2(instalador, OrigemWebView2.Convite, () => new TaskCompletionSource<string?>().Task, () => true, () => recusas++, (_, _, _) => { });
        var cartao = new CartaoDoWebView2(fluxo, UiScale.Dp(dono, 360), appSaindo ?? (() => false), () => { }) { Location = new Point(-8000, 0) };
        return (cartao, fluxo, () => recusas);
    }

    static void Estado(Form dono, string raiz, Roteiro r, bool clicar, EstadoDoCartao esperado, string? texto, string png, string textoFinal, string[] botoes)
    {
        var (cartao, fluxo, _) = Montar(dono, raiz, r);
        bool ativou = false;
        cartao.Activated += (_, _) => ativou = true; // vale também com o processo de teste em segundo plano
        cartao.Show(dono);
        Pump(100);
        Check(GetForegroundWindow() != cartao.Handle && !ativou, "o cartão não pode tomar o foco ao aparecer");
        Check(cartao.AcceptButton == null && !cartao.ShowInTaskbar, "sem botão padrão e fora da barra de tarefas");
        if (clicar)
        {
            var instalar = Botao(cartao, ConviteInterfaceNova.InstalarEUsar);
            cartao.ActiveControl = instalar;
            instalar.PerformClick();
            Check(cartao.ActiveControl == null, "nenhum botão pode ficar com o foco: ele cairia em Cancelar, e um Enter segurado cancelaria"); // o teste não ativa a janela, então confere a causa
        }
        var fim = Environment.TickCount64 + 10_000;
        while ((fluxo.Estado != esperado || (texto != null && !Textos(cartao).Contains(texto))) && Environment.TickCount64 < fim) Pump(20);
        Pump(200);
        Check(fluxo.Estado == esperado, $"{Path.GetFileName(png)}: esperado {esperado}, veio {fluxo.Estado}");
        Check(Textos(cartao).Contains(textoFinal), $"{Path.GetFileName(png)}: texto \"{string.Join(" / ", Textos(cartao))}\"");
        var visiveis = Todos(cartao).OfType<Button>().Where(b => b.Visible).Select(b => b.Text).ToArray();
        Check(visiveis.SequenceEqual(botoes), $"{Path.GetFileName(png)}: botões {string.Join(", ", visiveis)}");
        foreach (var c in Todos(cartao).Where(c => c.Visible))
        {
            if (c is Label l) Check(l.GetPreferredSize(new Size(l.MaximumSize.Width, 0)).Height <= l.Height && l.GetPreferredSize(new Size(l.MaximumSize.Width, 0)).Width <= l.Width, $"{Path.GetFileName(png)}: texto cortado \"{l.Text}\"");
            if (c is Button b) Check(b.PreferredSize.Width <= b.Width && b.PreferredSize.Height <= b.Height, $"{Path.GetFileName(png)}: botão cortado \"{b.Text}\"");
            Check(c.Parent!.ClientRectangle.Contains(c.Bounds), $"{Path.GetFileName(png)}: \"{c.Text}\" ({c.GetType().Name}) sai do contêiner: {c.Bounds} em {c.Parent.ClientRectangle}");
        }
        using (var imagem = new Bitmap(cartao.Width, cartao.Height))
        {
            cartao.DrawToBitmap(imagem, new Rectangle(Point.Empty, cartao.Size));
            imagem.Save(png, ImageFormat.Png);
        }
        cartao.FecharSemGravar();
        Pump(100);
        Check(cartao.IsDisposed || !cartao.Visible, "deveria ter fechado");
    }

    static void Fechar(Form dono, string raiz)
    {
        foreach (var (nome, fechar, saindo, recusasEsperadas) in new (string, Action<CartaoDoWebView2>, bool, int)[]
        {
            ("Agora não", c => Botao(c, ConviteInterfaceNova.Recusar).PerformClick(), false, 1),
            ("X", c => c.Close(), false, 1),
            ("live ou opção", c => c.FecharSemGravar(), false, 0),
            ("app saindo", c => c.Close(), true, 0),
        })
        {
            var (cartao, fluxo, recusas) = Montar(dono, raiz, new(), () => saindo);
            cartao.Show(dono);
            Pump(50);
            fechar(cartao);
            Pump(50);
            Check(fluxo.Estado == EstadoDoCartao.Fechado && recusas() == recusasEsperadas, $"{nome}: {fluxo.Estado}, recusas {recusas()}");
        }
        // o X da janela principal só a esconde na bandeja: ela avisa o cartão e desiste de fechar, e o cartão tem de seguir vivo
        var (vivo, fluxoVivo, recusasVivo) = Montar(dono, raiz, new(InstaladorNaoVolta: true));
        vivo.Show(dono);
        FormClosingEventHandler desiste = (_, e) => e.Cancel = true;
        dono.FormClosing += desiste;
        dono.Close();
        Check(!vivo.IsDisposed && vivo.Visible && fluxoVivo.Estado == EstadoDoCartao.Oferta, $"o X que vai para a bandeja não pode matar o fluxo: {fluxoVivo.Estado}");
        Botao(vivo, ConviteInterfaceNova.InstalarEUsar).PerformClick();
        Pump(200);
        dono.Close();
        Check(fluxoVivo.Estado == EstadoDoCartao.Trabalhando, "nem no meio da instalação");
        dono.FormClosing -= desiste;
        vivo.FecharSemGravar();
        Pump(50);
        Check((vivo.IsDisposed || !vivo.Visible) && recusasVivo() == 0, "a live ainda fecha o cartão depois disso");
        // "Cancelar" no meio não é recusa e o cartão não volta
        var (meio, f, r) = Montar(dono, raiz, new(InstaladorNaoVolta: true));
        meio.Show(dono);
        Botao(meio, ConviteInterfaceNova.InstalarEUsar).PerformClick();
        Pump(200);
        Botao(meio, ConviteInterfaceNova.Cancelar).PerformClick();
        Pump(100);
        Check(f.Estado == EstadoDoCartao.Fechado && f.NaoVoltaNaSessao && r() == 0, "cancelar: sem recusa e sem voltar");
    }

    static IEnumerable<Control> Todos(Control raiz)
    {
        foreach (Control c in raiz.Controls)
        {
            yield return c;
            foreach (var filho in Todos(c)) yield return filho;
        }
    }

    static string[] Textos(Control c) => Todos(c).OfType<Label>().Select(l => l.Text).ToArray();
    static Button Botao(Control c, string texto) => Todos(c).OfType<Button>().First(b => b.Text == texto);

    static void Pump(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}
