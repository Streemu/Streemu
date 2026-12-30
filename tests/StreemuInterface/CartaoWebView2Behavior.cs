using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --cartao-webview2 &lt;pasta&gt; (spec 053, 4.10): o cartão que instala o WebView2, com o instalador todo falso (nada é baixado nem executado). Percorre os estados nos dois temas, confere que
/// nenhum texto sai cortado, que o cartão não rouba o foco (nem o dá a um botão enquanto instala), que a altura não muda de uma etapa para outra e que fechar só é recusa quando é a pessoa, e
/// salva um PNG de cada estado e de cada etapa na pasta. Fora da tela (x=-8000), sem player.
/// </summary>
static class CartaoWebView2Behavior
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr janela, int mensagem, IntPtr w, IntPtr l);

    sealed record Roteiro(Exception? ErroAoBaixar = null, bool Autentico = true, bool InstaladorNaoVolta = false, bool Sumido = false, bool SemEspaco = false, int? SaidaElevada = null,
        int Saida = 0, bool Recusado = false, bool NaoAparece = false, bool ArquivosNoLugar = false);

    /// <summary>O caminho da instalação: sem conserto, com o registro órfão desde o começo, ou descoberto no meio (0x80040828).</summary>
    enum Caminho { Direto, Conserto, NoMeio }

    /// <summary>Os instaladores falsos que não voltam: terminam no fim, para soltar o arquivo que o app trava até o processo acabar.</summary>
    static readonly List<TaskCompletionSource<int>> Presos = [];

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
        var alturas = new HashSet<int>();
        foreach (bool claro in new[] { false, true })
        {
            Theme.Use(claro);
            string tema = claro ? "claro" : "escuro";
            Estado(dono, raiz, new(), clicar: false, EstadoDoCartao.Oferta, Path.Combine(pasta, $"oferta-{tema}.png"),
                ConviteInterfaceNova.TextoSemRuntime, [ConviteInterfaceNova.InstalarEUsar, ConviteInterfaceNova.Recusar]);
            // a instalação, etapa por etapa
            foreach (var caminho in Enum.GetValues<Caminho>()) alturas.UnionWith(Etapas(dono, raiz, caminho, 1f, pasta, tema));
            var falha = new[] { ConviteInterfaceNova.TentarDeNovo, ConviteInterfaceNova.AbrirPagina, ConviteInterfaceNova.Recusar };
            Estado(dono, raiz, new(ErroAoBaixar: new HttpRequestException(HttpRequestError.NameResolutionError, "x")), clicar: true, EstadoDoCartao.Falhou,
                Path.Combine(pasta, $"falha-sem-internet-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.SemInternet), falha, EtapaDaInstalacao.Baixando);
            Estado(dono, raiz, new(Autentico: false), clicar: true, EstadoDoCartao.Falhou,
                Path.Combine(pasta, $"falha-assinatura-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.Assinatura), falha, EtapaDaInstalacao.Conferindo);
            Estado(dono, raiz, new(Saida: 1), clicar: true, EstadoDoCartao.Falhou,
                Path.Combine(pasta, $"falha-instalador-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.InstaladorFalhou), falha, EtapaDaInstalacao.Instalando);
            Estado(dono, raiz, new(NaoAparece: true), clicar: true, EstadoDoCartao.Falhou,
                Path.Combine(pasta, $"falha-runtime-ausente-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.RuntimeAusente), falha, EtapaDaInstalacao.Verificando);
            // "já instalado" com os arquivos no lugar: não pede administrador, e nenhuma etapa fica marcada como falha
            Estado(dono, raiz, new(ArquivosNoLugar: true, Saida: InstaladorDoWebView2.JaInstalado), clicar: true, EstadoDoCartao.Falhou,
                Path.Combine(pasta, $"falha-nao-abriu-{tema}.png"), ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.NaoAbriu), falha, semMarca: true);
            // os arquivos sumidos (4.14) e o disco cheio
            Estado(dono, raiz, new(Sumido: true), clicar: false, EstadoDoCartao.Oferta, Path.Combine(pasta, $"conserto-{tema}.png"),
                ConviteInterfaceNova.TextoDoConserto, [ConviteInterfaceNova.ConsertarEInstalar, ConviteInterfaceNova.Recusar]);
            Estado(dono, raiz, new(Sumido: true, Recusado: true), clicar: true, EstadoDoCartao.Falhou, Path.Combine(pasta, $"falha-pedido-recusado-{tema}.png"),
                ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.UacCancelado), falha, EtapaDaInstalacao.PedindoPermissao);
            Estado(dono, raiz, new(Sumido: true, SaidaElevada: 1), clicar: true, EstadoDoCartao.Falhou, Path.Combine(pasta, $"falha-conserto-{tema}.png"),
                ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.ConsertoFalhou), falha, EtapaDaInstalacao.Instalando);
            Estado(dono, raiz, new(SemEspaco: true), clicar: true, EstadoDoCartao.Falhou, Path.Combine(pasta, $"falha-espaco-{tema}.png"),
                ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.SemEspaco, new("C:", 800L << 20, EspacoDoWebView2.MinimoNoWindows)),
                [ConviteInterfaceNova.TentarDeNovo, ConviteInterfaceNova.LiberarEspaco, ConviteInterfaceNova.Recusar]);
        }
        Check(alturas.Count == 1, $"a altura do cartão instalando mudou: {string.Join(", ", alturas)}");
        // letra e largura maiores, como numa tela a 125% e 150%
        Theme.Use(false);
        foreach (var escala in new[] { 1.25f, 1.5f })
            Check(Etapas(dono, raiz, Caminho.Conserto, escala, pasta, $"escala{escala * 100:0}").Count == 1, $"escala {escala}: a altura mudou entre etapas");
        // o "Tamanho do texto" do Windows a 150% e 200%: só a letra cresce. O cartão alarga até o maior título; a linha do comando pode ganhar reticências
        foreach (var letra in new[] { 1.5f, 2f })
        {
            string nome = $"letra{letra * 100:0}";
            Check(Etapas(dono, raiz, Caminho.Conserto, 1f, pasta, nome, letra).Count == 1, $"letra {letra}: a altura mudou entre etapas");
            Estado(dono, raiz, new(Sumido: true), clicar: false, EstadoDoCartao.Oferta, Path.Combine(pasta, $"conserto-{nome}.png"),
                ConviteInterfaceNova.TextoDoConserto, [ConviteInterfaceNova.ConsertarEInstalar, ConviteInterfaceNova.Recusar], letra: letra);
            Estado(dono, raiz, new(Sumido: true, Recusado: true), clicar: true, EstadoDoCartao.Falhou, Path.Combine(pasta, $"falha-pedido-recusado-{nome}.png"),
                ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.UacCancelado), [ConviteInterfaceNova.TentarDeNovo, ConviteInterfaceNova.AbrirPagina, ConviteInterfaceNova.Recusar],
                EtapaDaInstalacao.PedindoPermissao, letra: letra);
        }
        Theme.Use(false);
        Fechar(dono, raiz);
        dono.Close();
        foreach (var preso in Presos) preso.TrySetResult(0);
        Pump(500);
        EspacoDoWebView2.Apagar(raiz); // o instalador pode estar apagando a pasta dele ao mesmo tempo
        Console.WriteLine($"cartao-webview2 OK: estados e etapas nos dois temas sem texto cortado, altura fixa instalando, foco fora dos botões e recusa só pela pessoa. Capturas em {pasta}");
    }

    static readonly ChaveLida RegistroSumido = new("159.0.4402.78", null);

    static ConsertoDoWebView2 Conserto(Func<bool> orfa, Func<string, Task<int>> elevar) => new(
        new RegistroOrfaoDoWebView2(onde => orfa() && onde == ChaveDoWebView2.Maquina32 ? RegistroSumido : null, () => false, _ => false, _ => [], [@"C:\Program Files\Microsoft\EdgeWebView\Application"]),
        elevar);

    static (CartaoDoWebView2 Cartao, FluxoDoWebView2 Fluxo, Func<int> Recusas) Montar(Form dono, string raiz, Roteiro r, Func<bool>? appSaindo = null, float letra = 1f)
    {
        bool runtime = false;
        var nunca = new TaskCompletionSource<int>();
        Presos.Add(nunca);
        var instalador = new InstaladorDoWebView2(
            async (destino, andamento, token) =>
            {
                if (r.ErroAoBaixar != null) throw r.ErroAoBaixar;
                andamento.Report(40);
                await File.WriteAllTextAsync(destino, "falso", token);
            },
            _ => r.Autentico,
            _ => { if (r.InstaladorNaoVolta) return nunca.Task; if (r.Saida == 0 && !r.NaoAparece) runtime = true; return Task.FromResult(r.Saida); },
            () => runtime,
            new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(20)), raiz,
            !r.Sumido && !r.ArquivosNoLugar ? null : Conserto(() => r.Sumido, _ => r.Recusado ? throw new System.ComponentModel.Win32Exception(1223) : r.SaidaElevada is { } saida ? Task.FromResult(saida) : nunca.Task),
            !r.SemEspaco ? null : new EspacoDoWebView2(_ => 800L << 20, raiz, raiz, Path.Combine(raiz, "atualizacao"), () => null, () => false));
        return Cartao(dono, instalador, 1f, appSaindo, letra);
    }

    static (CartaoDoWebView2 Cartao, FluxoDoWebView2 Fluxo, Func<int> Recusas) Cartao(Form dono, InstaladorDoWebView2 instalador, float escala, Func<bool>? appSaindo = null, float letra = 1f)
    {
        int recusas = 0;
        // gravar nunca volta: é o "O app vai reiniciar..." à vista
        var fluxo = new FluxoDoWebView2(instalador, OrigemWebView2.Convite, () => new TaskCompletionSource<string?>().Task, () => true, () => recusas++, (_, _, _) => { });
        var cartao = new CartaoDoWebView2(fluxo, (int)(UiScale.Dp(dono, 360) * escala), appSaindo ?? (() => false), () => { }) { Location = new Point(-8000, 0) };
        // "escala" é a tela (letra e largura juntas); "letra" é só o Tamanho do texto do Windows
        if (escala * letra != 1f) cartao.Font = new Font(cartao.Font.FontFamily, cartao.Font.SizeInPoints * escala * letra);
        return (cartao, fluxo, () => recusas);
    }

    /// <summary>Segura o instalador em cada etapa, confere o cartão e o captura. Devolve as alturas do cartão enquanto instala.</summary>
    static HashSet<int> Etapas(Form dono, string raiz, Caminho caminho, float escala, string pasta, string nome, float letra = 1f)
    {
        bool runtime = false, orfa = caminho == Caminho.Conserto;
        var baixar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primeiro = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var elevado = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var conferir = new ManualResetEventSlim();
        using var sim = new ManualResetEventSlim();
        var instalador = new InstaladorDoWebView2(
            async (destino, andamento, token) =>
            {
                andamento.Report(40);
                await baixar.Task.WaitAsync(token);
                await File.WriteAllTextAsync(destino, "falso", token);
            },
            _ => conferir.Wait(20_000),
            _ => primeiro.Task,
            () => runtime,
            new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(20)), raiz,
            Conserto(() => orfa, _ => { sim.Wait(20_000); return elevado.Task; }));
        var (cartao, fluxo, _) = Cartao(dono, instalador, escala, letra: letra);
        var lista = Lista(cartao);
        var alturas = new HashSet<int>();
        int passo = 0;
        cartao.Show(dono);
        Pump(50);
        var instalar = Botao(cartao, caminho == Caminho.Conserto ? ConviteInterfaceNova.ConsertarEInstalar : ConviteInterfaceNova.InstalarEUsar);
        cartao.ActiveControl = instalar;
        instalar.PerformClick();

        void Na(EtapaDaInstalacao etapa, string rotulo)
        {
            string png = $"{caminho.ToString().ToLowerInvariant()}-{++passo}-{rotulo}-{nome}.png";
            Esperar(() => lista.Etapas.Atual == etapa, $"{png}: veio {lista.Etapas.Atual} ({fluxo.Estado})");
            Pump(150);
            Conferir(cartao, png, comandoInteiro: letra == 1f);
            alturas.Add(cartao.Height);
            var botoes = Todos(cartao).OfType<Button>().Where(b => b.Visible).Select(b => b.Text).ToArray();
            Check(botoes.SequenceEqual([ConviteInterfaceNova.Cancelar]), $"{png}: botões {string.Join(", ", botoes)}");
            bool comando = etapa is EtapaDaInstalacao.PedindoPermissao or EtapaDaInstalacao.Instalando;
            Check(lista.Etapas.Comando != null == comando && (lista.AccessibleDescription != null) == comando, $"{png}: comando \"{lista.Etapas.Comando}\"");
            Check(lista.AccessibleName == lista.Etapas.Descricao && lista.AccessibleName.Contains("em andamento"), $"{png}: leitor de tela \"{lista.AccessibleName}\"");
            Check(lista.Animando == (UiMotion.Enabled || etapa == EtapaDaInstalacao.Instalando), $"{png}: relógio {lista.Animando}");
            Foco(cartao, lista, png);
            Salvar(cartao, Path.Combine(pasta, png));
        }

        Na(EtapaDaInstalacao.Baixando, "baixar");
        cartao.Hide();
        Pump(200);
        Check(!lista.Animando, "com o cartão fora de vista o relógio para");
        cartao.Show();
        Pump(50);
        Check(lista.Animando == UiMotion.Enabled, "de volta à vista o relógio anda");
        baixar.SetResult();
        Na(EtapaDaInstalacao.Conferindo, "conferir");
        conferir.Set();
        if (caminho != Caminho.Conserto)
        {
            Na(EtapaDaInstalacao.Instalando, "instalar");
            orfa = caminho == Caminho.NoMeio; // o registro órfão só aparece na releitura de depois do "já instalado"
            primeiro.SetResult(caminho == Caminho.NoMeio ? InstaladorDoWebView2.JaInstalado : 0);
        }
        if (caminho != Caminho.Direto)
        {
            Na(EtapaDaInstalacao.PedindoPermissao, "permissao");
            sim.Set();
            Na(EtapaDaInstalacao.Instalando, "instalar-com-permissao");
            elevado.SetResult(0);
        }
        Na(EtapaDaInstalacao.Verificando, "verificar");
        runtime = true;
        Esperar(() => fluxo.Estado == EstadoDoCartao.Reiniciando, $"reiniciando: {fluxo.Estado}");
        Pump(150);
        string fim = $"{caminho.ToString().ToLowerInvariant()}-{++passo}-reiniciando-{nome}.png";
        Check(lista.Visible && lista.Etapas.Linhas.All(l => l.Marca == Marca.Feita) && !lista.Animando, $"{fim}: {lista.AccessibleName}");
        Check(Textos(cartao).Contains(ConviteInterfaceNova.Reiniciando), fim);
        Conferir(cartao, fim, comandoInteiro: letra == 1f);
        Salvar(cartao, Path.Combine(pasta, fim));
        cartao.FecharSemGravar();
        primeiro.TrySetResult(0);
        Pump(100);
        return alturas;
    }

    /// <summary>Instalando, o foco não fica em botão: voltar do pedido do Windows reativa a janela, e um Enter cancelaria. O Tab continua chegando ao "Cancelar".</summary>
    static void Foco(CartaoDoWebView2 cartao, ListaDeEtapas lista, string nome)
    {
        SendMessage(cartao.Handle, 0x0006 /* WM_ACTIVATE */, 1, 0);
        Pump(30);
        Check(cartao.ActiveControl == lista && !Todos(cartao).OfType<Button>().Any(b => b.Focused), $"{nome}: ao reativar, o foco foi para {cartao.ActiveControl?.GetType().Name} \"{cartao.ActiveControl?.Text}\"");
        cartao.SelectNextControl(cartao.ActiveControl, forward: true, tabStopOnly: true, nested: true, wrap: true);
        Check(cartao.ActiveControl == Botao(cartao, ConviteInterfaceNova.Cancelar), $"{nome}: o Tab não chegou ao Cancelar");
        cartao.ActiveControl = lista;
    }

    static void Estado(Form dono, string raiz, Roteiro r, bool clicar, EstadoDoCartao esperado, string png, string textoFinal, string[] botoes, EtapaDaInstalacao? falhou = null,
        bool semMarca = false, float letra = 1f)
    {
        var (cartao, fluxo, _) = Montar(dono, raiz, r, letra: letra);
        bool ativou = false;
        cartao.Activated += (_, _) => ativou = true; // vale também com o processo de teste em segundo plano
        cartao.Show(dono);
        Pump(100);
        Check(GetForegroundWindow() != cartao.Handle && !ativou, "o cartão não pode tomar o foco ao aparecer");
        Check(cartao.AcceptButton == null && !cartao.ShowInTaskbar, "sem botão padrão e fora da barra de tarefas");
        if (clicar)
        {
            var instalar = Botao(cartao, r.Sumido ? ConviteInterfaceNova.ConsertarEInstalar : ConviteInterfaceNova.InstalarEUsar);
            cartao.ActiveControl = instalar;
            instalar.PerformClick();
            Check(cartao.ActiveControl is not Button, "nenhum botão pode ficar com o foco: ele cairia em Cancelar, e um Enter segurado cancelaria");
        }
        Esperar(() => fluxo.Estado == esperado, $"{Path.GetFileName(png)}: esperado {esperado}, veio {fluxo.Estado}");
        Pump(200);
        Check(Textos(cartao).Contains(textoFinal), $"{Path.GetFileName(png)}: texto \"{string.Join(" / ", Textos(cartao))}\"");
        var visiveis = Todos(cartao).OfType<Button>().Where(b => b.Visible).Select(b => b.Text).ToArray();
        Check(visiveis.SequenceEqual(botoes), $"{Path.GetFileName(png)}: botões {string.Join(", ", visiveis)}");
        var lista = Lista(cartao);
        var marcada = lista.Etapas.Linhas.Where(l => l.Marca == Marca.Falhou).Select(l => (EtapaDaInstalacao?)l.Etapa).SingleOrDefault();
        Check(lista.Visible == (falhou != null || semMarca) && marcada == falhou && !lista.Animando && (!lista.Visible || lista.Etapas.Comando == null),
            $"{Path.GetFileName(png)}: lista {lista.Visible}, falhou em {marcada}");
        Check(!Todos(cartao).OfType<Button>().Any(b => b.Focused), $"{Path.GetFileName(png)}: botão com o foco");
        Conferir(cartao, png, comandoInteiro: letra == 1f);
        Salvar(cartao, png);
        cartao.FecharSemGravar();
        Pump(100);
        Check(cartao.IsDisposed || !cartao.Visible, "deveria ter fechado");
    }

    /// <param name="comandoInteiro">Com a letra maior que a tela, só a linha do comando pode ganhar reticências.</param>
    static void Conferir(CartaoDoWebView2 cartao, string nome, bool comandoInteiro)
    {
        nome = Path.GetFileName(nome);
        foreach (var c in Todos(cartao).Where(c => c.Visible))
        {
            if (c is Label l) Check(l.GetPreferredSize(new Size(l.MaximumSize.Width, 0)).Height <= l.Height && l.GetPreferredSize(new Size(l.MaximumSize.Width, 0)).Width <= l.Width, $"{nome}: texto cortado \"{l.Text}\"");
            if (c is Button b) Check(b.PreferredSize.Width <= b.Width && b.PreferredSize.Height <= b.Height, $"{nome}: botão cortado \"{b.Text}\"");
            if (c is ListaDeEtapas lista)
                foreach (var (texto, precisa, tem) in lista.Medidas())
                    Check(precisa <= tem || !comandoInteiro && texto == ConviteInterfaceNova.Comando, $"{nome}: \"{texto}\" precisa de {precisa} e tem {tem}");
            Check(c.Parent!.ClientRectangle.Contains(c.Bounds), $"{nome}: \"{c.Text}\" ({c.GetType().Name}) sai do contêiner: {c.Bounds} em {c.Parent.ClientRectangle}");
        }
    }

    static void Salvar(Form cartao, string png)
    {
        using var imagem = new Bitmap(cartao.Width, cartao.Height);
        cartao.DrawToBitmap(imagem, new Rectangle(Point.Empty, cartao.Size));
        imagem.Save(png, ImageFormat.Png);
    }

    static void Esperar(Func<bool> pronto, string motivo)
    {
        var fim = Environment.TickCount64 + 10_000;
        while (!pronto() && Environment.TickCount64 < fim) Pump(20);
        Check(pronto(), motivo);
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
    static ListaDeEtapas Lista(Control c) => Todos(c).OfType<ListaDeEtapas>().Single();

    static void Pump(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}
