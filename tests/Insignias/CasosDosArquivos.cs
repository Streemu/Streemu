using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Arquivos;
using Streemu.Ui.Web;

// Os módulos da tela Arquivos na casca (Ui/Web/ArquivosDaPonte.cs): o JSON que sai, cada ação (válida, inválida, estado errado) e que caminho de arquivo nunca vai à página. Sem janela e sem navegador.
static class CasosDosArquivos
{
    const string Origem = "https://interface.streemu.invalid";

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    sealed class Fonte : IFonteDeArquivos
    {
        public readonly string Pasta = Directory.CreateTempSubdirectory("streemu-arq-").FullName;
        public bool Ligado { get; set; } = true;
        public DateTime Agora => new(2026, 12, 23, 15, 0, 0);
        public List<AmigoDaPonte> Online { get; } = [new("c-lia", "Lia", "lilas", null), new("c-bia", "Bia", null, null)];
        public IReadOnlyList<AmigoDaPonte> Amigos => Online;
        public string? Foto(string id) => null;
        public string? ArteDaInsignia(string id) => null;
        public List<PedidoEmCurso> EmCurso { get; } = [];
        public IReadOnlyList<PedidoEmCurso> Pedidos => EmCurso;
        public List<ItemHistorico> Itens { get; } = [];
        public IReadOnlyList<ItemHistorico> Historico => Itens;
        public string PastaRecebidos { get; set; } = @"D:\pasta-de-alguem\Downloads\Streemu";

        public string? ErroAoOferecer { get; set; }
        public List<(string Amigo, IReadOnlyList<string> Caminhos)> Oferecidos { get; } = [];
        public List<string> Feitos { get; } = [];
        public List<(string Caminho, bool NaPasta)> Abertos { get; } = [];
        public List<DialogoWeb> Perguntas { get; } = [];
        public string? Resposta { get; set; }
        public IReadOnlyList<string> Escolha { get; set; } = [];
        public IReadOnlyList<string> Soltos { get; set; } = [];
        public TaskCompletionSource? JanelaAberta { get; set; }
        public int Mudancas, Limpezas, Trocas, PedidosDeNovo;
        public List<string> Avisos { get; } = [];

        public Task<string?> OferecerAsync(string amigoId, IReadOnlyList<string> caminhos) { Oferecidos.Add((amigoId, caminhos)); return Task.FromResult(ErroAoOferecer); }
        public Task<string?> FazerNoPedidoAsync(string pedido, string codigo) { Feitos.Add($"{pedido}:{codigo}"); return Task.FromResult<string?>(null); }
        public Task<string?> PedirDeNovoAsync(ItemHistorico item) { PedidosDeNovo++; return Task.FromResult<string?>(null); }
        public async Task<IReadOnlyList<string>> EscolherArquivosAsync() { if (JanelaAberta != null) await JanelaAberta.Task; return Escolha; }
        public IReadOnlyList<string> PegarSoltos() { var s = Soltos; Soltos = []; return s; }
        public Task TrocarPastaAsync() { Trocas++; PastaRecebidos = @"D:\Recebidos"; return Task.CompletedTask; }
        public void LimparHistorico() { Limpezas++; Itens.Clear(); }
        public string? ErroAoAbrir { get; set; }
        public string? Abrir(string caminho, bool naPasta) { Abertos.Add((caminho, naPasta)); return ErroAoAbrir; }
        public Task<string?> PerguntarAsync(DialogoWeb dialogo) { Perguntas.Add(dialogo); return Task.FromResult(Resposta); }
        public void Avisar(string texto) => Avisos.Add(texto);
        public void Mudou() => Mudancas++;

        public string Arquivo(string nome, int bytes = 10)
        {
            string caminho = Path.Combine(Pasta, nome);
            File.WriteAllBytes(caminho, new byte[bytes]);
            return caminho;
        }

        public PedidoEmCurso Pedido(string id, Sentido sentido, FaseArquivo fase, string nome = "mapa.zip", string? caminho = null)
        {
            var p = new PedidoEmCurso(sentido, "c-lia", "Lia", new OfertaDeArquivos(id, [new ArquivoOferecido(nome, 1000, "i-" + id)]), Agora) { Fase = fase };
            if (caminho != null) p.Caminhos["i-" + id] = caminho;
            EmCurso.Add(p);
            return p;
        }
    }

    sealed class Mesa : IDisposable
    {
        public readonly Fonte Fonte = new();
        public readonly ArquivosDaPonte Telas;
        public readonly Ponte Ponte = new(Origem, () => true, () => "escuro", "0.6.0", _ => { });
        readonly BlockingCollection<string> _saidas = new();

        public Mesa()
        {
            Telas = new ArquivosDaPonte(Fonte);
            Ponte.Registrar(Telas.Modulo());
            Ponte.Registrar(Telas.ModuloDosAmigos());
            Ponte.Registrar(Telas.ModuloDoHistorico());
            Ponte.Registrar(Telas.ModuloDosPedidos());
            Ponte.Enviar = _saidas.Add;
        }

        static string Cmd(string tipo, object dados) => $"{{\"v\":1,\"id\":\"c1\",\"tipo\":\"{tipo}\",\"dados\":{JsonSerializer.Serialize(dados)}}}";

        public JsonObject Pedir(string tipo, object? dados = null)
        {
            string? resposta = Ponte.Receber(Origem + "/", Cmd(tipo, dados ?? new { }));
            if (resposta == null) Exige(_saidas.TryTake(out resposta, TimeSpan.FromSeconds(10)), $"'{tipo}' não respondeu");
            return (JsonObject)JsonNode.Parse(resposta!)!;
        }

        public void Ok(string tipo, object? dados = null)
        {
            var r = Pedir(tipo, dados);
            Exige((bool)r["ok"]!, $"'{tipo}' devia dar certo: {r.ToJsonString()}");
        }

        public string Recusa(string tipo, object? dados, string codigo)
        {
            var r = Pedir(tipo, dados);
            Exige(!(bool)r["ok"]! && (string)r["erro"]!["codigo"]! == codigo, $"'{tipo}' devia recusar com {codigo}: {r.ToJsonString()}");
            return (string)r["erro"]!["frase"]!;
        }

        public JsonObject Estado(string modulo = "arquivos")
        {
            var r = Pedir(modulo + ".obter");
            Exige((bool)r["ok"]!, $"o estado de '{modulo}' não saiu: {r.ToJsonString()}");
            return (JsonObject)r["dados"]!;
        }

        public void Dispose()
        {
            try { Directory.Delete(Fonte.Pasta, recursive: true); } catch (IOException) { }
        }
    }

    public static void Registrar(Action<string, Action> caso)
    {
        void Caso(string nome, Action<Mesa> corpo) => caso(nome, () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null); // as continuações vão para o pool: ninguém bombeia a fila de mensagens aqui
            using var mesa = new Mesa();
            try { corpo(mesa); }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        Caso("web-arquivos-estados-sem-caminho", m =>
        {
            var f = m.Fonte;
            f.Escolha = [f.Arquivo("foto.png")];
            m.Ok("arquivos.escolher");
            var p = f.Pedido("pedido0001", Sentido.Recebido, FaseArquivo.Falhou, caminho: f.Arquivo("recebido.zip"));
            p.Motivo = $"The process cannot access the file '{f.Pasta}\\recebido.zip' because it is being used.";
            f.Pedido("pedido0002", Sentido.Recebido, FaseArquivo.Esperando, "rota 203.0.113.25 antiga.exe"); // nome com cara de IP não pode derrubar o estado
            f.Itens.Add(new ItemHistorico(Sentido.Recebido, "pedido0003", "c-lia", "Lia", "a.txt", 10, "ident", f.Agora, Resultado.Conferido, Path.Combine(f.Pasta, "a.txt")));

            var tudo = new[] { "arquivos", "arquivosamigos", "arquivoshistorico", "pedidosarquivo" }.Select(n => m.Estado(n).ToJsonString()).ToList();
            string junto = string.Join("\n", tudo), marca = Path.GetFileName(f.Pasta);
            Exige(!junto.Contains(marca, StringComparison.OrdinalIgnoreCase) && !junto.Contains("alguem", StringComparison.OrdinalIgnoreCase) && !junto.Contains(":\\", StringComparison.Ordinal), "nenhum caminho vai à página: " + junto);
            Exige(!junto.Contains("203.0.113.25", StringComparison.Ordinal), "o nome com cara de IP não vai à página (a ponte o oculta)");

            var estado = m.Estado();
            Exige((bool)estado["ligado"]! && (string)estado["pasta"]! == "Streemu" && ((JsonArray)estado["andamento"]!).Count == 2, "o estado traz a pasta (só o nome) e o andamento");
            var falhou = ((JsonArray)estado["andamento"]!).First(a => (string)a!["pedido"]! == "pedido0001")!;
            Exige(((string)falhou["apoio"]!).StartsWith("Não consegui ler ou gravar", StringComparison.Ordinal), "o motivo com caminho vira a frase, nunca vazio: " + falhou.ToJsonString());
            var escolhido = ((JsonArray)estado["escolhidos"]!)[0]!;
            Exige((string)escolhido["nome"]! == "foto.png" && (string)escolhido["tamanho"]! == "1 KB" && (string)escolhido["tipo"]! == "arquivo", "o escolhido leva id, nome, tamanho e tipo");
            Exige(((JsonArray)m.Estado("arquivosamigos")["amigos"]!).Count == 2, "os amigos online saem no módulo deles");
            var pedido = (JsonObject)((JsonArray)m.Estado("pedidosarquivo")["pedidos"]!)[0]!;
            Exige((string)pedido["pasta"]! == "Streemu" && (string)pedido["acoes"]![0]!["codigo"]! == "aceitar", "o cartão do pedido leva os botões e só o nome da pasta");
            var linha = (JsonObject)((JsonArray)m.Estado("arquivoshistorico")["recebidos"]!)[0]!;
            Exige(((string)linha["id"]!).Length == 16 && (string)linha["titulo"]! == "a.txt", "o histórico usa um id opaco");
        });

        Caso("web-arquivos-desligado", m =>
        {
            m.Fonte.Ligado = false;
            Exige(!(bool)m.Estado()["ligado"]!, "desligado o estado só diz isso");
            Exige(((JsonArray)m.Estado("pedidosarquivo")["pedidos"]!).Count == 0, "sem pedidos na Início");
            m.Recusa("arquivos.amigo", new { id = "c-lia" }, "desligado");
            m.Recusa("arquivos.enviar", null, "desligado");
            m.Recusa("pedidosarquivo.trocarPasta", null, "desligado");
        });

        Caso("web-arquivos-escolher-e-soltar", m =>
        {
            var f = m.Fonte;
            m.Recusa("arquivos.soltar", null, "nada_solto");
            Directory.CreateDirectory(Path.Combine(f.Pasta, "pastinha"));
            string um = f.Arquivo("um.txt");
            f.Soltos = [um, um, Path.Combine(f.Pasta, "pastinha"), Path.Combine(f.Pasta, "nao-existe")];
            m.Ok("arquivos.soltar");
            var estado = m.Estado();
            var aviso = (string)estado["aviso"]!;
            Exige(((JsonArray)estado["escolhidos"]!).Count == 1 && aviso.Contains("Pastas inteiras") && aviso.Contains("já estava"), "pasta e repetido avisam: " + aviso);

            f.Escolha = Enumerable.Range(0, 22).Select(i => f.Arquivo($"f{i:00}.bin")).ToList();
            m.Ok("arquivos.escolher");
            estado = m.Estado();
            Exige(((JsonArray)estado["escolhidos"]!).Count == 20 && ((string)estado["aviso"]!).Contains("3 ficaram de fora"), "passar de 20 avisa: " + estado["aviso"]);

            m.Recusa("arquivos.tirar", new { id = "a999" }, "nao_existe");
            m.Recusa("arquivos.tirar", new { }, "requisicao_invalida");
            m.Ok("arquivos.tirar", new { id = (string)((JsonArray)estado["escolhidos"]!)[0]!["id"]! });
            Exige(((JsonArray)m.Estado()["escolhidos"]!).Count == 19, "tirou um");
        });

        Caso("web-arquivos-uma-janela-por-vez", m =>
        {
            var f = m.Fonte;
            f.JanelaAberta = new TaskCompletionSource();
            var primeira = new Thread(() => m.Ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c9\",\"tipo\":\"arquivos.escolher\",\"dados\":{}}"));
            primeira.Start();
            primeira.Join();
            m.Recusa("arquivos.escolher", null, "ocupado");
            f.JanelaAberta.SetResult();
        });

        Caso("web-arquivos-amigo-e-enviar", m =>
        {
            var f = m.Fonte;
            m.Recusa("arquivos.amigo", new { id = "c-fulano" }, "amigo_fora");
            m.Recusa("arquivos.amigo", new { id = 3 }, "requisicao_invalida");
            Exige(m.Recusa("arquivos.enviar", null, "falta") == "Escolha um amigo e os arquivos.", "sem nada diz o que falta");
            m.Ok("arquivos.amigo", new { id = "c-lia" });
            Exige(m.Recusa("arquivos.enviar", null, "falta") == "Escolha os arquivos.", "sem arquivo diz o que falta");
            f.Escolha = [f.Arquivo("um.txt")];
            m.Ok("arquivos.escolher");
            Exige((bool)m.Estado()["podeEnviar"]!, "pronto para enviar");

            f.ErroAoOferecer = $"Não consegui ler um dos arquivos: {f.Pasta}\\um.txt negado.";
            Exige(!m.Recusa("arquivos.enviar", null, "nao_deu").Contains(Path.GetFileName(f.Pasta)), "o erro não leva o caminho");
            Exige(((JsonArray)m.Estado()["escolhidos"]!).Count == 1, "falhou: os arquivos continuam escolhidos");

            f.ErroAoOferecer = null;
            m.Ok("arquivos.enviar");
            Exige(f.Oferecidos[^1].Amigo == "c-lia" && f.Oferecidos[^1].Caminhos.Single().EndsWith("um.txt") && ((JsonArray)m.Estado()["escolhidos"]!).Count == 0, "enviou e limpou");

            f.Online.RemoveAt(0);
            Exige(m.Estado()["amigo"] == null, "quem saiu da sala deixa de estar escolhido");
            m.Recusa("arquivos.enviar", null, "falta");
        });

        Caso("web-arquivos-botoes-do-pedido", m =>
        {
            var f = m.Fonte;
            f.Pedido("pedido0001", Sentido.Recebido, FaseArquivo.Esperando);
            f.Pedido("pedido0002", Sentido.Enviado, FaseArquivo.Esperando);
            m.Recusa("arquivos.pedido", new { pedido = "pedido0009", codigo = "aceitar" }, "mudou_o_pedido");
            m.Recusa("arquivos.pedido", new { pedido = "pedido0002", codigo = "aceitar" }, "mudou_o_pedido"); // o que mandei não se aceita
            m.Recusa("arquivos.pedido", new { pedido = "pedido0001", codigo = "apagar" }, "requisicao_invalida");
            Exige(f.Feitos.Count == 0, "nada foi feito nas recusas");
            m.Ok("pedidosarquivo.pedido", new { pedido = "pedido0001", codigo = "aceitar" });
            m.Ok("arquivos.pedido", new { pedido = "pedido0002", codigo = "cancelar" });
            Exige(f.Feitos.SequenceEqual(["pedido0001:aceitar", "pedido0002:cancelar"]), string.Join(",", f.Feitos));
            m.Ok("pedidosarquivo.trocarPasta");
            Exige(f.Trocas == 1 && (string)m.Estado()["pasta"]! == "Recebidos", "a pasta trocou");
        });

        Caso("web-arquivos-abrir-programa-pergunta", m =>
        {
            var f = m.Fonte;
            string programa = f.Arquivo("jogo.exe");
            f.Pedido("pedido0001", Sentido.Recebido, FaseArquivo.Conferido, "jogo.exe", programa);
            object abrir = new { pedido = "pedido0001", codigo = "abrir" };

            f.Resposta = null; // fechou o diálogo
            m.Ok("arquivos.pedido", abrir);
            var d = f.Perguntas.Single();
            Exige(f.Abertos.Count == 0 && d.Botoes.Count == 3 && d.Principal.Id == "pasta" && d.Principal.Id != "abrir", "cancelar não abre nada e abrir nunca é o padrão");
            // a reserva do Windows liga "Não" ao primeiro botão que não é o principal: tem de ser Cancelar
            Exige(d.Botoes.Select(b => b.Id).SequenceEqual(["cancelar", "abrir", "pasta"]) && d.Botoes.First(b => b != d.Principal).Id == "cancelar", "a ordem dos botões: " + string.Join(",", d.Botoes.Select(b => b.Id)));
            f.Resposta = "cancelar";
            m.Ok("arquivos.pedido", abrir);
            Exige(f.Abertos.Count == 0, "o botão Cancelar também não abre");
            f.Resposta = "pasta";
            m.Ok("arquivos.pedido", abrir);
            f.Resposta = "abrir";
            m.Ok("arquivos.pedido", abrir);
            Exige(f.Abertos.SequenceEqual([(programa, true), (programa, false)]), "mostrar na pasta e abrir mesmo assim");

            m.Ok("arquivos.pedido", new { pedido = "pedido0001", codigo = "pasta" });
            Exige(f.Perguntas.Count == 4, "mostrar na pasta não pergunta");
            File.Delete(programa);
            m.Recusa("arquivos.pedido", abrir, "sumiu");
        });

        Caso("web-arquivos-historico", m =>
        {
            var f = m.Fonte;
            m.Recusa("arquivoshistorico.limpar", null, "nada_a_limpar");
            var item = new ItemHistorico(Sentido.Recebido, "pedido0001", "c-lia", "Lia", "a.txt", 10, "ident", f.Agora, Resultado.Conferido, f.Arquivo("a.txt"));
            f.Itens.Add(item);
            string id = ArquivosDaPonte.IdDe(item);
            m.Recusa("arquivoshistorico.acao", new { id = "0000000000000000", codigo = "abrir" }, "mudou_o_historico");
            m.Ok("arquivoshistorico.acao", new { id, codigo = "de-novo" });
            Exige(f.PedidosDeNovo == 1 && f.Avisos.Single().Contains("Pedido de novo a Lia"), "pede de novo e avisa");
            m.Ok("arquivoshistorico.acao", new { id, codigo = "abrir" });
            Exige(f.Perguntas.Count == 0 && f.Abertos.Single().NaPasta == false, "arquivo comum abre direto");

            f.Resposta = "cancelar";
            m.Ok("arquivoshistorico.limpar");
            Exige(f.Limpezas == 0 && f.Itens.Count == 1, "cancelar não limpa");
            f.Resposta = "limpar";
            m.Ok("arquivoshistorico.limpar");
            Exige(f.Limpezas == 1 && f.Itens.Count == 0, "limpou");
        });

        Caso("web-arquivos-windows-nao-abre", m =>
        {
            var f = m.Fonte;
            f.Pedido("pedido0001", Sentido.Recebido, FaseArquivo.Conferido, "a.txt", f.Arquivo("a.txt"));
            f.ErroAoAbrir = $"O Windows não abriu o arquivo (An error occurred trying to start process '{f.Pasta}\\a.txt').";
            var frase = m.Recusa("arquivos.pedido", new { pedido = "pedido0001", codigo = "abrir" }, "nao_abriu");
            Exige(frase == "O Windows não abriu o arquivo. Use Mostrar na pasta e escolha o programa.", frase);
            Exige(m.Recusa("arquivos.pedido", new { pedido = "pedido0001", codigo = "pasta" }, "nao_abriu").StartsWith("O Windows não abriu a pasta.", StringComparison.Ordinal), "a pasta tem a própria frase");
            Exige(ArquivosDaPonte.FalhaAoAbrir(new System.ComponentModel.Win32Exception(1223)) == null, "cancelar a janela do Windows não é falha");
            Exige(ArquivosDaPonte.FalhaAoAbrir(new System.ComponentModel.Win32Exception(5)) != null, "o resto é falha");
        });

        caso("arquivos-soltos-nao-sobram", () =>
        {
            var soltos = new ArquivosSoltos();
            soltos.Chegaram(["um"], true);
            soltos.Chegaram([], true);
            Exige(soltos.Pegar().Count == 0, "uma mensagem vazia substitui a anterior");
            soltos.Chegaram(["um"], false);
            Exige(soltos.Pegar().Count == 0, "origem recusada não guarda");
            soltos.Chegaram(["um"], true);
            soltos.Respondida("{\"tipo\":\"config.obter\"}", "{}");
            soltos.Respondida("{\"tipo\":\"arquivos.soltar\"}", null); // aceito: a ação ainda vai pegar
            Exige(soltos.Pegar().Count == 1 && soltos.Pegar().Count == 0, "uma vez só");
            soltos.Chegaram(["um"], true);
            soltos.Respondida("{\"tipo\":\"arquivos.soltar\"}", "{}");
            Exige(soltos.Pegar().Count == 0, "soltar recusado na hora limpa");
        });

        Caso("web-arquivos-historico-assinatura", m =>
        {
            var f = m.Fonte;
            var item = new ItemHistorico(Sentido.Recebido, "pedido0001", "c-lia", "Lia", "a.txt", 10, "ident", f.Agora, Resultado.Parou, null);
            int A(ItemHistorico i, DateTime quando) => ArquivosDaPonte.AssinaturaDoHistorico([i], quando);
            Exige(A(item, f.Agora) == A(item with { }, f.Agora.AddHours(1)), "mesmo item no mesmo dia não muda");
            Exige(A(item, f.Agora) != A(item with { Resultado = Resultado.Conferido }, f.Agora) && A(item, f.Agora) != A(item, f.Agora.AddDays(1)), "resultado e dia mudam");
        });

        caso("arquivos-escolha-regras", () =>
        {
            var escolha = new EscolhaDeArquivos();
            var feito = escolha.Adicionar([new(@"C:\x\a.txt", false, 5), new(@"C:\x\A.TXT", false, 5), new(@"C:\x\pasta", true, null), new(@"C:\x\sumiu", false, null)]);
            Exige(feito is { Entraram: 1, Repetidos: 1, Pastas: 1, Excedentes: 0, Ilegiveis: 1 } && feito.Aviso!.Contains("sumiu ou não deu para ler"), feito.ToString());
            Exige(escolha.Rodape(semAmigo: true) == "1 arquivo · 1 KB · Escolha para quem enviar", escolha.Rodape(true));
            Exige(EscolhaDeArquivos.MotivoDeNaoEnviar(false, false) == null && EscolhaDeArquivos.MaxArquivos == 20, "pronto e o teto do protocolo");
            Exige(EscolhaDeArquivos.TextoDoTamanho(1_200_000_000) == $"{1.2:N1} GB", "GB decimal");
        });
    }
}
