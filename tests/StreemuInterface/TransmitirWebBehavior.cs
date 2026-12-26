using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu;
using Streemu.Media;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;

/// <summary>
/// As ações da tela Transmitir na MainForm de verdade, dentro do --casca-web-check (spec 048; a casca já está de pé). Nada é capturado nem transmitido: a "live no ar" é o campo
/// do transmissor posto em verdadeiro, a janela escolhida tem um identificador que não existe e STREEMU_TEST_UI_ONLY=1 deixa a lista de fontes vazia.
/// </summary>
static class TransmitirWebBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static async Task Run(MainForm form, Func<string, Task<string>> js, Func<string, string, Task> esperar)
    {
        object? Chamar(string metodo, params object?[] args)
        {
            var m = typeof(MainForm).GetMethod(metodo, Hidden) ?? throw new InvalidOperationException("sem o método " + metodo);
            return m.Invoke(form, args);
        }
        FieldInfo Info(string campo) => typeof(MainForm).GetField(campo, Hidden) ?? throw new InvalidOperationException("sem o campo " + campo);
        object? Ler(string campo) => Info(campo).GetValue(form);
        void Definir(string campo, object? valor) => Info(campo).SetValue(form, valor);
        void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException("transmitir web: " + motivo); }
        async Task Ate(Func<bool> condicao, string motivo)
        {
            var fim = Environment.TickCount64 + 10_000;
            while (!condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException("transmitir web: " + motivo); await Task.Delay(50); }
        }
        var transmissor = Ler("_sender")!;
        var rodando = transmissor.GetType().GetField("_running", Hidden)!;
        void NoAr(bool no) => rodando.SetValue(transmissor, no);

        var modulo = ((IEnumerable)Ler("_modulosWeb")!).Cast<object>().Select(i => (ModuloDaPonte)i.GetType().GetField("Item2")!.GetValue(i)!).Single(m => m.Nome == "transmitir");
        void Agir(string acao, string dados = "{}") => modulo.Acoes[acao].Sincrona!(new LeitorDeDados(JsonDocument.Parse(dados).RootElement.Clone()));
        string? Recusa(string acao, string dados = "{}")
        {
            try { Agir(acao, dados); return null; }
            catch (RecusaDaPonte e) { return e.Frase; }
        }
        SalaPrivada Privada() => (SalaPrivada)typeof(MainForm).GetProperty("Privada", Hidden)!.GetValue(form)!;
        RascunhoDaTransmissao? Rascunho() => (RascunhoDaTransmissao?)Ler("_rascunhoWeb");
        RascunhoDaTransmissao Garantir(bool trocando) => (RascunhoDaTransmissao)Chamar("GarantirRascunhoWeb", trocando)!;
        GoLiveView? Nativa() => (GoLiveView?)Ler("_preparation");
        var fontes = (FontesDaTransmissao)Ler("_fontesWeb")!;
        CaptureSource Falsa() => new() { Label = "jogo", IsWindow = true, Handle = new IntPtr(0x7FFF0001), ProcessName = "jogo" };
        void Ir(string rota) => Chamar("IrParaRota", rota, null);

        Ir("transmitir");
        await Ate(() => Ler("_telaNaCasca") as string == "transmitir", "a tela não entrou");
        Definir("_rascunhoWeb", null);

        // item 4: rascunho novo não escolhe de lista velha
        fontes.Sincronizar([(Falsa(), "Jogo velho")]);
        Definir("_fontesWebCarregadas", true);
        var r = Garantir(false);
        Check(fontes.Fontes.Count == 0 && !(bool)Ler("_fontesWebCarregadas")! && r.Selecionada == null, "o rascunho novo tem de invalidar a lista");
        await Ate(() => (bool)Ler("_fontesWebCarregadas")! || modulo.Estado()["fontes"] != null, "a listagem não voltou");

        // item 2: "Aplicar alteração" sem live não começa outra; fonte que não está na lista é recusada
        Check(Recusa("comecar", """{"modo":"trocar"}""") is { } f1 && f1.Contains("parou"), "trocar sem live tem de ser recusado");
        Check(Recusa("selecionar", """{"id":"f999"}""") is { } f2 && f2.Contains("fechou"), "fonte que não existe");
        Check(Recusa("comecar", """{"modo":"preparar"}""") is { } f3 && f3.Contains("Escolha"), "sem fonte não começa");
        Check(!(bool)Ler("_preparationBusy")!, "nenhuma recusa deixa ocupado");

        // começar duas vezes, e a janela escolhida que fechou (o identificador não existe: nada é transmitido)
        fontes.Sincronizar([(Falsa(), "Jogo")]);
        Definir("_fontesWebCarregadas", true);
        Agir("selecionar", $$"""{"id":"{{fontes.ParaAPagina[0].Id}}"}""");
        Agir("comecar", """{"modo":"preparar"}""");
        Check(Recusa("comecar", """{"modo":"preparar"}""") is { } f4 && f4.Contains("Espere"), "o segundo começar tem de ser recusado");
        await Ate(() => !(bool)Ler("_preparationBusy")!, "a preparação não terminou");
        Check(Rascunho()?.Falha?.Contains("fechou") == true, "a janela fechada vira falha com motivo: " + Rascunho()?.Falha);

        // o painel do Início (janela larga): as mesmas ações com o Início à vista. A janela de teste não tem conta (o Início dela não é da casca), então a rota é posta à mão
        {
            bool emFoco = false;
            Definir("_focoDeTeste", (Func<bool>)(() => emFoco));
            bool AVista() => (bool)typeof(MainForm).GetProperty("TransmitirAVista", Hidden)!.GetValue(form)!;
            var vigia = (System.Windows.Forms.Timer)Ler("_vigiaTransmitirWeb")!;
            Definir("_rascunhoWeb", null);
            Definir("_telaNaCasca", "inicio");
            vigia.Stop(); // vinha ligada da tela Transmitir
            Check(!AVista(), "sem o painel o Início não lista");
            Agir("painel", """{"aberto":true}""");
            Check(AVista() && vigia.Enabled, "o painel aberto no Início liga a vigia");
            modulo.Estado(); // o rascunho novo invalida a lista
            await Task.Delay(2200); // mais que um laço da vigia
            Check(!(bool)Ler("_fontesWebCarregadas")!, "no Início sem o Streemu em foco nada é listado");
            emFoco = true;
            await Ate(() => (bool)Ler("_fontesWebCarregadas")!, "com o foco a lista vem");

            // o painel nasce com o app, antes do jogo: ao voltar o foco a escolha automática se refaz; a da pessoa fica
            CaptureSource telaUm = new() { Label = "Tela 1", IsWindow = false, Handle = new IntPtr(0x7FFF0002), IsPrimary = true }, jogo = new() { Label = "jogo", IsWindow = true, Handle = new IntPtr(0x7FFF0001), ProcessName = "jogo", IsFullScreen = true };
            string? Escolhida() => fontes.Fonte(Rascunho()?.Selecionada ?? "")?.Label;
            void Abertas(params CaptureSource[] quais) => Definir("_janelasDeTeste", (Func<Task<List<CaptureSource>>>)(() => Task.FromResult(quais.ToList())));
            void Evento(string nome) => typeof(Form).GetMethod(nome, Hidden, [typeof(EventArgs)])!.Invoke(form, [EventArgs.Empty]); // OnActivated e OnDeactivate, como o Windows os dispara
            void Sair() { Evento("OnDeactivate"); emFoco = false; }
            async Task Voltar(string esperada, string motivo) { emFoco = true; Evento("OnActivated"); await Ate(() => Escolhida() == esperada, motivo + " Ficou: " + Escolhida()); }
            Definir("_rascunhoWeb", null);
            Abertas(telaUm);
            modulo.Estado();
            await Ate(() => Escolhida() == "Tela 1", "sem jogo aberto a escolha é a tela principal");
            var vistaDeAntes = Ler("_preparationView");
            Definir("_preparationView", false);
            vigia.Stop(); // só o foco e o clique relistam daqui em diante

            // o clique em Começar que traz o Streemu de volta corre com a lista nova, nas três ordens: nenhuma começa com uma fonte que a pessoa não viu
            foreach (string ordem in new[] { "a lista chega antes do clique", "a lista chega logo depois do clique", "a lista demora" })
            {
                Sair();
                Abertas(telaUm);
                await Voltar("Tela 1", ordem + ": a escolha não voltou à tela.");
                string vista = fontes.IdDe(telaUm)!;
                Sair();
                var lista = new TaskCompletionSource<List<CaptureSource>>();
                Definir("_janelasDeTeste", (Func<Task<List<CaptureSource>>>)(() => lista.Task));
                emFoco = true;
                Evento("OnActivated");
                await Ate(() => (bool)Ler("_listandoWeb")!, ordem + ": voltar o foco não relistou");
                if (ordem.Contains("antes")) { lista.SetResult([telaUm, jogo]); await Ate(() => Escolhida() == "jogo", ordem + ": a escolha não foi refeita"); }
                Agir("comecar", $$"""{"modo":"preparar","fonte":"{{vista}}"}""");
                if (ordem.Contains("logo")) lista.SetResult([telaUm, jogo]);
                if (ordem.Contains("demora")) { await Task.Delay(400); Check((bool)Ler("_preparationBusy")!, ordem + ": não esperou a lista"); lista.SetResult([telaUm, jogo]); }
                await Ate(() => !(bool)Ler("_preparationBusy")!, ordem + ": a conferência não terminou");
                Check(Escolhida() == "jogo" && Rascunho()?.Falha?.Contains("Confira") == true, $"{ordem}: começou com o que a pessoa não viu: {Escolhida()} / {Rascunho()?.Falha}");
            }
            // o segundo clique, já com o jogo à vista, passa da conferência (a janela de mentira não existe, então a recusa é a de sempre)
            Agir("comecar", $$"""{"modo":"preparar","fonte":"{{fontes.IdDe(jogo)}}"}""");
            await Ate(() => !(bool)Ler("_preparationBusy")!, "o segundo clique não terminou");
            Check(Rascunho()?.Falha?.Contains("fechou") == true, "o segundo clique não passou da conferência: " + Rascunho()?.Falha);
            // o jogo que o app escolheu fecha com o Streemu à frente: outra fonte entra no lugar, sem deixar o botão apagado
            Abertas(telaUm);
            Chamar("ListarFontesWeb");
            await Ate(() => Escolhida() == "Tela 1", "a escolha automática que fechou não foi refeita");
            Check(Rascunho()?.Falha is { } avisoFechou && avisoFechou.Contains("jogo fechou") && avisoFechou.Contains("Tela 1"), "a troca por uma fonte que fechou precisa avisar: " + Rascunho()?.Falha);
            Abertas(telaUm, jogo); // a janela de verdade do jogo, logo depois da de abertura
            Chamar("ListarFontesWeb");
            await Ate(() => Escolhida() == "jogo", "o jogo reabriu e a escolha ficou na tela");
            Check(Rascunho()?.Falha is { } avisoVoltou && !avisoVoltou.Contains("fechou") && avisoVoltou.Contains("jogo"), "a volta do jogo precisa avisar o que está marcado: " + Rascunho()?.Falha);
            Abertas(telaUm);
            Chamar("ListarFontesWeb");
            await Ate(() => Escolhida() == "Tela 1", "o segundo fechamento não refez a escolha");
            Definir("_preparationView", vistaDeAntes);
            vigia.Start();
            Agir("selecionar", $$"""{"id":"{{fontes.IdDe(telaUm)}}"}""");
            Sair();
            await Voltar("Tela 1", "a escolha da pessoa foi trocada.");
            await Task.Delay(1800); // e o laço seguinte também não a troca
            Check(Escolhida() == "Tela 1", "o laço da vigia trocou a escolha da pessoa: " + Escolhida());
            // o que a pessoa escolheu e fechou não vira outra coisa sozinho
            Abertas(telaUm, jogo);
            await Ate(() => fontes.IdDe(jogo) != null, "o jogo não voltou à lista");
            Agir("selecionar", $$"""{"id":"{{fontes.IdDe(jogo)}}"}""");
            Abertas(telaUm);
            await Ate(() => fontes.IdDe(jogo) == null, "o jogo não saiu da lista");
            Check(Rascunho()?.Selecionada == null, "a escolha da pessoa que fechou virou outra fonte: " + Escolhida());
            Definir("_janelasDeTeste", null);

            // começar pelo painel: não há preparação de onde voltar, e o "antes" de outra visita não vale
            var antes = Info("_beforePreparation").FieldType;
            Definir("_beforePreparation", Enum.Parse(antes, "Settings"));
            Definir("_editingTransmission", true); // um "Trocar" abandonado
            Definir("_preparationView", false);
            fontes.Sincronizar([(Falsa(), "Jogo")]);
            Definir("_fontesWebCarregadas", true);
            Agir("selecionar", $$"""{"id":"{{fontes.ParaAPagina[0].Id}}"}""");
            Agir("comecar", """{"modo":"preparar"}""");
            Check(Ler("_beforePreparation")!.ToString() == "Home" && !(bool)Ler("_editingTransmission")!, "começar pelo painel não herda a tela nem a troca de antes");
            await Ate(() => !(bool)Ler("_preparationBusy")!, "a preparação do painel não terminou");
            Check(Rascunho()?.Falha?.Contains("fechou") == true && !(bool)Ler("_preparationView")!, "a falha fica no painel do Início: " + Rascunho()?.Falha);

            Agir("painel", """{"aberto":false}""");
            Check(!AVista() && !vigia.Enabled, "o painel fechado para a vigia");
            Agir("painel", """{"aberto":true}""");
            Ir("configuracoes"); // sair do Início, mesmo sem a página avisar
            await Ate(() => Ler("_telaNaCasca") as string == "configuracoes", "as Configurações não entraram");
            Check(!(bool)Ler("_painelDoTransmitir")! && !AVista() && !vigia.Enabled, "sair do Início fecha o painel");
            Agir("painel", """{"aberto":true}""");
            Check(!(bool)Ler("_painelDoTransmitir")!, "fora do Início o painel não abre");
            Definir("_focoDeTeste", null);
            Ir("transmitir");
            await Ate(() => Ler("_telaNaCasca") as string == "transmitir", "a tela não voltou");
        }

        // item 3: a privada que cai durante a troca volta privada; a frase velha de troca não é carregada
        NoAr(true);
        Definir("_editingTransmission", true);
        Definir("_preparationView", true);
        var troca = Garantir(true);
        troca.Falha = "frase velha";
        Privada().Iniciar("s-teste");
        Chamar("PrivadaAoParar");
        NoAr(false);
        var nova = Garantir(false);
        Check(nova.Privada && !nova.Trocando, "a privada que caiu tem de voltar privada");
        Check(nova.Falha == null, "a frase de uma troca que não derrubou a live não volta");
        Definir("_editingTransmission", false);
        NoAr(true);
        Definir("_editingTransmission", true);
        var troca2 = Garantir(true);
        troca2.Falha = "A transmissão parou durante a troca.";
        troca2.CaiuNaTroca = true;
        NoAr(false);
        Check(Garantir(false).Falha == troca2.Falha, "a falha da troca que derrubou a live volta");
        Definir("_editingTransmission", false);

        // item 1: a casca deixa de cobrir durante "Preparando…": a tela de reserva nasce ocupada, com o rascunho, sem estourar
        var ocupado = Garantir(false);
        ocupado.Privada = true;
        ocupado.Altura = 720;
        ocupado.FonteDesejada = Falsa(); ocupado.DesejadaPelaPessoa = true;
        Definir("_preparationBusy", true);
        Definir("_cascaCobre", false);
        Chamar("PlacePreparation");
        Check(Nativa() is { Privada: true, SelectedPreset.Height: 720 }, "a tela de reserva tem de levar o rascunho");
        Definir("_preparationBusy", false);
        Definir("_cascaCobre", true);
        Chamar("PlacePreparation");
        Check(Nativa() == null && Rascunho() is { Privada: true, Altura: 720, DesejadaPelaPessoa: true }, "de volta à casca, a escolha da tela de reserva volta para o rascunho");

        // item 6: queda da casca (ela só volta depois de sair): Transmitir e Convidados usam as telas de sempre, com o rascunho
        Ir("inicio");
        CascaWeb.Sessao.RegistrarFalha(Streemu.Telemetria.MotivoDoFallbackWeb.ProcessoCaiu);
        Chamar("OpenGoLive", false, null);
        Check(!(bool)Ler("_cascaCobre")! && Nativa() is { Privada: true, SelectedPreset.Height: 720 }, "sem a casca, a preparação de sempre leva o rascunho");

        // item 5: com a interface nova o Início (janela larga) não monta preparação própria
        var tamanho = form.Size;
        Ir("inicio"); // sai da preparação (e da casca caída) antes de medir o Início
        Nativa()?.Dispose();
        Definir("_preparation", null);
        Definir("_rascunhoWeb", null);
        form.Size = new Size(1900, 800);
        Check(((HomeView)Ler("_homePage")!).HasPreparationSpace, "o Início deveria ter espaço para a coluna neste tamanho");
        Chamar("PlacePreparation");
        Check(Nativa() == null, "o Início não pode montar a preparação com a interface nova");
        form.Size = tamanho;

        NoAr(true);
        Privada().Iniciar("s-teste");
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.Sessao.RegistrarFalha(Streemu.Telemetria.MotivoDoFallbackWeb.ProcessoCaiu); // o Início acima liberou a volta: cai de novo
        Chamar("AbrirConvidados");
        var janela = (Form?)Ler("_convidadosForm");
        Check(janela is { IsDisposed: false, Visible: true }, "sem a casca à vista, os convidados abrem na janela de sempre");
        janela!.Close();
        CascaWeb.ReiniciarParaTeste();
        Ir("inicio");

        // remover convidado
        Definir("_privada", new SalaPrivada(_ => true));
        Privada().Iniciar("s-teste");
        Check(Privada().Convidar("c-amigo0000001", "Ana").Ok, "o convite de teste não saiu");
        Ir("transmitir");
        await esperar("!!document.querySelector('.tx .tx-no-ar')", "Sua transmissão não montou");
        Check(Recusa("remover", """{"id":"c-outro0000001"}""") != null, "quem não está convidado não sai");
        Agir("remover", """{"id":"c-amigo0000001"}""");
        await Ate(() => !Privada().EstaNaLista("c-amigo0000001"), "o convidado não saiu");

        // item 7: sem miniatura do vídeo, a fonte no ar fica sem imagem (nada é fotografado)
        var mini = await modulo.Acoes["miniatura"].Assincrona!(new LeitorDeDados(JsonDocument.Parse("""{"id":"atual","versao":1}""").RootElement.Clone()), default);
        Check(mini!["imagem"] == null, "sem miniatura do vídeo não há imagem");

        // encerrar com pergunta: uma por vez; cancelar mantém, encerrar para
        const string HaCaixa = "!!document.querySelector('.dlg')", SemCaixa = "!document.querySelector('.dlg')";
        var pergunta = (Task)Chamar("PerguntarEEncerrarAsync", "teste", "Encerrar a sua transmissão? 1 pessoa está assistindo.")!;
        Check(((Task)Chamar("PerguntarEEncerrarAsync", "teste", "outra")!).IsCompleted, "a segunda pergunta não entra na fila");
        await esperar(HaCaixa, "a pergunta de encerrar não apareceu");
        await js("document.querySelector('.dlg [data-botao=\"cancelar\"]').click();true");
        await pergunta;
        Check((bool)rodando.GetValue(transmissor)!, "cancelar não encerra");
        await esperar(SemCaixa, "a caixa ficou");
        pergunta = (Task)Chamar("PerguntarEEncerrarAsync", "teste", "Encerrar a sua transmissão? 1 pessoa está assistindo.")!;
        await esperar(HaCaixa, "a pergunta de encerrar não apareceu de novo");
        await js("document.querySelector('.dlg [data-botao=\"encerrar\"]').click();true");
        await pergunta;
        Check(!(bool)rodando.GetValue(transmissor)!, "confirmar encerra");
        await esperar(SemCaixa, "a caixa ficou");
        Privada().Encerrar();
        Definir("_rascunhoWeb", null);
        Console.WriteLine("  transmitir: rascunho, modos, queda no meio, tela de reserva, convidados e encerrar.");
    }
}
