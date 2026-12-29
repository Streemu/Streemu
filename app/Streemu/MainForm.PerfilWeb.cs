using Streemu.Net;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O Perfil da casca web (spec 048, F7; <c>Ui/Web/Ponte.Perfil.cs</c>, <c>Ui/Web/PerfilDaCasca.cs</c>): a categoria Perfil das Configurações mostra o cartão da própria pessoa, o fichário e a lista de amigos com o cartão
/// flutuante de cada um. Aqui ficam só as ligações com a janela (a conta, a sala, os avatares) e o aviso <c>perfil.mudou</c> quando a sala muda; nada de LIVE é tocado: a sala é só lida (<c>_room</c> e <c>_friendAvatars</c>)
/// e o aviso vem de um tique próprio, que só trabalha com a aba Perfil à vista. A escolha da insígnia e da moldura passa pelo mesmo servidor (<c>POST /conta/insignia</c>) do cartão do WinForms.
/// </summary>
public sealed partial class MainForm
{
    PerfilDaCasca? _perfilDaCasca;
    System.Windows.Forms.Timer? _perfilWebTimer;
    string _perfilWebAssinatura = "", _perfilWebEuAssinatura = "", _perfilWebCatalogo = "";
    bool _perfilWebLeve, _perfilWebSom, _perfilWebAoVivo, _perfilWebFoco;

    PerfilDaCasca PerfilDaCascaWeb => _perfilDaCasca ??= PerfilDaCasca.Criar(new(
        Conta: () => PerfilDaCasca.DaConta(_conta),
        Sala: PessoasDaSalaParaOPerfil,
        MeuApelido: () => Nick,
        Avatar: id => ArteParaAPagina.DoAvatar(id == null ? MyAvatarImage() : _friendAvatars?.ImageOf(id)),
        MeuVisualDaSala: VisualDaSalaOuDeTeste,
        Liberado: () => Insignias07.Ligado,
        Avisar: (quem, id) =>
        {
            if (_cascaWeb is { EmPe: true } casca && _cascaPaginaPronta) casca.EmitirPerfilMudou(quem, id);
            if (BarraWebAtiva) _barraWeb?.EmitirPerfilMudou(quem, id); // a barra lateral lê a mesma fonte (MainForm.BarraWeb.cs)
        },
        Agora: () => DateTime.UtcNow,
        Encerrado: () => IsDisposed,
        OrdemDe: id => _state.FicharioOrdem.TryGetValue(id, out var o) ? o : [],
        GuardarOrdem: GuardarOrdemDoFichario, // F7b: a cópia local da ordem do fichário (STREEMU_NOSTATE: AppState.Save não grava); a da conta vai pelo PerfilDaCasca
        XpDeTeste: () => Binarios.SubstituicaoLiberada ? Environment.GetEnvironmentVariable("STREEMU_TEST_XP") : null, // só Debug ou teste (mesma regra do STREEMU_TEST_INSIGNIAS07)
        NovasMudaram: novas => AplicarNovas(novas), // spec 054: a leitura da casca e a marcação como vista mexem no selo da barra e no pontinho sem esperar a releitura da WinForms
        OrdemPendente: id => _state.FicharioOrdemPendente.Contains(id),
        MarcarOrdemPendente: MarcarOrdemDoFicharioPendente));

    System.Windows.Forms.Timer? _ordemTimer;
    bool _ordemPorGravar;

    // ------------------------------------------------------------------ o XP anda depois do pulso de uso

    System.Windows.Forms.Timer? _releituraDoXp;

    /// <summary>
    /// O app acabou de mandar um pulso de uso (a cada 5 min): relê a conta 20 s depois, para a barra e o cartão "Seu nível" andarem sem a pessoa fazer nada (a releitura avisa a página pelo <c>perfil.mudou</c>).
    /// O que ela pega e o que não: o servidor só credita um minuto quando o pulso de OUTRA conta o confirma (`relay/uso.js`, `blocoConfirmado`). Se o do amigo já tinha chegado, o crédito sai no instante em que o
    /// nosso pulso é processado e a releitura o mostra; se o do amigo chega depois, o XP vem só com ele (até ~5 min), e quem pega é a releitura de 60 s da própria fonte do Perfil enquanto a página a pede.
    /// Por isso o prazo é curto (basta o servidor processar o pulso), não "um minuto": esperar mais não traria crédito novo. UM agendamento só, que cada pulso renova (Stop e Start no mesmo timer de disparo
    /// único): sem laço e sem timer acumulando. Só com as insígnias da 0.7.0 ligadas e a casca web de pé; sem as duas coisas o app é o de antes (e a conferência é refeita no disparo).
    /// </summary>
    void AgendarReleituraDoXp()
    {
        if (!ReleituraDoXpPossivel()) return;
        if (_releituraDoXp == null)
        {
            _releituraDoXp = new System.Windows.Forms.Timer { Interval = 20_000 };
            _releituraDoXp.Tick += (_, _) =>
            {
                _releituraDoXp?.Stop();
                if (!ReleituraDoXpPossivel()) return; // a chave caiu ou a casca web caiu para o WinForms enquanto esperava: nada de GET
                try { _perfilDaCasca?.LerAgora(); } catch { /* o perfil nunca vira janela de erro */ }
            };
            Disposed += (_, _) => _releituraDoXp?.Dispose();
        }
        _releituraDoXp.Stop();
        _releituraDoXp.Start();
    }

    bool ReleituraDoXpPossivel() => Insignias07.Ligado && _perfilDaCasca != null && (_cascaWeb is { EmPe: true } && _cascaPaginaPronta || BarraWebAtiva);

    /// <summary>
    /// Cada arrasto no fichário manda a ordem inteira: a memória muda na hora (a resposta já vem com a ordem nova) e o disco só uma vez, 500 ms depois do último arrasto, para a gravação do estado não cair
    /// dentro do clique (o <c>AppState.Save</c> escreve o arquivo inteiro, na thread da janela). O que ficou pendente é gravado ao fechar a janela (<see cref="GravarOrdemPendente"/>).
    /// </summary>
    void GuardarOrdemDoFichario(string id, IReadOnlyList<string> ordem)
    {
        _state.FicharioOrdem[id] = [.. ordem];
        AgendarGravacaoDaOrdem();
    }

    /// <summary>A ordem local desta conta ainda não foi confirmada pelo servidor (ou acabou de ser): grava junto da ordem, para o reenvio valer depois de reiniciar o app.</summary>
    void MarcarOrdemDoFicharioPendente(string id, bool pendente)
    {
        if (_state.FicharioOrdemPendente.Contains(id) == pendente) return;
        if (pendente) _state.FicharioOrdemPendente.Add(id); else _state.FicharioOrdemPendente.Remove(id);
        AgendarGravacaoDaOrdem();
    }

    void AgendarGravacaoDaOrdem()
    {
        _ordemPorGravar = true;
        if (_ordemTimer == null)
        {
            _ordemTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _ordemTimer.Tick += (_, _) => GravarOrdemPendente();
            FormClosing += (_, _) => GravarOrdemPendente();
            Disposed += (_, _) => { GravarOrdemPendente(); _ordemTimer?.Dispose(); };
        }
        _ordemTimer.Stop(); _ordemTimer.Start(); // reinicia a contagem: só grava quando a pessoa parou de arrastar
    }

    void GravarOrdemPendente()
    {
        _ordemTimer?.Stop();
        if (!_ordemPorGravar) return;
        _ordemPorGravar = false;
        _state.Save();
    }

    FonteDePerfil FonteDePerfilDaCasca()
    {
        if (_perfilWebTimer == null)
        {
            _perfilWebTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _perfilWebTimer.Tick += (_, _) => TickPerfilWeb();
            _perfilWebTimer.Start();
            Disposed += (_, _) => _perfilWebTimer?.Dispose();
        }
        var p = PerfilDaCascaWeb;
        ArtesDaCasca.Possui = p.PodeVerAArte; // secreta que esta conta não tem não entrega camada à página
        return new FonteDePerfil(p.Obter, p.Escolher, p.Membros, p.Fichario, p.Ordenar, p.Carta, p.Destacar, () => LeveDaCascaWeb, () => SomDaCascaWeb, p.DefinirVisualDoFichario, p.MarcarVistas, () => [.. _state.FicharioDicasVistas], MarcarDicasDoFichario, () => _sender.Running || _fakeLive, () => FocoDaCascaWeb, p.FazerNoAtelie, ResponderACasca);
    }

    /// <summary>A resposta que só ficou pronta depois do servidor (<c>atelie.acao</c>): vai à casca, na thread da janela. Com a casca fora de pé não há a quem entregar.</summary>
    void ResponderACasca(string json)
    {
        try { if (_cascaWeb is { EmPe: true } casca && _cascaPaginaPronta) casca.Navegador?.CoreWebView2?.PostWebMessageAsJson(json); }
        catch (Exception e) { Log.Info($"Interface web: a ponte não enviou a mensagem ({e.GetType().Name})."); }
    }

    /// <summary>As dicas da primeira vez do fichário que a pessoa viu: só soma, grava na hora (são no máximo 10 em toda a vida do PC, então o <c>Save</c> inteiro na thread da janela não pesa).</summary>
    void MarcarDicasDoFichario(IReadOnlyList<string> ids)
    {
        bool mudou = false;
        foreach (var i in ids) if (!_state.FicharioDicasVistas.Contains(i)) { _state.FicharioDicasVistas.Add(i); mudou = true; }
        if (!mudou) return;
        _state.Save();
        AtualizarBarraWeb(); // o NOVO do item Insígnias some na hora (atelie-novidade), sem esperar o tique de 1 s
    }

    /// <summary>
    /// O modo leve das cartas na casca web só liga quando a PESSOA liga (o botão da folha no fichário ou "Animações leves", a mesma opção, guardada neste PC): nem live no ar, assistindo, Cinema, jogo em tela cheia nem PC fraco
    /// o ligam sozinhos (decisão de 2026-12-15). O movimento reduzido do Windows não liga o botão, mas a página deixa a carta como no leve e cala o som (acessibilidade). O fichário e a revelação do WinForms seguem o <see cref="IModoLeveDaInsignia"/> de antes.
    /// </summary>
    bool LeveDaCascaWeb => RevelacaoDeInsignias.LeveDaCascaWeb(Insignias07.Ligado, _state.AnimacoesLeves);

    /// <summary>Os sons do fichário web calam com o sino/teste (<see cref="IModoLeveDaInsignia.SomDaInsignia"/>) e também assistindo, no Cinema e em jogo em tela cheia (não misturar com o que a pessoa está ouvindo). Na minha live o som segue tocando de propósito (decisão de 2026-12-16): quem transmite quer mostrar o fichário com som; se não quiser, fecha o fichário ou desliga o som nele. O corte é só de som, não de imagem.</summary>
    bool SomDaCascaWeb => RevelacaoDeInsignias.SomDaCascaWeb(((IModoLeveDaInsignia)this).SomDaInsignia, FocoDaCascaWeb);

    /// <summary>O app está noutra atividade que pede silêncio e sossego da página (assistindo uma live de amigo, Cinema ou jogo em tela cheia exclusiva): a dica de gesto do fichário não aparece. É o que o `som` falso mistura com o sino desligado; sem o sino, quem silenciou o som ainda vê a dica.</summary>
    bool FocoDaCascaWeb => AssistindoLiveDeAmigo || NoCinema || JogoEmTelaCheiaExclusiva();

    /// <summary>Quem está no grupo além de mim: online primeiro (a ordem final é da <see cref="PerfilDaCasca"/>). Só lê a sala; uma pessoa em dois grupos aparece uma vez.</summary>
    IReadOnlyList<PessoaDaSala> PessoasDaSalaParaOPerfil()
    {
        if (Binarios.SubstituicaoLiberada && int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_BARRA_AMIGOS"), out int falsos) && falsos > 0) return AmigosDeTesteDaBarra(falsos);
        if (_room is not { } sala) return [];
        var lista = new List<PessoaDaSala>();
        foreach (var m in sala.Friends) lista.Add(new(m.Id, NomeNaTela(m), m.Visual, true, AoVivo: m.Live != null, Assistindo: IsWatching(m.Id)));
        foreach (var a in sala.Ausentes) if (a.Id != sala.MyId && lista.All(p => p.Id != a.Id)) lista.Add(new(a.Id, NomeNaTela(a.Id, a.Nick), a.Visual, false));
        return lista.GroupBy(p => p.Id).Select(g => g.First()).ToList();
    }

    /// <summary>
    /// <c>STREEMU_TEST_BARRA_AMIGOS=N</c> (só Debug ou teste): N amigos de mentira na lista da barra web, para ver e medir o trilho e o cartão sem uma sala de verdade. Dois terços online (um deles ao vivo), o resto offline;
    /// nomes de tamanhos variados. Não vai ao servidor nem à telemetria: só alimenta a lista da página.
    /// </summary>
    static IReadOnlyList<PessoaDaSala> AmigosDeTesteDaBarra(int quantos)
    {
        string[] nomes = ["Jota", "Lia", "Maju", "Nando", "Otto", "Pri", "Marina da Silva Souza", "Ana", "Bruno", "Cacá", "Dudu", "Eva", "Fê", "Gabi", "Hugo", "Iara", "Zeca"];
        var lista = new List<PessoaDaSala>();
        int online = Math.Max(1, quantos * 2 / 3);
        for (int i = 0; i < quantos; i++)
            lista.Add(new($"teste-{i}", nomes[i % nomes.Length] + (i >= nomes.Length ? $" {i}" : ""), new VisualPublico(null, null, null, i % 3 == 0 ? 7 : null), i < online, AoVivo: i == 1));
        return lista;
    }

    /// <summary>Só avisa a página quando o modo leve ou o som mudaram desde o último aviso.</summary>
    void AvisarLeveESomDaCascaWeb(CascaWeb casca)
    {
        bool leve = LeveDaCascaWeb, som = SomDaCascaWeb, ao = _sender.Running || _fakeLive, foco = FocoDaCascaWeb;
        if (_perfilWebLeve != leve || _perfilWebSom != som || _perfilWebAoVivo != ao || _perfilWebFoco != foco) { _perfilWebLeve = leve; _perfilWebSom = som; _perfilWebAoVivo = ao; _perfilWebFoco = foco; casca.EmitirPerfilMudou("leve", null, leve, som, ao, foco); }
    }

    /// <summary>A cada 2 s, com a aba Perfil à vista na casca OU com a barra lateral web de pé (F8b: a barra mostra quem entrou, saiu ou foi ao vivo mesmo fora da aba Perfil): se alguém entrou, saiu, foi ao vivo, trocou de insígnia, de cor ou de nível (ou o avatar chegou), avisa a página. Barato: uma comparação de texto.</summary>
    void TickPerfilWeb()
    {
        try
        {
            var casca = _cascaWeb is { EmPe: true } c && _cascaPaginaPronta && (_telaNaCasca == "fichario" || _telaNaCasca == "configuracoes" && _paginaNaCasca == "perfil") ? c : null; // a aba Perfil ou o fichário à vista
            var barra = BarraWebAtiva ? _barraWeb : null; // a barra lateral web (F8b)
            if (casca == null && barra == null) return;
            // quem entrou ou saiu, quem foi ao vivo, quem eu estou assistindo e o grupo mostrado na barra entram na assinatura: a lista da barra muda por qualquer um deles
            string sala = string.Join("|", PessoasDaSalaParaOPerfil().Select(p =>
                $"{p.Id}:{p.Apelido}:{p.Online}:{p.AoVivo}:{p.Assistindo}:{p.Visual?.Insignia}:{p.Visual?.Cor}:{p.Visual?.NivelDaMoldura}:{p.Visual?.NivelConta}:{p.Visual?.Estilo}:{_friendAvatars?.ImageOf(p.Id)?.GetHashCode()}")) + "#" + _filtroGrupo;
            if (sala != _perfilWebAssinatura) { _perfilWebAssinatura = sala; casca?.EmitirPerfilMudou("sala"); barra?.EmitirPerfilMudou("sala"); }
            var eu = VisualDaSalaOuDeTeste();
            string minha = $"{Nick}:{eu?.Insignia}:{eu?.Cor}:{eu?.NivelDaMoldura}:{eu?.NivelConta}:{eu?.Estilo}:{MyAvatarImage()?.GetHashCode()}";
            // catálogo novo ou arte nova (pacote chegou): a página relê o fichário e o perfil (nada pesado: só compara texto; o relógio de 2 s já existia)
            string catalogo = AssinaturaDoCatalogoDeInsignias();
            if (catalogo != _perfilWebCatalogo) { bool primeira = _perfilWebCatalogo == ""; _perfilWebCatalogo = catalogo; ArteParaAPagina.Invalidar(); /* a arte guardada era da fonte antiga */ if (!primeira) { casca?.EmitirPerfilMudou("eu"); barra?.EmitirPerfilMudou("eu"); casca?.EmitirPerfilMudou("sala"); barra?.EmitirPerfilMudou("sala"); /* a arte da insígnia dos amigos também vem dela */ if (_ficharioDeQuem is { } alheio) casca?.EmitirPerfilMudou("fichario", alheio); } }
            if (casca != null) AvisarLeveESomDaCascaWeb(casca); // o modo leve e o som só interessam ao fichário e à carta em ênfase (à vista); a conta é barata e o relógio de 2 s já existia: só avisa quando muda
            if (minha != _perfilWebEuAssinatura) { _perfilWebEuAssinatura = minha; casca?.EmitirPerfilMudou("eu"); barra?.EmitirPerfilMudou("eu"); }
        }
        catch { /* o perfil nunca vira janela de erro */ }
    }
}
