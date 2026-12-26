using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.Web;

// Os módulos `entrada` e `minhaconta` (app/Streemu/Ui/Web/ContaDaPonte.cs) com dublê: nenhum caso entra em conta, abre navegador nem janela.
static partial class CasosDaPonte
{
    static void RegistrarConta(Action<string, Action> caso)
    {
        CasoSemBomba(caso, "web-ponte-conta-entrada", () =>
        {
            var modelo = new ModeloDaEntrada();
            var codigos = new List<string>();
            int entradas = 0;
            var (ponte, saidas, log) = ComModulo(ContaDaPonte.Entrada(modelo,
                () => { entradas++; modelo.IrParaPasso(2); return Task.CompletedTask; },
                c => { codigos.Add(c); return Task.CompletedTask; },
                () => { }, () => true, () => { }));
            string Pedir(string acao, string dados = "{}") { ponte.Receber(Origem + "/", Cmd("entrada." + acao, dados: dados)); return Saida(saidas); }
            string Estado() => ponte.Receber(Origem + "/", Cmd("entrada.obter", dados: "{}"))!;
            string? Dica() => (string?)Resp(Estado())["dados"]!["dica"]?["texto"];

            Exige((int)Resp(Estado())["dados"]!["passo"]! == 1, "sem conta começa no passo 1");
            Pedir("codigo", "{\"codigo\":\"405618\"}");
            Exige(codigos.Count == 0 && Dica() == ModeloDaEntrada.ErroSemPedido, "código antes de pedir o navegador não vai ao servidor");
            Pedir("entrar");
            Exige(entradas == 1 && (int)Resp(Estado())["dados"]!["passo"]! == 2, "entrar pede o navegador e vai ao passo 2");
            Pedir("codigo", "{\"codigo\":\"4056\"}");
            Exige(codigos.Count == 0 && Dica() == ModeloDaEntrada.ErroDoTamanho, "código curto não vai ao servidor e diz o motivo");
            Pedir("codigo", "{\"codigo\":\"405 618\"}");
            Exige(codigos.SequenceEqual(["405618"]), "o código colado com espaço vai uma vez, só os dígitos");
            Exige(!Estado().Contains("405618") && !log.Any(l => l.Contains("405618")), "o código não fica no estado nem no log");
            ExigeErro(Pedir("codigo", $"{{\"codigo\":\"{new string('1', 25)}\"}}"), Ponte.Motivo.RequisicaoInvalida);
            modelo.Ocupado = true;
            ExigeErro(Pedir("codigo", "{\"codigo\":\"405618\"}"), Ponte.Motivo.ValorInvalido);
            modelo.Ocupado = false;

            ExigeErro(ponte.Receber(Origem + "/", Cmd("entrada.copiarEndereco", dados: "{}")), Ponte.Motivo.ValorInvalido);
            modelo.MostrarEndereco("https://exemplo.invalid/entrar?pedido=segredo-do-pedido");
            modelo.MostrarErro(ModeloDaEntrada.NavegadorNaoAbriu);
            modelo.IrParaPasso(2);
            string estado = Estado();
            Exige((bool)Resp(estado)["dados"]!["temEndereco"]! && !estado.Contains("segredo-do-pedido") && Dica() == ModeloDaEntrada.NavegadorNaoAbriu, $"sem navegador: a página sabe que há endereço, sem recebê-lo, e o motivo fica: {estado}");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("entrada.copiarEndereco", dados: "{}")))["ok"]!, "com endereço o app copia");
        });

        CasoSemBomba(caso, "web-ponte-conta-perfil", () =>
        {
            var dados = new DadosDaMinhaConta(true, "Ana", null, false, true, false, "password", false);
            var tela = new ModeloDaContaNaTela();
            var feitos = new List<string>();
            string resposta = "nao";
            Action? aoPerguntar = null;
            var fonte = new FonteDaMinhaConta(() => dados, tela,
                n => { feitos.Add("nome:" + n); return Task.FromResult((true, "Nome salvo.")); },
                () => Task.FromResult<(string?, string?)>(("Essa imagem é grande demais. Escolha outra.", null)),
                () => feitos.Add("removerAvatar"), () => feitos.Add("tentarFoto"), l => feitos.Add("usarDiscord:" + l), l => feitos.Add("participar:" + l), () => feitos.Add("entrar"),
                _ => { aoPerguntar?.Invoke(); return Task.FromResult<string?>(resposta); },
                () => { feitos.Add("sairDestePc"); return Task.CompletedTask; },
                a => feitos.Add("rodar:" + a), () => feitos.Add("cancelar"), () => true);
            var (ponte, saidas, _) = ComModulo(ContaDaPonte.MinhaConta(fonte));
            string Pedir(string acao, string corpo = "{}")
            {
                string? direta = ponte.Receber(Origem + "/", Cmd("minhaconta." + acao, dados: corpo));
                return direta ?? Saida(saidas);
            }
            bool Ok(string json) => (bool)Resp(json)["ok"]!;

            Exige(Ok(Pedir("salvarNome", "{\"nome\":\"  Bia \"}")) && feitos.SequenceEqual(["nome:Bia"]), "o nome vai sem os espaços das pontas");
            ExigeErro(Pedir("salvarNome", "{\"nome\":\"   \"}"), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir("salvarNome", $"{{\"nome\":\"{new string('x', 25)}\"}}"), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir("escolherAvatar"), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir("removerAvatar"), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir("tentarFoto"), Ponte.Motivo.ValorInvalido); // sem falha, não há o que repetir
            dados = dados with { FotoSituacao = "Não consegui enviar a foto.", FotoPodeTentar = true };
            string comFalha = Pedir("obter");
            Exige((string)Resp(comFalha)["dados"]!["foto"]!["texto"]! == "Não consegui enviar a foto." && (bool)Resp(comFalha)["dados"]!["foto"]!["tentar"]!, "a falha do envio chega à página: " + comFalha);
            Exige(Ok(Pedir("tentarFoto")) && feitos.Contains("tentarFoto"), "tentar de novo vai ao app");
            dados = dados with { FotoSituacao = null, FotoPodeTentar = false };
            ExigeErro(Pedir("usarDiscord", "{\"ligado\":\"sim\"}"), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(Pedir("entrar"), Ponte.Motivo.ValorInvalido);
            feitos.Clear();

            Exige(Ok(Pedir("excluir")) && feitos.Count == 0, "cancelar a pergunta não exclui nada");
            resposta = "sim";
            Exige(Ok(Pedir("excluir")) && feitos.SequenceEqual(["rodar:Excluir"]), "confirmada, a exclusão segue o caminho do app");
            feitos.Clear();
            aoPerguntar = () => dados = dados with { TemConta = false };
            ExigeErro(Pedir("sairDeTodos"), Ponte.Motivo.ValorInvalido);
            Exige(feitos.Count == 0, "a conta caiu durante a pergunta: nada roda");
            aoPerguntar = null;
            ExigeErro(Pedir("sairDestePc"), Ponte.Motivo.ValorInvalido);
            ExigeErro(Pedir("vincular"), Ponte.Motivo.ValorInvalido);
            dados = dados with { TemConta = true };
            Exige(Ok(Pedir("vincular")) && feitos.SequenceEqual(["rodar:Vincular"]), "quem entra por e-mail pode vincular");
            tela.Esperando("Aguardando o navegador...");
            ExigeErro(Pedir("excluir"), Ponte.Motivo.ValorInvalido);

            tela.Livre("Não consegui abrir o navegador.", true, "https://exemplo.invalid/vincular?pedido=segredo-do-pedido");
            string estado = ponte.Receber(Origem + "/", Cmd("minhaconta.obter", dados: "{}"))!;
            Exige(!estado.Contains("segredo-do-pedido") && (bool)Resp(estado)["dados"]!["temEndereco"]!, $"o endereço fica no app: {estado}");
        });

        CasoSemBomba(caso, "web-ponte-conta-pedido-acabado", () =>
        {
            foreach (var erro in new[] { "pedido_vencido", "pedido_usado", "muitas_tentativas" }) Exige(ModeloDaEntrada.PedidoAcabou(erro), erro + " acaba o pedido");
            foreach (var erro in new[] { null, "codigo_errado", "sem_rede", "erro" }) Exige(!ModeloDaEntrada.PedidoAcabou(erro), (erro ?? "nulo") + " deixa digitar de novo");
            var modelo = new ModeloDaEntrada();
            modelo.IrParaPasso(2);
            // o que a janela faz: passo 1 e depois o motivo
            modelo.IrParaPasso(1);
            modelo.MostrarErro("Este pedido de login não existe mais. Clique em Entrar de novo.");
            var json = modelo.ParaJson();
            Exige((int)json["passo"]! == 1 && (bool)json["dica"]!["erro"]!, "volta ao começo com o motivo à vista");
        });

        CasoSemBomba(caso, "web-ponte-conta-aviso-e-da-conta", () =>
        {
            var tela = new ModeloDaContaNaTela();
            const string url = "https://exemplo.invalid/excluir?pedido=p1";
            Exige(tela.DaConta("c-um") && tela.Geracao == 1, "entrou");
            tela.Livre("Falhou.", true, url);
            Exige(!tela.DaConta("c-um") && tela.Aviso != null && tela.Endereco != null, "a mesma conta não apaga nada");
            foreach (var proxima in new string?[] { null, "c-um", "c-dois" }) // saiu (sair, excluir, sessão encerrada), entrou de novo, trocou
            {
                tela.Livre("Falhou.", true, url);
                Exige(tela.DaConta(proxima) && tela.Aviso == null && !tela.AvisoEhErro && tela.Endereco == null, $"mudou para {proxima ?? "sem conta"}: aviso e endereço saem");
            }
            Exige(tela.Geracao == 4, "cada mudança conta uma vez");
            tela.Esperando("Aguardando...");
            tela.DaConta(null);
            Exige(tela.Espera == "Aguardando...", "a espera em curso é de quem a começou a encerrar");
        });

        CasoSemBomba(caso, "web-ponte-conta-nome-escolhido", () =>
        {
            Exige(ContaDaPonte.RespostaDoNomeVale("Ana", "c-um", "c-um") && ContaDaPonte.RespostaDoNomeVale("", "c-um", "c-um"), "a mesma conta: vale (o vazio ganha aviso)");
            Exige(!ContaDaPonte.RespostaDoNomeVale(null, "c-um", "c-um"), "desistiu");
            Exige(!ContaDaPonte.RespostaDoNomeVale("Ana", "c-um", null) && !ContaDaPonte.RespostaDoNomeVale("Ana", "c-um", "c-dois") && !ContaDaPonte.RespostaDoNomeVale("Ana", null, null), "saiu ou trocou: descarta");

            var eventos = new List<(string Tipo, JsonObject Dados)>();
            var adiados = new List<Action>();
            void Bombear() { while (adiados.Count > 0) { var x = adiados[0]; adiados.RemoveAt(0); x(); } }
            var dialogos = new DialogosDaCasca(() => true, (t, d) => { eventos.Add((t, d)); return true; }, _ => null, _ => { }, adiados.Add);
            var pergunta = ContaDaPonte.PerguntaDoNome("Ana");
            var vazia = dialogos.PedirTextoAsync(pergunta, aceitaVazio: true);
            Bombear();
            Exige(dialogos.Responder((string)eventos[^1].Dados["id"]!, "salvar", "   ") && vazia.Wait(5000) && vazia.Result == "", "resposta vazia chega a quem perguntou");
            var depois = dialogos.PedirTextoAsync(ContaDaPonte.PerguntaDoNome(""), aceitaVazio: true);
            Bombear();
            Exige(dialogos.Responder((string)eventos[^1].Dados["id"]!, "depois", "") && depois.Wait(5000) && depois.Result == null, "Agora não continua sendo desistir");
            var aberta = dialogos.PedirTextoAsync(pergunta);
            Bombear();
            dialogos.Cancelar(pergunta);
            Exige(aberta.Wait(5000) && aberta.Result == null && eventos[^1].Tipo == DialogosDaCasca.EventoFechar && !dialogos.Perguntando, "a saída da conta tira a pergunta aberta, mesmo global");
            var primeira = dialogos.PerguntarAsync(ContaDaPonte.PerguntaSairDestePc);
            var naFila = dialogos.PedirTextoAsync(pergunta);
            dialogos.Cancelar(pergunta);
            Exige(naFila.Wait(5000) && naFila.Result == null && !primeira.IsCompleted, "na fila também, sem mexer nas outras");
        });

        CasoSemBomba(caso, "web-ponte-conta-sessao-web-uma-ponte", () =>
        {
            var sessao = new Streemu.Ui.Multistream.SessaoWeb("s", "c", "cx", null, null!);
            int penduradas = 0;
            IDisposable? Pendurar() { penduradas++; return new MemoryStream(); }
            Exige(sessao.PendurarPonte(Pendurar) && !sessao.PendurarPonte(Pendurar) && penduradas == 1, "o segundo connected não pendura outra ponte");
        });

        CasoSemBomba(caso, "web-ponte-conta-avatar-do-perfil", () =>
        {
            static byte[] Png(int lado)
            {
                using var b = new System.Drawing.Bitmap(lado, lado);
                using (var g = System.Drawing.Graphics.FromImage(b)) g.Clear(System.Drawing.Color.SteelBlue);
                using var m = new MemoryStream();
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                return m.ToArray();
            }
            static int Lado(byte[] png) { using var m = new MemoryStream(png); using var i = System.Drawing.Image.FromStream(m); return i.Width; }
            var pasta = Directory.CreateTempSubdirectory("streemu-avatar-").FullName;
            try
            {
                var arquivo = Path.Combine(pasta, "foto.png");
                var guarda = Path.Combine(pasta, "guarda");
                var loja = new Streemu.Ui.Avatars.AvatarStore(guarda);
                string Pagina(Streemu.Ui.Avatars.AvatarStore s) => ArteParaAPagina.DoPerfil(s.Image!, s.Mini)!;
                static int LadoDoData(string data) => Lado(Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]));
                foreach (var (origem, esperado) in new[] { (512, 192), (100, 100), (64, 64), (40, 64) })
                {
                    File.WriteAllBytes(arquivo, Png(origem));
                    Exige(loja.Choose(arquivo).Error == null, $"escolher {origem} px");
                    Exige(LadoDoData(Pagina(loja)) == esperado, $"origem de {origem} px: a do Perfil tem {esperado}");
                    var reaberta = new Streemu.Ui.Avatars.AvatarStore(guarda);
                    reaberta.LoadSaved();
                    Exige(LadoDoData(Pagina(reaberta)) >= Math.Min(esperado, 128), $"origem de {origem} px: nítida já na abertura, antes de montar a grande");
                    Exige(reaberta.Afinacao.Wait(5000) && LadoDoData(Pagina(reaberta)) == esperado, $"origem de {origem} px: vale na abertura seguinte");
                    Exige(Lado(loja.Payload!) == 64, "os amigos seguem recebendo 64 px");
                }
                loja.Clear();
                Exige(Directory.GetFiles(guarda).Length == 0, "remover apaga as cópias");
                const string id = "123456789012345678", codigo = "0123456789abcdef0123456789abcdef";
                Exige(Streemu.Ui.Avatars.DiscordAvatarUrl.TryBuild(id, codigo, out var meu, 256) && meu.Query == "?size=256", "o meu do Discord vem maior");
                Exige(Streemu.Ui.Avatars.DiscordAvatarUrl.TryBuild(id, codigo, out var amigo) && amigo.Query == "?size=64", "o dos amigos não muda");
                Exige(Streemu.Ui.Avatars.DiscordAvatarUrl.TryBuild(id, "a_" + codigo, out var animado, 256) && animado.Query == "?size=64", "o animado não cresce");
            }
            finally { try { Directory.Delete(pasta, true); } catch { } }
        });
    }
}
