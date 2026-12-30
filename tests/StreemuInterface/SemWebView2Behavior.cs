using System.Reflection;
using Streemu;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;

/// <summary>
/// --sem-webview2-check (spec 048, F1): o PC sem o runtime da WebView2 (STREEMU_TEST_SEM_WEBVIEW2=1, que antes nenhum teste usava). Os três lugares que usam a WebView2 caem para o
/// WinForms, sem exceção nem janela de erro: o cartão da insígnia volta ao desenho em GDI (com a arte embutida da Mumu brilhante, sem rede), a revelação abre a versão simples
/// e o Fichário mostra o rótulo que diz o que fazer. Tudo fora da tela (x=-8000; o cartão, em x=-5000 pelo STREEMU_TEST_FOTO), sem player e sem estado salvo (STREEMU_NOSTATE=1 do executor).
/// </summary>
static class SemWebView2Behavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags Estatico = BindingFlags.Static | BindingFlags.NonPublic;
    static readonly List<string> Erros = [];

    public static void Run()
    {
        Environment.SetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2", "1");
        Environment.SetEnvironmentVariable("STREEMU_TEST_FOTO", "1"); // o cartão nasce fora da tela (x=-5000), como na vitrine
        Environment.SetEnvironmentVariable("STREEMU_TEST_FICHARIO", "1");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Erros.Add($"exceção na thread da tela: {e.Exception.GetType().Name}: {e.Exception.Message}");
        TaskScheduler.UnobservedTaskException += (_, e) => Erros.Add($"exceção sem dono: {e.Exception.GetBaseException().Message}");

        var disponivel = typeof(CartaoDaInsignia).Assembly.GetType("Streemu.Ui.Insignias.InsigniaInterativa")!.GetMethod("Disponivel", BindingFlags.Public | BindingFlags.Static)!;
        Check(!(bool)disponivel.Invoke(null, null)!,"STREEMU_TEST_SEM_WEBVIEW2=1 deveria fingir que o runtime não existe");

        using var dono = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(900, 600), ShowInTaskbar = false };
        dono.Show();
        Cartao(dono);
        Revelacao(dono);
        dono.Close();
        Fichario();
        OpcaoDeSistema();

        GC.Collect(); GC.WaitForPendingFinalizers();
        Pump(200);
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("sem-webview2-check OK: cartão em GDI, revelação simples, rótulo do fichário e a opção de Sistema, sem exceção nem janela de erro.");
    }

    // spec 053, 4.13: sem o runtime, "Interface antiga" mostra a escolha da conta; quem está na nova pela conta vê o botão Instalar
    static void OpcaoDeSistema()
    {
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += (_, _) =>
        {
            try
            {
                void Atualizar() => form.GetType().GetMethod("AtualizarOpcaoInterfaceNova", Hidden)!.Invoke(form, null);
                var opcao = Campo<CheckBox>(form, "_interfaceAntigaOpcao");
                var nota = Campo<Label>(form, "_interfaceNovaNota");
                var botao = Campo<Button>(form, "_interfaceNovaTentar");

                ChaveInterfaceWeb.DefinirConvite(new(Convite: false, Aceita: true));
                Atualizar();
                Check(!opcao.Checked && opcao.Enabled, "conta liberada sem o runtime: Interface antiga desligada, para a pessoa poder ligar");
                Check(nota.Text == ConviteInterfaceNova.OpcaoFaltaWebView2 && Campo<bool>(form, "_interfaceNovaTentarNaTela") && botao.Text == ConviteInterfaceNova.Instalar && botao.Enabled,
                    $"a nota diz o que falta e há o Instalar: \"{nota.Text}\", \"{botao.Text}\"");

                // o botão segue o caminho de desligar a opção, com os mesmos bloqueios (aqui um pedido de assistir pendente; sem ele abriria o cartão na tela)
                Set(form, "_pendingWatch", "alguem");
                typeof(Control).GetMethod("OnClick", Hidden)!.Invoke(botao, [EventArgs.Empty]);
                Check(Campo<string?>(form, "_erroInterfaceNova") != null && Campo<Form?>(form, "_conviteInterface") == null, "com o app ocupado o Instalar avisa e não abre o cartão");
                Set(form, "_pendingWatch", null);
                Atualizar();

                ChaveInterfaceWeb.DefinirConvite(new(Convite: false, Aceita: false, Escolheu: true));
                Atualizar();
                Check(opcao.Checked && nota.Text == ConviteInterfaceNova.OpcaoDicaSemRuntime && !Campo<bool>(form, "_interfaceNovaTentarNaTela"),
                    $"quem escolheu a antiga: opção ligada e sem botão: \"{nota.Text}\"");
            }
            catch (Exception e) { falha = e; }
            finally { ChaveInterfaceWeb.ReiniciarParaTeste(); form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static void Cartao(Form dono)
    {
        CartaoDaInsignia.Mostrar(dono, new Rectangle(-7900, 100, 40, 40), "mumu-shiny");
        var cartao = Campo<CartaoDaInsignia?>(typeof(CartaoDaInsignia), "_aberto") ?? throw new InvalidOperationException("o cartão não abriu");
        Check(!Campo<bool>(cartao, "_modoInsignia") && Campo<object?>(cartao, "_insignia") == null, "sem runtime o cartão não pode entrar no modo da insígnia interativa");
        Check(cartao.Controls.Contains(Campo<Control>(cartao, "_fechar")), "o cartão em GDI tem o seu próprio botão de fechar (na insígnia interativa o X é da página)");
        var limite = Environment.TickCount64 + 10_000;
        while (Campo<bool>(cartao, "_carregando") && Environment.TickCount64 < limite) Pump(20);
        Check(!Campo<bool>(cartao, "_carregando"), "a arte do cartão em GDI não carregou em 10 s");
        Check(!Campo<bool>(cartao, "_falhou") && Campo<Bitmap?>(cartao, "_arte") != null, "o cartão em GDI deveria ter a arte embutida da insígnia (sem a linha de falha)");
        cartao.Close();
        Pump(100);
        Check(Campo<CartaoDaInsignia?>(typeof(CartaoDaInsignia), "_aberto") is not { IsDisposed: false }, "o cartão deveria ter fechado");
    }

    static void Revelacao(Form dono)
    {
        bool fechou = false;
        var item = new ItemDaRevelacao("mumu-shiny", "Mumu brilhante", "Uma frase.", "unica", "https://insignia.streemu.invalid/mumu-shiny/", null);
        JanelaDeRevelacao.Mostrar(dono, [item], false, _ => { }, () => fechou = true);
        var janela = Campo<JanelaDeRevelacao?>(typeof(JanelaDeRevelacao), "_aberta") ?? throw new InvalidOperationException("a revelação não abriu");
        Check(Campo<object?>(janela, "_insignia") == null, "sem runtime a revelação não pode subir uma WebView2");
        var verso = Campo<Control?>(janela, "_verso");
        var dica = Campo<Label?>(janela, "_dica");
        Check(verso != null && verso.Visible && janela.Controls.Contains(verso), "a revelação simples deveria mostrar a insígnia de costas");
        Check(dica != null && dica.Text.Contains("clique na insígnia para virar", StringComparison.OrdinalIgnoreCase), $"o texto da revelação simples mudou: \"{dica?.Text}\"");
        janela.Close();
        Pump(100);
        Check(fechou, "fechar a revelação deveria avisar quem a abriu");
    }

    static void Fichario()
    {
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += (_, _) =>
        {
            try
            {
                // o que MostrarFichario faz depois das guardas (a conta de teste local não precisa passar por elas): só o fichário à vista, e o ApplyView sincroniza a página
                foreach (var nome in new[] { "_preparationView", "_stageView", "_settingsView", "_filmeView", "_arquivosView", "_gruposView", "_novidadesView", "_mumuView", "_apoiarView" }) Set(form, nome, false);
                Set(form, "_ficharioView", true);
                form.GetType().GetMethod("ApplyView", Hidden)!.Invoke(form, null);
                Pump(100);
                var aviso = Campo<Label?>(form, "_ficharioAviso");
                Check(aviso != null, "sem runtime o fichário deveria mostrar o rótulo");
                Check(aviso!.Text.Contains("Microsoft Edge WebView2") && aviso.Text.Contains("Instale"), $"o rótulo deveria dizer o motivo e o que fazer: \"{aviso.Text}\"");
                Check(Campo<object?>(form, "_ficharioWeb") == null, "sem runtime o fichário não pode subir uma WebView2");
                Check(Campo<Panel>(form, "_ficharioHost").Controls.Contains(aviso), "o rótulo deveria estar na área do fichário");
            }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static void Pump(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static T Campo<T>(object o, string nome) => (T)o.GetType().GetField(nome, Hidden)!.GetValue(o)!;
    static T Campo<T>(Type tipo, string nome) => (T)tipo.GetField(nome, Estatico)!.GetValue(null)!;
    static void Set(object o, string nome, object? valor) => o.GetType().GetField(nome, Hidden)!.SetValue(o, valor);
    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}
