using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Ui.Web;

// Interface só web (spec 048): com ela, nenhum caminho abre janela do WinForms. Aqui ficam as regras puras (RegraDaInterface, a pergunta fora de vista, o menu do sino, o convite) e a trava
// que varre app/Streemu atrás de janela, caixa ou menu do WinForms novo. Nada abre janela, navegador nem rede.
static class CasosDoIsolamento
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    /// <summary>
    /// Todo uso de janela, caixa ou menu do WinForms que existe em app/Streemu, com quantos são e por que ficam. "reserva": só sem a interface nova (chave desligada, sem WebView2, casca caída);
    /// "nativo de propósito": do Windows ou por cima do jogo; "em migração": tem fatia própria.
    /// </summary>
    static readonly (string Arquivo, int Usos, string Motivo)[] Permitidos =
    [
        ("Filme/AssistirTransmissao.cs", 2, "nativo de propósito: o vídeo da transmissão do filme (a janela solta é dos testes)"),
        ("Filme/CinemaMotor.Cinema.cs", 1, "nativo de propósito: o vídeo da transmissão encaixado na tela do filme"),
        ("Filme/CinemaMotor.cs", 2, "nativo de propósito: seletor do arquivo do filme"),
        ("Filme/CinemaMotor.Fila.cs", 1, "nativo de propósito: seletor de arquivos da fila"),
        ("Filme/FilmeTela.cs", 1, "reserva: a janela dos testes do filme (JanelaFilmeTeste)"),
        ("Filme/StreamTela.cs", 1, "nativo de propósito: o vídeo da transmissão do filme, encaixado no palco"),
        ("MainForm.cs", 1, "nativo de propósito: a janela principal"),
        ("MainForm.Apelidos.cs", 2, "reserva: só quando o menu não é o da página (MenuNaPagina falso)"),
        ("MainForm.ArquivosTela.cs", 3, "reserva: tela Arquivos do WinForms (e o seletor de pasta)"),
        ("MainForm.ArquivosWeb.cs", 1, "nativo de propósito: seletor de arquivos"),
        ("MainForm.Atividades.cs", 1, "reserva: o painel de atividade; com a interface só web é o submenu do sino"),
        ("MainForm.Avatar.cs", 1, "nativo de propósito: seletor de imagem"),
        ("MainForm.Foto.cs", 1, "reserva: o motivo da recusa na escolha de foto pelo botão do WinForms"),
        ("MainForm.AvisosWeb.cs", 2, "reserva"),
        ("MainForm.BarraWeb.cs", 1, "reserva: o sino sem a interface nova"),
        ("MainForm.Conta.cs", 2, "reserva: Perfil do WinForms"),
        ("MainForm.ConviteInterface.cs", 4, "reserva: o convite só aparece sem a interface nova (o cartão simples e o que instala o WebView2)"),
        ("MainForm.Denuncia.cs", 3, "reserva"),
        ("MainForm.Filme.cs", 2, "só teste: a janela do filme (STREEMU_TEST_DIR)"),
        ("MainForm.Firewall.cs", 4, "reserva: atrás de CascaAVista e InterfaceSoWeb"),
        ("MainForm.Grupo.cs", 2, "nativo de propósito: menu da bandeja; a dica é reserva"),
        ("MainForm.Grupos.cs", 2, "reserva"),
        ("MainForm.Insignias.cs", 5, "só teste: a vitrine de insígnias, que desliga a interface nova"),
        ("MainForm.Janela.cs", 1, "reserva: a barra flutuante do WinForms (e o deslize dela ao abrir ou recolher a barra de sempre)"),
        ("MainForm.LinkDaLive.cs", 1, "reserva: a pergunta antes de entrar por um link de live, só sem a interface nova (MenuNaPagina falso)"),
        ("MainForm.MenusWeb.cs", 2, "nativo de propósito: a janela de página; o menu é reserva quando a página não sobe"),
        ("MainForm.MinhaLive.cs", 2, "nativo de propósito: o selo por cima do jogo; a caixa de encerrar é reserva"),
        ("MainForm.ModulosWeb.cs", 2, "reserva: DialogoNativo, o último recurso"),
        ("MainForm.Nome.cs", 2, "reserva: só com a chave da interface nova desligada"),
        ("MainForm.Pesquisa.cs", 2, "reserva: com a interface só web o convite espera a casca à vista e sai nela"),
        ("MainForm.Privada.cs", 2, "reserva: sem o motor web (a casca não pode abrir)"),
        ("MainForm.PrivadaTeste.cs", 3, "só teste: fotos da privada"),
        ("MainForm.SandboxTelaCheia.cs", 3, "só sandbox: o fundo magenta da prova de tela cheia"),
        ("MainForm.SobreDiagnostico.cs", 2, "reserva: atrás de CascaAVista e InterfaceSoWeb"),
        ("MainForm.Sugestao30Fps.cs", 1, "nativo de propósito: oferta por cima do jogo"),
        ("MainForm.Telemetria.cs", 2, "reserva: a nota do problema, só sem a interface só web"),
        ("MainForm.Silencio.cs", 1, "reserva: o sino da barra do WinForms"),
        ("Program.cs", 3, "nativo de propósito: aviso antes da janela, a própria janela principal e o processo de teste com janela"),
        ("Telemetria/TelaDoHistoricoDeEnvios.cs", 6, "reserva: a marcação só abre janela sem a interface só web"),
        ("Ui/AtividadesPopup.cs", 1, "reserva"),
        ("Ui/CategoryPicker.cs", 1, "reserva: o menu de categorias das Configurações do WinForms"),
        ("Ui/ConvidadosForm.cs", 1, "reserva"),
        ("Ui/DenunciaForm.cs", 1, "reserva"),
        ("Ui/EnviarArquivoView.cs", 1, "reserva: seletor de arquivos"),
        ("Ui/GoLiveForm.cs", 1, "reserva: hoje só o teste da privada a abre"),
        ("Ui/GruposView.cs", 3, "reserva"),
        ("Ui/Insignias/CartaoDaInsignia.cs", 2, "reserva: o cartão das telas do WinForms"),
        ("Ui/Insignias/JanelaDeRevelacao.cs", 3, "reserva: com a interface nova a revelação é a do fichário da casca"),
        ("Ui/ListaDeAmigosPopup.cs", 1, "reserva"),
        ("Ui/LiveBadge.cs", 1, "nativo de propósito: selo por cima do jogo"),
        ("MainForm.Reacoes.cs", 1, "nativo de propósito: as mensagens da live sobre o jogo de quem transmite"),
        ("Ui/Reacoes/JanelaDeReacoes.cs", 1, "nativo de propósito: a própria janela das mensagens, só desenho, sem teclado nem mouse"),
        ("Ui/Web/PalcoWeb.Reacoes.cs", 1, "nativo de propósito: as mensagens sobre o vídeo, que a página não alcança"),
        ("Ui/LiveHeaderOverlay.cs", 1, "palco: reserva de quando a casca não serve"),
        ("Ui/NovidadesPilulas.cs", 1, "reserva"),
        ("Ui/PlayerOverlay.cs", 5, "palco: reserva de quando a casca não serve (a barra do player e as faixas dela)"),
        ("Ui/QualityPillOverlay.cs", 1, "palco: reserva de quando a casca não serve"),
        ("Ui/RosterPopup.cs", 1, "palco: reserva de quando a casca não serve"),
        ("Ui/SeletorDeAmigo.cs", 1, "reserva: a lista da tela Arquivos do WinForms"),
        ("Ui/SideFlyout.cs", 1, "reserva"),
        ("Ui/SugestaoFpsOverlay.cs", 1, "nativo de propósito: oferta por cima do jogo"),
        ("Ui/Web/CartaoDoWebView2.cs", 1, "reserva: o cartão de quem está sem o WebView2, onde não há página para desenhá-lo"),
        ("Ui/Web/JanelaDePagina.cs", 1, "nativo de propósito: a janela que desenha a página"),
        ("Ui/Web/JanelasDoPalco.cs", 2, "nativo de propósito: a faixa de controles sobre o vídeo e a janela pequena, as duas com a página dentro"),
        ("Ui/Web/PalcoWeb.cs", 4, "nativo de propósito: a faixa sobre o vídeo e a janela pequena; o menu é reserva quando a casca morre com a live aberta"),
    ];

    // caixas e menus; janela declarada (class X : Form), criada (new XxxForm, new Form, Form f = new()), mostrada com dono (.Show(this)) e menu de tipo implícito (ContextMenuStrip m = new())
    static readonly Regex Uso = new(@"MessageBox\.Show\b|ShowDialog\s*\(|new\s+(?:[\w.]+\.)?ContextMenuStrip\b|new\s+(?:[\w.]+\.)?ToolStripDropDown(?:Menu)?\b|\bclass\s+\w+[^\n{;]*:\s*(?:System\.Windows\.Forms\.)?Form\b"
        + @"|\bnew\s+(?:[\w.]+\.)?\w*Form\b(?=\s*(?:[({]|$))|\b(?:\w*Form|ContextMenuStrip|ToolStripDropDown(?:Menu)?)\??\s+\w+\s*=\s*new\s*\(|\.Show\(\s*(?:this|dono|owner)\s*\)");

    static readonly Regex Declaracao = new(@"\bclass\s+(\w+)[^\n{;]*?:\s*(?:System\.Windows\.Forms\.)?(\w+)");

    static IEnumerable<string> SemComentarios(IEnumerable<string> linhas) => linhas.Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)).Select(l => Regex.Replace(l, @"\s//.*$", ""));

    /// <summary>As janelas do app cujo nome não termina em Form (SideFlyout, RosterPopup...), incluídas as que herdam de outra janela dele: o <see cref="Uso"/> não as reconhece pelo nome.</summary>
    static string[] JanelasSemSufixo(IEnumerable<string> linhas)
    {
        var declaradas = SemComentarios(linhas).SelectMany(l => Declaracao.Matches(l)).Select(m => (Nome: m.Groups[1].Value, Base: m.Groups[2].Value)).ToList();
        var janelas = new HashSet<string>(StringComparer.Ordinal) { "Form" };
        while (declaradas.Count(d => janelas.Contains(d.Base) && janelas.Add(d.Nome)) > 0) { }
        return janelas.Where(n => n != "MainForm" && !n.EndsWith("Form", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>Além do <see cref="Uso"/>: a criação das janelas sem o sufixo Form e o <c>x.Show()</c> sem dono quando <c>x</c> é declarado no mesmo arquivo como janela (um <c>Show()</c> de controle não conta).</summary>
    static int Contar(IEnumerable<string> linhas, string[]? janelas = null)
    {
        var codigo = SemComentarios(linhas).ToList();
        int usos = codigo.Sum(l => Uso.Matches(l).Count);
        string tipos = @"(?:\w*Form" + (janelas is { Length: > 0 } ? "|" + string.Join("|", janelas) : "") + ")";
        if (janelas is { Length: > 0 })
        {
            string sem = "(?:" + string.Join("|", janelas) + ")";
            var criacao = new Regex($@"\bnew\s+(?:[\w.]+\.)?{sem}\b(?=\s*(?:[({{]|$))|\b{sem}\??\s+\w+\s*=\s*new\s*\(");
            usos += codigo.Sum(l => criacao.Matches(l).Count);
        }
        var declarada = new Regex($@"\b(\w+)\s*=\s*(?:\w+\s*=\s*)?new\s+(?:[\w.]+\.)?{tipos}\b|\b{tipos}\??\s+(\w+)\b");
        var variaveis = codigo.SelectMany(l => declarada.Matches(l)).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToHashSet(StringComparer.Ordinal);
        return usos + codigo.Sum(l => Regex.Matches(l, @"\b(\w+)\??\.Show\(\s*\)").Count(m => variaveis.Contains(m.Groups[1].Value)));
    }

    static string PastaDoApp()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "app", "Streemu");
            if (File.Exists(Path.Combine(p, "Streemu.csproj"))) return p;
        }
        throw new Exception("não achei app/Streemu a partir da pasta atual: rode o teste de dentro do repositório");
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("isolamento-nenhuma-janela-winforms-nova", () =>
        {
            var app = PastaDoApp();
            var achados = new Dictionary<string, int>(StringComparer.Ordinal);
            var fontes = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
                .Select(a => (Nome: Path.GetRelativePath(app, a).Replace('\\', '/'), Linhas: File.ReadAllLines(a)))
                .Where(f => !f.Nome.StartsWith("obj/", StringComparison.Ordinal) && !f.Nome.StartsWith("bin/", StringComparison.Ordinal))
                .ToList();
            var janelas = JanelasSemSufixo(fontes.SelectMany(f => f.Linhas));
            foreach (var (nome, linhas) in fontes)
            {
                int usos = Contar(linhas, janelas);
                if (usos > 0) achados[nome] = usos;
            }
            var problemas = new List<string>();
            foreach (var (nome, usos) in achados)
            {
                int permitidos = Permitidos.FirstOrDefault(p => p.Arquivo == nome).Usos;
                if (usos > permitidos) problemas.Add($"{nome}: {usos} uso(s), a lista permite {permitidos}. Com a interface nova, use AbrirMenuDoApp, Dialogos/PerguntarNoAppAsync ou Notify; se for reserva ou nativo de propósito, acrescente à lista de tests/Insignias/CasosDoIsolamento.cs com o motivo");
            }
            foreach (var (nome, usos, _) in Permitidos)
                if (achados.GetValueOrDefault(nome) < usos) problemas.Add($"{nome}: a lista diz {usos} uso(s) e há {achados.GetValueOrDefault(nome)}. Atualize ou apague a linha em tests/Insignias/CasosDoIsolamento.cs");
            Exige(problemas.Count == 0, string.Join(" | ", problemas));
        });

        caso("isolamento-trava-pega-o-que-deve", () =>
        {
            Exige(Contar(["MessageBox.Show(this, x);", "using var m = new System.Windows.Forms.ContextMenuStrip();", "new ToolStripDropDown()", "sealed class Janela : Form { }", "f.ShowDialog(this)"]) == 5, "caixa, menus, classe e ShowDialog contam");
            Exige(Contar(["var f = new Form", "x = new ConvidadosForm(a, b);", "new System.Windows.Forms.Form { Text = t }", "readonly ContextMenuStrip _m = new();", "Form f = new();", "f.Show(this);", "janela.Show( dono );"]) == 7, "janela criada, mostrada com dono e menu implícito contam");
            Exige(Contar(["// MessageBox.Show(x)", "/// <c>new ContextMenuStrip</c>", "var a = 1; // f.ShowDialog()", "partial class MainForm", "class X : FormaDaPonte", "new FormaDaPonte()", "ConvidadosForm? _f;", "menu.Show(this, ponto);", "tip.Show(texto, this);"]) == 0, "comentário e nome parecido não contam");
            var janelas = JanelasSemSufixo(["class Aviso : Form", "sealed class Outro : Aviso", "class Caixa : Panel", "class MainForm : Form", "class MinhaForm : Form"]);
            Exige(janelas.Order().SequenceEqual(["Aviso", "Outro"]), "janelas sem sufixo Form, com herança");
            Exige(Contar(["var a = new Aviso();", "Outro? _o;", "_o = new Outro { X = 1 };", "readonly Aviso _b = new();", "a.Show();", "_o?.Show();", "painel.Show();", "Show();", "new Caixa()"], ["Aviso", "Outro"]) == 5, "criação e Show sem dono das janelas contam; o de controle não");
        });

        caso("isolamento-regra-so-web", () =>
        {
            Exige(RegraDaInterface.SoWeb(true, true, true, true, false), "chave, WebView2, pacote e casca de pé: só web");
            Exige(!RegraDaInterface.SoWeb(false, true, true, true, false), "chave desligada: a interface de sempre");
            Exige(!RegraDaInterface.SoWeb(true, false, true, true, false), "sem WebView2");
            Exige(!RegraDaInterface.SoWeb(true, true, false, true, false), "build sem a página");
            Exige(!RegraDaInterface.SoWeb(true, true, true, false, false), "a casca desistiu na sessão");
            Exige(!RegraDaInterface.SoWeb(true, true, true, true, true), "a janela de página desistiu");
            Exige(!RegraDaInterface.BarraFlutuantePodeAbrir(true, false), "só web com a barra web subindo: a flutuante não abre");
            Exige(RegraDaInterface.BarraFlutuantePodeAbrir(true, true) && RegraDaInterface.BarraFlutuantePodeAbrir(false, false), "a barra web desistiu, ou interface de sempre: abre");
            Exige(!RegraDaInterface.OpcionalPodeAbrir(true, false), "só web e fora de vista: nota e pesquisa não abrem");
            Exige(RegraDaInterface.OpcionalPodeAbrir(true, true) && RegraDaInterface.OpcionalPodeAbrir(false, false), "à vista, ou na interface de sempre, como antes");
        });

        caso("isolamento-prazo-da-barra", () =>
        {
            long agora = 0;
            var p = new PrazoDaBarraPronta(10_000, 2_000);
            // tiques de 80 ms até pedir a conferência (devolve quanto tempo à vista passou) ou até o limite (-1)
            long Correr(long ms, bool aVista = true)
            {
                for (long t = 80; t <= ms; t += 80) { agora += 80; if (p.Tique(agora, aVista)) return t; }
                return -1;
            }
            void Do0() => p.Iniciar(agora);

            Do0();
            Exige(Correr(20_000) == 10_000 && !p.Conferiu(SondagemDaBarra.Ruim), "página quebrada: confere aos 10 s, e uma só não desiste");
            Exige(Correr(20_000) == 2_000 && p.Conferiu(SondagemDaBarra.Ruim), "a segunda ruim, 2 s depois, desiste");

            Do0();
            Exige(Correr(20_000) == 10_000 && !p.Conferiu(SondagemDaBarra.Escondida), "coberta por um jogo: não conta");
            Exige(Correr(20_000) == 10_000 && !p.Conferiu(SondagemDaBarra.Ruim), "e recomeça do zero, sem herdar ruim");
            Exige(Correr(20_000) == 2_000 && !p.Conferiu(SondagemDaBarra.Escondida), "coberta entre as duas: zera as duas");
            Exige(Correr(20_000) == 10_000, "outra vez do zero");

            Do0();
            Exige(Correr(9_600) == -1 && Correr(1_000, aVista: false) == -1, "minimizada perto do prazo");
            Exige(Correr(20_000) == 10_000, "a volta recomeça a contagem do zero");

            Do0();
            Correr(20_000);
            Correr(80, aVista: false);
            Exige(!p.Conferiu(SondagemDaBarra.Ruim) && Correr(20_000) == 10_000, "o resultado de uma conferência que saiu de vista no meio é velho: nem conta como a primeira ruim");

            Do0();
            Correr(4_000);
            agora += 3_600_000;
            Exige(!p.Tique(agora, true), "o PC que dormiu não gasta o prazo");
            Exige(Correr(20_000) > 5_000, "e ainda falta o resto");
        });

        caso("isolamento-marcacao-pendente", () =>
        {
            var p = new MarcacaoPendente();
            var cedo = new DateTime(2026, 12, 23, 20, 0, 0);
            var tarde = cedo.AddMinutes(5);
            var agora = tarde;
            Exige(!p.Tem && p.Tirar(true, agora) == null, "começa vazia");
            p.Guardar(cedo); p.Guardar(tarde); p.Guardar(cedo);
            Exige(p.Tirar(false, agora) == null && p.Tem, "fora de vista a pendência fica");
            Exige(p.Tirar(true, agora) == tarde, "vale a mais nova");
            Exige(!p.Tem && p.Tirar(true, agora) == null, "uma pergunta só");
            var depois = agora + MarcacaoPendente.EsperaDeNovaTentativa;
            p.Guardar(tarde, depois);
            Exige(p.Tirar(true, agora) == null && p.Tirar(true, depois.AddSeconds(-1)) == null && p.Tem, "não apareceu: só tenta de novo depois da espera");
            Exige(p.Tirar(true, depois) == tarde, "passada a espera, pergunta");
            p.Guardar(cedo); p.Descartar();
            Exige(!p.Tem, "perguntada na hora, não sobra pendência");
        });

        caso("isolamento-convite-com-a-interface-ja-ligada", () =>
        {
            var convite = new InterfaceNovaDaConta(true, false);
            Exige(ConviteInterfaceNova.PodeConvidar(convite, null, false, true), "desligada e com convite: convida");
            Exige(!ConviteInterfaceNova.PodeConvidar(convite, null, false, true, jaLigada: true), "já ligada por qualquer caminho: não");
            Exige(!ConviteInterfaceNova.PodeConvidar(convite, " Web ", false, true), "STREEMU_UI=web: não");
            Exige(!ConviteInterfaceNova.Deve(convite, null, false, true, ConviteInterfaceNova.Espera, false, jaLigada: true), "e nem depois da espera");
        });

        caso("isolamento-pergunta-fora-de-vista-nao-vai-ao-windows", () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null); // o caso bloqueia esperando as respostas: a continuação não pode ir para a thread dele
            try
            {
                var pergunta = new DialogoWeb("t", "x", [new("sim", "Sim", TipoDeBotao.Primario)]) { Global = true };
                int nativo = 0, canceladas = 0;
                var respostas = new List<TaskCompletionSource<RespostaDoDialogo?>>();
                bool soWeb = true;
                var dialogos = new DialogosDaCasca(() => false, (_, _) => false, _ => { nativo++; return null; }, _ => { }, acao => acao())
                {
                    Fora = (_, _) => { if (!soWeb) return null; var t = new TaskCompletionSource<RespostaDoDialogo?>(); respostas.Add(t); return t.Task; },
                    CancelarFora = _ => canceladas++,
                };

                var primeira = dialogos.PerguntarAsync(pergunta);
                Exige(nativo == 0 && respostas.Count == 1 && dialogos.Perguntando, "encaminhada, sem diálogo do Windows");
                respostas[0].SetResult(new("sim", null));
                Exige(primeira.GetAwaiter().GetResult() == "sim" && !dialogos.Perguntando, "a resposta de lá volta a quem perguntou");

                var segunda = dialogos.PerguntarAsync(pergunta);
                dialogos.Cancelar(pergunta);
                Exige(segunda.GetAwaiter().GetResult() == null && canceladas == 1, "cancelar alcança a encaminhada");

                var opcional = dialogos.PerguntarAsync(pergunta with { Opcional = true });
                Exige(opcional.GetAwaiter().GetResult() == null && respostas.Count == 2 && nativo == 0, "a opcional não é encaminhada");

                soWeb = false;
                dialogos.PerguntarAsync(pergunta).GetAwaiter().GetResult();
                Exige(nativo == 1, "na interface de sempre segue o diálogo do Windows");
            }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        caso("isolamento-pergunta-que-nao-apareceu", () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                var prazos = new List<Action>();
                var abertas = new List<string>();
                var dialogos = new DialogosDaCasca(() => true, (tipo, dados) => { if (tipo == DialogosDaCasca.EventoAbrir) abertas.Add((string)dados["id"]!); return true; },
                    _ => throw new Exception("a opcional não vai ao Windows"), _ => { }, acao => acao())
                { Depois = (_, acao) => prazos.Add(acao) };
                var opcional = new DialogoWeb("t", "x", [new("sim", "Sim", TipoDeBotao.Primario)]) { Opcional = true };

                var sumiu = dialogos.PerguntarSeApareceuAsync(opcional);
                prazos[^1]();
                Exige(sumiu.GetAwaiter().GetResult() == (null, false), "sem confirmação no prazo: não apareceu");

                var cancelada = dialogos.PerguntarSeApareceuAsync(opcional);
                dialogos.Abriu(abertas[^1]);
                prazos[^1]();
                dialogos.Responder(abertas[^1], null, null);
                Exige(cancelada.GetAwaiter().GetResult() == (null, true), "cancelada pela pessoa: apareceu");

                var respondida = dialogos.PerguntarSeApareceuAsync(opcional);
                dialogos.Responder(abertas[^1], "sim", null);
                Exige(respondida.GetAwaiter().GetResult() == ("sim", true), "responder sem o dialogo.aberto também conta");
            }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        caso("isolamento-menu-do-sino", () =>
        {
            int ligou = 0;
            var atividades = Enumerable.Range(1, 12).Select(i => ($"amigo {i} entrou", "agora", (string?)null)).ToList();
            var prazos = new List<(string, Action)> { ("1 hora", () => { }) };
            var itens = AvisosDaPonte.MenuDoSino(atividades, "vazio", true, true, () => ligou++, prazos, false, () => { });
            var atividade = itens[0];
            Exige(atividade.Rotulo.EndsWith("(novidade)") && atividade.Filhos!.Count == AvisosDaPonte.LinhasNoMenuDoSino && atividade.Filhos.All(f => f.Desligado && f.Fazer == null), "até 8 linhas, só para ler");
            Exige(atividade.Filhos![0].Rotulo == "amigo 1 entrou · agora", "texto e quando");
            var comGrupo = AvisosDaPonte.MenuDoSino([("Bruno entrou ao vivo", "agora", "Grupo X"), ("Ana entrou", "agora", "")], "vazio", false, false, () => { }, prazos, false, () => { });
            Exige(comGrupo[0].Filhos![0].Rotulo == "Bruno entrou ao vivo · Grupo X · agora" && comGrupo[0].Filhos![1].Rotulo == "Ana entrou · agora", "com mais de um grupo a linha diz qual");
            MenuDaPonte.Achar(itens, "ligar")!.Fazer!();
            Exige(ligou == 1 && MenuDaPonte.Achar(itens, "prazo0") != null && MenuDaPonte.Achar(itens, "tema")!.Rotulo == "Trocar para o tema claro", "ligar, prazos e tema");
            var vazio = AvisosDaPonte.MenuDoSino([], "vazio", false, false, () => { }, prazos, true, () => { });
            Exige(vazio[0].Filhos!.Single().Rotulo == "vazio" && MenuDaPonte.Achar(vazio, "ligar") == null, "sem atividade e sem silêncio");
        });
    }
}
