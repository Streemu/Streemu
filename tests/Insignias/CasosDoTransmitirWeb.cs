using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Ui;
using Streemu.Ui.Web;

// A tela Transmitir e "Sua transmissão" na casca (spec 048, módulo "transmitir"; Ui/Web/TransmitirDaPonte.cs): o JSON que sai, as regras do rascunho e das fontes e o que nunca pode vazar.
// Regra pura: nenhum caso captura tela, abre janela nem transmite. As ações da janela (MainForm.TransmitirWeb.cs) só com o app rodando.
static class CasosDoTransmitirWeb
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static CaptureSource Janela(int id, string processo = "jogo", bool cheia = false) =>
        new() { Label = processo, IsWindow = true, Handle = new IntPtr(id), ProcessName = processo, IsFullScreen = cheia };

    static CaptureSource Tela(int id, bool principal = false) => new() { Label = "tela", IsWindow = false, Handle = new IntPtr(id), IsPrimary = principal };

    static EstadoDaTransmissao Estado(string modo = TransmitirDaPonte.ModoPreparar, string? selecionada = "f1", bool? privada = false, LiveDaTransmissao? live = null,
        bool ocupado = false, string? falha = null) =>
        new(modo, ocupado, "Abrindo o túnel…", falha, false, false, [new FonteDaPagina("f1", true, "Tela inteira"), new FonteDaPagina("f2", false, "Jogo")], selecionada, 3,
            1080, 60, 1, privada, [new PessoaDaTransmissao("c-b", "Bruno", true), new PessoaDaTransmissao("c-a", "Ana", false)],
            [(TransmitirDaPonte.OpcaoOfertaNoJogo, "Avisar", "Nota", true)], live, null, 0);

    public static void Registrar(Action<string, Action> caso)
    {
        caso("transmitir web: o texto limpo não leva e-mail, pasta, IP nem caractere de controle", () =>
        {
            string limpo = TransmitirDaPonte.LimparTexto("Caixa - fulano.tal@exemplo.com.br\tD:\\pasta-de-fulano\\Videos\\clipe.mp4 em 203.0.113.7", 200);
            Exige(!limpo.Contains("fulano"), limpo);
            Exige(limpo.Contains("•••@exemplo.com.br") && limpo.Contains("clipe.mp4") && !limpo.Contains("Videos") && !limpo.Contains("203.0.113.7") && !limpo.Contains('\t'), limpo);
            Exige(TransmitirDaPonte.LimparTexto(new string('a', 500)).Length == TransmitirDaPonte.MaximoDoNome, "corta no máximo");
            Exige(TransmitirDaPonte.LimparTexto(null) == "", "nulo vira vazio");
        });

        caso("transmitir web: o JSON de preparar leva opções, privacidade e a fonte escolhida", () =>
        {
            var j = TransmitirDaPonte.Montar(Estado());
            Exige((string)j["modo"]! == "preparar" && (string)j["botao"]! == "Começar a transmitir" && (bool)j["podeComecar"]!, j.ToJsonString());
            Exige((string)j["fontes"]!["selecionada"]! == "f1" && (string)j["fontes"]!["itens"]![1]!["tipo"]! == "janela", j.ToJsonString());
            Exige(j["opcoes"]!["alturas"]!.AsArray().Count == Preset.PickerHeights.Length && (bool)j["opcoes"]!["quadros"]![2]!["beta"]!, j.ToJsonString());
            Exige((string)j["privacidade"]!["amigos"]![0]!["nome"]! == "Ana" && (int)j["privacidade"]!["maximo"]! == RascunhoDaTransmissao.MaximoDeConvidados, j.ToJsonString());
            Exige(j["live"] is null && j["falha"] is null && (string)j["progresso"]! == "", j.ToJsonString());
        });

        caso("transmitir web: sem fonte à escolha não começa; ocupado, falha e troca mudam o botão", () =>
        {
            var sumiu = TransmitirDaPonte.Montar(Estado(selecionada: "f9"));
            Exige(!(bool)sumiu["podeComecar"]! && sumiu["fontes"]!["selecionada"] is null, sumiu.ToJsonString());
            var ocupado = TransmitirDaPonte.Montar(Estado(ocupado: true));
            Exige((string)ocupado["botao"]! == "Preparando…" && !(bool)ocupado["podeComecar"]! && (string)ocupado["progresso"]! == "Abrindo o túnel…", ocupado.ToJsonString());
            var falhou = TransmitirDaPonte.Montar(Estado(falha: "Não deu para transmitir: a janela fechou em C:\\Jogos\\x\\jogo.exe."));
            Exige((string)falhou["botao"]! == "Tentar novamente" && !falhou.ToJsonString().Contains("Jogos"), falhou.ToJsonString());
            var troca = TransmitirDaPonte.Montar(Estado(TransmitirDaPonte.ModoTrocar, privada: null));
            Exige((string)troca["botao"]! == "Aplicar alteração" && troca["privacidade"] is null, troca.ToJsonString());
        });

        caso("transmitir web: a live no ar não leva o formulário e ordena os convidados primeiro", () =>
        {
            var live = new LiveDaTransmissao("Jogo", "1080p 60 FPS", 1, [("c-a", "Ana", "data:image/png;base64,AA==")], false, true, new FonteDaPagina("atual", false, "Jogo"), 2,
                new ConvidadosDaLive([new PessoaConvite("c-z", "Zeca", false), new PessoaConvite("c-b", "Bruno", true), new PessoaConvite("c-a", "Ana", false)], 2, 6));
            var j = TransmitirDaPonte.Montar(Estado(TransmitirDaPonte.ModoMinhaLive, live: live));
            Exige(j["fontes"] is null && j["opcoes"] is null && j["podeComecar"] is null, j.ToJsonString());
            Exige((string)j["titulo"]! == "Sua transmissão" && (string)j["live"]!["resumo"]! == "1 pessoa assistindo" && (string)j["live"]!["previa"]! == "Ver sua prévia", j.ToJsonString());
            Exige((string)j["live"]!["quem"]![0]!["foto"]! == "data:image/png;base64,AA==", j.ToJsonString());
            Exige(!(bool)j["live"]!["linkDaLive"]! && (bool)TransmitirDaPonte.Montar(Estado(TransmitirDaPonte.ModoMinhaLive, live: live with { Privada = false, LinkDaLive = true }))["live"]!["linkDaLive"]!,
                "o botão do link segue o que a janela decidiu");
            var pessoas = j["live"]!["convidados"]!["pessoas"]!.AsArray();
            Exige((string)pessoas[0]!["nome"]! == "Bruno" && (string)pessoas[1]!["nome"]! == "Ana" && (string)pessoas[2]!["nome"]! == "Zeca", j.ToJsonString());
        });

        caso("transmitir web: o rascunho respeita o limite da sala e os valores iniciais da tela do app", () =>
        {
            var r = RascunhoDaTransmissao.Novo(false, 1080, 75, 7);
            Exige(r.Fps == Preset.Pick(1080, 75).Fps && r.Som == 0 && !r.Privada, $"{r.Fps}/{r.Som}");
            for (int i = 0; i < RascunhoDaTransmissao.MaximoDeConvidados; i++) Exige(r.Marcar("c-" + i, true) == null, "cabe " + i);
            Exige(r.Marcar("c-0", true) == null, "marcar de novo não conta");
            Exige(r.Marcar("c-extra", true) == RascunhoDaTransmissao.FraseDoLimite && !r.Marcados.Contains("c-extra"), "passou do limite");
            Exige(r.Marcar("c-0", false) == null && r.Marcar("c-extra", true) == null, "desmarcar libera a vaga");
        });

        caso("transmitir web: as fontes têm id próprio, telas primeiro, e o identificador do Windows não sai", () =>
        {
            var fontes = new FontesDaTransmissao();
            var jogo = Janela(987654);
            Exige(fontes.Sincronizar([(jogo, "Jogo"), (Tela(111222, true), "Tela inteira")]), "lista nova é mudança");
            var antes = fontes.ParaAPagina;
            Exige(antes[0].Tela && !antes[1].Tela, "telas primeiro");
            Exige(!fontes.Sincronizar([(Janela(987654), "Jogo"), (Tela(111222, true), "Tela inteira")]), "a mesma lista não é mudança");
            Exige(fontes.Fonte(antes[1].Id)?.Handle == jogo.Handle && fontes.IdDe(Janela(987654)) == antes[1].Id, "quem continua aberta guarda o id");
            Exige(fontes.Sincronizar([(Janela(987654), "Jogo - fase 2")]), "trocar o nome é mudança");
            Exige(fontes.Fonte(antes[0].Id) == null && fontes.IdDe(Tela(111222)) == null, "quem saiu não se acha");
            var j = TransmitirDaPonte.Montar(Estado() with { Fontes = fontes.ParaAPagina }).ToJsonString();
            Exige(!j.Contains("987654") && !j.Contains("111222"), j);
        });

        caso("transmitir web: cada janela fica na posição dela com a tela aberta", () =>
        {
            var fontes = new FontesDaTransmissao();
            CaptureSource tela = Tela(1, true), a = Janela(2), b = Janela(3), nova = Janela(4), tela2 = Tela(5);
            string Nomes() => string.Join(",", fontes.ParaAPagina.Select(f => f.Nome));
            fontes.Sincronizar([(a, "A"), (b, "B"), (tela, "T")]);
            Exige(!fontes.Sincronizar([(b, "B"), (a, "A"), (tela, "T")]), "só a ordem da lista mudou: não é mudança");
            // a aba de A virou "Z" (iria para o fim) e uma janela abriu com título que iria para o começo
            fontes.Sincronizar([(nova, "0"), (b, "B"), (a, "Z"), (tela, "T")]);
            Exige(Nomes() == "T,Z,B,0", Nomes());
            fontes.Sincronizar([(nova, "0"), (b, "B"), (tela, "T"), (tela2, "T2")]);
            Exige(Nomes() == "T,T2,B,0", Nomes());
            var idDeB = fontes.IdDe(b);
            fontes.RefazerOrdem();
            fontes.Sincronizar([(nova, "0"), (b, "B"), (tela, "T")]);
            Exige(Nomes() == "T,0,B" && fontes.IdDe(b) == idDeB, "entrar de novo na tela usa a ordem da lista e guarda os ids: " + Nomes());
            fontes.Sincronizar([(b, "B"), (nova, "Z"), (tela, "T")]);
            Exige(Nomes() == "T,Z,B", "refazer vale uma vez só: " + Nomes());
        });

        caso("transmitir web: o jogo que passou para tela cheia depois de listado é a escolha automática", () =>
        {
            var fontes = new FontesDaTransmissao();
            CaptureSource tela = Tela(1, true);
            fontes.Sincronizar([(tela, "T"), (Janela(2, "outro"), "J")]);
            var id = fontes.IdDe(Janela(2));
            fontes.Sincronizar([(tela, "T"), (Janela(2, "outro", cheia: true), "J")]);
            Exige(fontes.IdDe(RegrasDaFonte.Inicial(fontes.Fontes, null, null)) == id, "a lista guardou o tamanho antigo da janela");
            fontes.Sincronizar([(tela, "T"), (Janela(2, "outro"), "J")], f => f.IsWindow);
            Exige(fontes.IdDe(RegrasDaFonte.Inicial(fontes.Fontes, null, null)) == id, "o jogo em tela cheia que minimizou deixou de ser a escolha");
            CaptureSource velho = Janela(2, "outro", cheia: true), novo = Janela(3, "novo", cheia: true);
            Exige(ReferenceEquals(RegrasDaFonte.Inicial([tela, velho, novo], null, null, f => f == velho), novo), "o jogo minimizado ganhou do que está aberto");
            Exige((string?)TransmitirDaPonte.Montar(Estado() with { Falha = "x", SoAviso = true })["botao"] != "Tentar novamente", "o aviso da fonte não é falha: ninguém tentou ainda");
        });

        caso("transmitir web: a fonte inicial segue a regra da tela do app", () =>
        {
            CaptureSource principal = Tela(1, true), outra = Tela(2), janela = Janela(3, "editor"), ultimo = Janela(4, "jogo"), cheia = Janela(5, "outro", cheia: true);
            IReadOnlyList<CaptureSource> todas = [principal, outra, janela, ultimo, cheia];
            Exige(RegrasDaFonte.Inicial(todas, Janela(3, "editor"), "jogo") == janela, "a atual vence");
            Exige(RegrasDaFonte.Inicial(todas, null, "jogo") == cheia, "tela cheia antes do último programa");
            Exige(RegrasDaFonte.Inicial([principal, outra, janela, ultimo], null, "JOGO") == ultimo, "o último programa");
            Exige(RegrasDaFonte.Inicial([outra, principal, janela], null, null) == principal, "por fim o monitor principal");
        });
    }
}
