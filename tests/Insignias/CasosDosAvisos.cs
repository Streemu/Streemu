using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

// Os módulos mumu, apoiar e avisos na ponte (spec 048; app/Streemu/Ui/Web/{Mumu,Apoiar,Avisos}DaPonte.cs): montagem do JSON, cada ação (válida, inválida, estado errado) e nada de dado
// sensível na saída. Regra pura: nada abre janela, navegador nem rede, e o feedback vai para um dublê (nada é enviado).
static class CasosDosAvisos
{
    const string Origem = "https://interface.streemu.invalid";

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static string Cmd(string tipo, string dados = "{}") => $"{{\"v\":1,\"id\":\"c1\",\"tipo\":\"{tipo}\",\"dados\":{dados}}}";

    static JsonObject Resp(string? json) => (JsonObject)JsonNode.Parse(json ?? throw new Exception("esperava uma resposta, veio nulo"))!;

    static void ExigeErro(string? json, string codigo)
    {
        var r = Resp(json);
        Exige((bool?)r["ok"] == false && (string?)r["erro"]?["codigo"] == codigo, $"esperava o erro {codigo}: {r.ToJsonString()}");
    }

    static (Ponte Ponte, BlockingCollection<string> Saidas) Com(ModuloDaPonte modulo)
    {
        var saidas = new BlockingCollection<string>();
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { });
        ponte.Registrar(modulo);
        ponte.Enviar = saidas.Add;
        return (ponte, saidas);
    }

    /// <summary>A resposta de uma ação (a síncrona volta na hora; a assíncrona sai pelo Enviar).</summary>
    static JsonObject Pedir((Ponte Ponte, BlockingCollection<string> Saidas) p, string tipo, string dados = "{}") =>
        Resp(p.Ponte.Receber(Origem + "/", Cmd(tipo, dados)) ?? (p.Saidas.TryTake(out var s, TimeSpan.FromSeconds(10)) ? s : throw new Exception("a resposta assíncrona não saiu")));

    static void Caso(Action<string, Action> caso, string nome, Action corpo) => caso(nome, () =>
    {
        var antes = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null); // o caso bloqueia esperando as ações assíncronas
        try { corpo(); }
        finally { SynchronizationContext.SetSynchronizationContext(antes); }
    });

    public static void Registrar(Action<string, Action> caso)
    {
        Caso(caso, "web-ponte-mumu-recados-e-feedback", () =>
        {
            var recados = new RecadosNaPagina([new("r2", "Novo recado", "Título", new DateOnly(2026, 12, 20)), new("r1", "Antigo")], true, "mumu-carta.png");
            var enviados = new List<(string Texto, bool ComNome)>();
            bool abre = true;
            var segurar = new TaskCompletionSource<(bool, string)>();
            int mudou = 0;
            var p = Com(MumuDaPonte.Modulo(new FonteDaMumu
            {
                Recados = () => recados,
                Enviar = (texto, comNome) => { enviados.Add((texto, comNome)); return texto == "espera" ? segurar.Task : Task.FromResult((true, "Recebido!")); },
                AbrirInstagram = () => abre,
                Arte = nome => Task.FromResult<string?>("data:image/png;base64,AA"),
                Mudou = () => mudou++,
            }));
            var d = Pedir(p, "mumu.obter")["dados"]!;
            var lista = (JsonArray)d["recados"]!;
            Exige((string)d["arte"]! == "carta" && lista.Count == 2 && (bool)lista[0]!["novo"]! && !(bool)lista[1]!["novo"]! && (string)lista[0]!["data"]! == "20/12/2026"
                && (string)lista[1]!["titulo"]! == "Recado da Mumu" && lista[1]!["data"] == null && (int)d["textoMax"]! > 0, $"o estado da Mumu: {d.ToJsonString()}");
            recados = new([], false, null);
            Exige((string)Pedir(p, "mumu.obter")["dados"]!["arte"]! == MumuDaPonte.Quarto, "sem recado novo ela está dormindo no quarto");

            var r = Pedir(p, "mumu.feedback.enviar", "{\"texto\":\"oi\",\"comNome\":true}");
            Exige((bool)r["dados"]!["ok"]! && (string)r["dados"]!["frase"]! == "Recebido!" && enviados is [("oi", true)], $"o envio vai ao dublê: {r.ToJsonString()}");
            ExigeErro(Pedir(p, "mumu.feedback.enviar", "{\"texto\":\"   \",\"comNome\":false}").ToJsonString(), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir(p, "mumu.feedback.enviar", "{\"texto\":\"\",\"comNome\":false}").ToJsonString(), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(Pedir(p, "mumu.feedback.enviar", "{\"texto\":\"oi\"}").ToJsonString(), Ponte.Motivo.RequisicaoInvalida);
            p.Ponte.Receber(Origem + "/", Cmd("mumu.feedback.enviar", "{\"texto\":\"espera\",\"comNome\":false}"));
            ExigeErro(Pedir(p, "mumu.feedback.enviar", "{\"texto\":\"outro\",\"comNome\":false}").ToJsonString(), Ponte.Motivo.ValorInvalido);
            Exige(mudou == 1 && (bool)Pedir(p, "mumu.obter")["dados"]!["enviando"]!, "durante o envio o estado diz enviando e ainda não avisou o fim");
            segurar.SetResult((false, "Sem internet. Tente de novo."));
            Exige(p.Saidas.TryTake(out var depois, TimeSpan.FromSeconds(10)) && !(bool)Resp(depois)["dados"]!["ok"]!, "a falha volta com a frase");
            Exige(mudou == 2 && !(bool)Pedir(p, "mumu.obter")["dados"]!["enviando"]!, "o fim do envio é avisado pelo app");

            Exige((bool)Pedir(p, "mumu.instagram")["ok"]!, "abre o Instagram");
            abre = false;
            ExigeErro(Pedir(p, "mumu.instagram").ToJsonString(), Ponte.Motivo.Falhou);
            Exige((string)Pedir(p, "mumu.arte", "{\"nome\":\"quarto\"}")["dados"]!["url"]! == "data:image/png;base64,AA", "a arte pedida");
            ExigeErro(Pedir(p, "mumu.arte", "{\"nome\":\"..\\\\segredo\"}").ToJsonString(), Ponte.Motivo.RequisicaoInvalida);
            Exige(MumuDaPonte.NomeDaArte("mumu-pulando.png") == "pulando" && MumuDaPonte.NomeDaArte("outra.png") == "quarto" && MumuDaPonte.NomeDaArte(null) == "quarto", "o nome da arte");

            p.Ponte.NaTela = _ => false;
            ExigeErro(Pedir(p, "mumu.instagram").ToJsonString(), Ponte.Motivo.ForaDaTela);
        });

        Caso(caso, "web-ponte-apoiar", () =>
        {
            bool falhou = false, copia = true;
            int abriu = 0;
            var p = Com(ApoiarDaPonte.Modulo(new FonteDoApoiar
            {
                Falhou = () => falhou,
                Abrir = () => abriu++,
                Copiar = () => copia,
                Arte = tema => Task.FromResult<string?>("data:image/png;base64," + tema),
            }));
            var d = Pedir(p, "apoiar.obter")["dados"]!;
            Exige(d["aviso"] == null && (string)d["recado"]! == ApoiarLayout.Recado && (string)d["endereco"]! == ApoiarLayout.EnderecoCurto, $"o estado do Apoiar: {d.ToJsonString()}");
            Exige((bool)Pedir(p, "apoiar.abrir")["dados"]!["ok"]! && abriu == 1, "abre o site");
            falhou = true;
            Exige(!(bool)Pedir(p, "apoiar.abrir")["dados"]!["ok"]! && (string)Pedir(p, "apoiar.obter")["dados"]!["aviso"]! == ApoiarLayout.TextoAviso, "a falha do navegador mostra o aviso");
            Exige((bool)Pedir(p, "apoiar.copiar")["ok"]!, "copia");
            copia = false;
            ExigeErro(Pedir(p, "apoiar.copiar").ToJsonString(), Ponte.Motivo.Falhou);
            Exige((string)Pedir(p, "apoiar.arte", "{\"tema\":\"claro\"}")["dados"]!["url"]! == "data:image/png;base64,claro", "a arte do tema");
            ExigeErro(Pedir(p, "apoiar.arte", "{\"tema\":\"azul\"}").ToJsonString(), Ponte.Motivo.RequisicaoInvalida);
            p.Ponte.NaTela = _ => false;
            ExigeErro(Pedir(p, "apoiar.abrir").ToJsonString(), Ponte.Motivo.ForaDaTela);
        });

        Caso(caso, "web-ponte-avisos-central-e-faixas", () =>
        {
            var pedidos = new List<string>();
            var estado = new EstadoDosAvisos(true, "mumu", false, "Notificações ligadas", ["15 minutos", "1 hora"],
                [new("Ana está ao vivo em 203.0.113.25", "agora", "live", "", true)], "Nada por aqui.", false,
                new("Nova versão", "Correções", "Atualizar agora", false), new("Diagnóstico ligado", "Detalhe", true, true));
            var p = Com(AvisosDaPonte.Modulo(new FonteDosAvisos
            {
                Ler = () => estado,
                Silenciar = i => pedidos.Add("silenciar " + i),
                Ligar = () => pedidos.Add("ligar"),
                AlternarTema = () => pedidos.Add("tema"),
                Fechar = () => pedidos.Add("fechar"),
                Atualizar = () => pedidos.Add("atualizar"),
                FaixaOk = () => pedidos.Add("ok"),
                FaixaDesligar = () => pedidos.Add("desligar"),
                FaixaSaibaMais = () => pedidos.Add("saiba"),
                FaixaPolitica = () => pedidos.Add("politica"),
            }));
            p.Ponte.NaTela = _ => false; // global: vale em qualquer tela
            var saida = Pedir(p, "avisos.obter").ToJsonString();
            var d = Resp(saida)["dados"]!;
            Exige(!saida.Contains("203.0.113.25") && d["atividades"]![0]!["grupo"] == null && (bool)d["aberta"]! && (string)d["atualizacao"]!["botao"]! == "Atualizar agora"
                && (bool)d["diagnostico"]!["desligar"]!, $"o estado dos avisos: {saida}");
            Pedir(p, "avisos.silenciar", "{\"prazo\":1}"); Pedir(p, "avisos.ligar"); Pedir(p, "avisos.tema"); Pedir(p, "avisos.fechar");
            Pedir(p, "avisos.atualizar"); Pedir(p, "avisos.faixa.ok"); Pedir(p, "avisos.faixa.desligar"); Pedir(p, "avisos.faixa.saibaMais"); Pedir(p, "avisos.faixa.politica");
            Exige(string.Join(",", pedidos) == "silenciar 1,ligar,tema,fechar,atualizar,ok,desligar,saiba,politica", "cada ação chega à janela: " + string.Join(",", pedidos));
            ExigeErro(Pedir(p, "avisos.silenciar", "{\"prazo\":2}").ToJsonString(), Ponte.Motivo.RequisicaoInvalida);

            pedidos.Clear();
            estado = estado with { Atualizacao = new("Nova versão", "", "Baixando 40%...", true), Diagnostico = new("Uso por conta", "", false, false) };
            ExigeErro(Pedir(p, "avisos.atualizar").ToJsonString(), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir(p, "avisos.faixa.desligar").ToJsonString(), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir(p, "avisos.faixa.saibaMais").ToJsonString(), Ponte.Motivo.ValorInvalido);
            estado = estado with { Atualizacao = null, Diagnostico = null };
            ExigeErro(Pedir(p, "avisos.atualizar").ToJsonString(), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir(p, "avisos.faixa.ok").ToJsonString(), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir(p, "avisos.faixa.politica").ToJsonString(), Ponte.Motivo.ValorInvalido);
            Exige(pedidos.Count == 0, "recusada, a ação não chega à janela: " + string.Join(",", pedidos));
        });

        caso("web-ponte-avisos-nao-tiram-da-live", () =>
            Exige(!AvisosDaPonte.AbreNaCasca(true, null) && AvisosDaPonte.AbreNaCasca(true, "mumu") && !AvisosDaPonte.AbreNaCasca(false, "mumu"),
                "no palco ou no Cinema (sem tela da casca) o sino abre o menu, não troca de tela"));

        caso("web-ponte-avisos-texto-limpo", () =>
        {
            string limpo = AvisosDaPonte.TextoParaAPagina("Não consegui abrir D:\\Coisas\\de alguem\\x.bin em 203.0.113.25 (Bearer abcdef123456).");
            Exige(!limpo.Contains("de alguem") && !limpo.Contains("203.0.113.25") && !limpo.Contains("abcdef123456") && limpo.StartsWith("Não consegui abrir ", StringComparison.Ordinal), $"o texto para a página: {limpo}");
            const string comum = "Atualizar fecha o Streemu por alguns segundos: a transmissão e os players abertos param. Continuar?";
            Exige(AvisosDaPonte.TextoParaAPagina(comum) == comum, "o texto comum passa inteiro");
        });

        Caso(caso, "web-dialogo-opcional-nunca-vai-ao-windows", () =>
        {
            var botoes = new BotaoDoDialogo[] { new("ok", "Ok", TipoDeBotao.Primario) };
            var nota = new DialogoWeb("Nota", "?", botoes, Campo: new CampoDoDialogo(10)) { Opcional = true, ExpiraSemTexto = 60 };
            Exige((int)nota.ParaJson("d1")["expiraSemTexto"]! == 60 && new DialogoWeb("a", "b", botoes).ParaJson("d1")["expiraSemTexto"] == null, "o prazo vai à página só quando há");

            var adiados = new Queue<Action>();
            var relogios = new List<Action>();
            var eventos = new List<string>();
            bool aVista = true, emite = true;
            var d = new DialogosDaCasca(() => aVista, (t, _) => { eventos.Add(t); return emite; }, _ => throw new Exception("a opcional não pode ir ao diálogo do Windows"), _ => { }, adiados.Enqueue)
            {
                Depois = (_, a) => relogios.Add(a),
            };
            void Bombear() { while (adiados.Count > 0) adiados.Dequeue()(); }

            var troca = d.PerguntarAsync(nota);
            Bombear();
            d.CancelarDaTela(caixaPerdida: false);
            Bombear();
            Exige(!troca.IsCompleted && !eventos.Contains(DialogosDaCasca.EventoFechar), "a troca entre telas da casca não a derruba");
            var naFila = d.PerguntarAsync(nota);
            d.CancelarDaTela(caixaPerdida: true);
            Bombear();
            Exige(troca.Wait(5000) && troca.Result == null && naFila.Wait(5000) && naFila.Result == null && eventos[^1] == DialogosDaCasca.EventoFechar, "a casca saiu da vista: a aberta e a da fila são canceladas");

            aVista = false;
            var semCasca = d.PerguntarAsync(nota);
            Bombear();
            Exige(semCasca.Wait(5000) && semCasca.Result == null, "sem a casca à vista, cancela");
            aVista = true; emite = false;
            var naoSaiu = d.PerguntarAsync(nota);
            Bombear();
            Exige(naoSaiu.Wait(5000) && naoSaiu.Result == null, "evento que não saiu, cancela");
            emite = true;
            var muda = d.PerguntarAsync(nota);
            Bombear();
            relogios[^1]();
            Bombear();
            Exige(muda.Wait(5000) && muda.Result == null && !d.Perguntando, "página que não confirma, cancela e a fila fica livre");
        });

        caso("web-atualizacao-pergunta-uma-por-vez-e-confere-depois", () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                var p = new PerguntaDeAtualizacao();
                bool ocupado = false, oferta = true;
                var avisos = new List<bool>();
                var resposta = new TaskCompletionSource<bool>();
                Task<FimDaPergunta> Perguntar(Func<bool, Task<bool>> f) => p.ConfirmarAsync(() => ocupado, c => { avisos.Add(c); return f(c); }, () => oferta);
                FimDaPergunta Fim(Task<FimDaPergunta> t) => t.Wait(5000) ? t.Result : throw new Exception("a pergunta não terminou");

                var primeira = Perguntar(_ => resposta.Task);
                Exige(p.Aberta && Fim(Perguntar(_ => Task.FromResult(true))) == FimDaPergunta.JaAberta && avisos.Count == 1, "com uma aberta, o segundo clique não empilha outra");
                ocupado = true; // uma live começou com a pergunta na tela
                resposta.SetResult(true);
                Exige(Fim(primeira) == FimDaPergunta.Atualizar && avisos is [false, true] && !p.Aberta, "ficou ocupado sem aviso: pergunta de novo, avisando");

                avisos.Clear();
                Exige(Fim(Perguntar(_ => Task.FromResult(true))) == FimDaPergunta.Atualizar && avisos is [true], "já avisada, não repete");
                ocupado = false; avisos.Clear();
                Exige(Fim(Perguntar(comAviso => { ocupado = true; return Task.FromResult(!comAviso); })) == FimDaPergunta.Recusada, "recusou o aviso: não atualiza");
                ocupado = false; oferta = false;
                Exige(Fim(Perguntar(_ => Task.FromResult(true))) == FimDaPergunta.OfertaMudou, "a oferta mudou ou sumiu");
                var falhou = Perguntar(_ => Task.FromException<bool>(new InvalidOperationException()));
                Exige(Task.WaitAny([falhou], 5000) == 0 && falhou.IsFaulted && !p.Aberta, "a trava é solta mesmo com exceção");
            }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        caso("web-atualizacao-espera-segue-a-janela", () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                using var janela = new Control();
                _ = janela.Handle; // a janela viva, sem nada na tela
                SynchronizationContext.SetSynchronizationContext(null); // criar o controle reinstala o do WinForms, e sem laço de mensagens o await ficaria preso
                int voltas = 0;
                bool Esperar(Func<bool> parado) => EsperaDaAtualizacao.AteParadoAsync(parado, janela, TimeSpan.FromMilliseconds(1), CancellationToken.None).GetAwaiter().GetResult();
                Exige(Esperar(() => ++voltas > 3) && voltas == 4, "com a janela viva ela espera quantas voltas precisar (sem depender da faixa, que não tem handle)");
                janela.Dispose();
                Exige(!Esperar(() => false), "janela descartada: desiste");
            }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        caso("web-ponte-avisos-repetidos", () =>
        {
            var r = new RepetidosDeAviso(TimeSpan.FromSeconds(15));
            Exige(r.Deixar("a", 0) && !r.Deixar("a", 14_999) && r.Deixar("b", 100) && r.Deixar("a", 15_000), "o mesmo texto só volta depois da janela");
        });
    }
}
