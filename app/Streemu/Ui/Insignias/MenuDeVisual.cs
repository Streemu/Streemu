using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// O cartão "Insígnia e cor" da página Perfil (spec 042, 4.3 e 8): título, a fileira de insígnias, a fileira de cores e uma nota de estado. Só monta e mostra o que
/// <see cref="EscolhaDeVisual"/> manda; quem fala com o servidor é o <c>MainForm.Visual.cs</c> (as escolhas saem pelos eventos). Começa escondido: sem conta não há o que escolher.
/// Uso: <c>var menu = new MenuDeVisual(); menu.EscolheuCor += id =&gt; ...; menu.Mostrar(estado);</c>
/// </summary>
public sealed class MenuDeVisual
{
    readonly SeletorDeVisual _insignias = new("Insígnia", cor: false), _cores = new("Cor do nome", cor: true);
    readonly Label _tituloInsignias = AjusteBlocos.Subtitulo("Insígnia"), _tituloCores = AjusteBlocos.Subtitulo("Cor do nome");
    readonly Label _nota = AjusteBlocos.EscondeSeVazio(AjusteBlocos.Nota("", alinhadaAoInterruptor: false));

    bool _erro;
    /// <summary>A nota de agora veio da leitura (carregando, falha ao carregar, sem rota) e some quando uma leitura der certo.</summary>
    bool _notaDeCarga;

    public CartaoDeAjuste Cartao { get; }

    /// <summary>A pessoa escolheu uma insígnia (nulo = "Nenhuma") ou uma cor (nulo = "Sem cor").</summary>
    public event Action<string?>? EscolheuInsignia, EscolheuCor;

    /// <summary>O cartão mudou de altura ou de linhas (apareceu uma fileira, sumiu outra): a página precisa medir de novo.</summary>
    public event Action? MudouDeTamanho;

    public MenuDeVisual()
    {
        Cartao = AjusteBlocos.Cartao(AjusteBlocos.Legenda("Insígnia e cor"), _tituloInsignias, _insignias, _tituloCores, _cores, _nota);
        Cartao.Visible = false;
        _insignias.Escolheu += id => EscolheuInsignia?.Invoke(id);
        _cores.Escolheu += id => EscolheuCor?.Invoke(id);
        // o tema repinta todo rótulo com a cor padrão (ver Theme.PaintOne): a nota volta sozinha à cor do estado, senão o erro perderia o vermelho ao trocar de tema
        _nota.ForeColorChanged += (_, _) => { var alvo = CorDaNota; if (_nota.ForeColor != alvo) _nota.ForeColor = alvo; };
        MostrarFileiras(false, false);
    }

    Color CorDaNota => _erro ? Theme.Error : Theme.TextMuted;

    void MostrarFileiras(bool insignias, bool cores)
    {
        _tituloInsignias.Visible = _insignias.Visible = insignias;
        _tituloCores.Visible = _cores.Visible = cores;
    }

    void Aparecer()
    {
        Cartao.Visible = true;
        MudouDeTamanho?.Invoke();
    }

    /// <summary>Sem conta: o cartão some (não deixa linha vazia na página).</summary>
    public void Esconder()
    {
        if (!Cartao.Visible) return;
        Cartao.Visible = false;
        MudouDeTamanho?.Invoke();
    }

    /// <summary>Lendo o que a conta tem: só a nota, sem seletores que piscam.</summary>
    public void Carregando()
    {
        MostrarFileiras(false, false);
        DizerNota("Carregando…", erro: false);
        _notaDeCarga = true;
        Aparecer();
    }

    /// <summary>
    /// Mostra o que a conta tem e o que está marcado. Conta sem nenhum item: só a nota que explica (sem link e sem preço). A fileira que a conta não tem some inteira.
    /// A nota que já estava (erro ou "Salvando…") fica, a não ser que o cartão esteja vazio.
    /// </summary>
    public void Mostrar(EstadoDoVisual estado)
    {
        var insignias = EscolhaDeVisual.OpcoesDeInsignia(estado);
        var cores = EscolhaDeVisual.OpcoesDeCor(estado);
        if (insignias.Count > 0) _insignias.Definir(insignias, EscolhaDeVisual.InsigniaMarcada(estado));
        if (cores.Count > 0) _cores.Definir(cores, EscolhaDeVisual.CorMarcada(estado));
        MostrarFileiras(insignias.Count > 0, cores.Count > 0);
        if (EscolhaDeVisual.SemNada(estado)) DizerNota(EscolhaDeVisual.NotaSemNada, erro: false);
        else if (_notaDeCarga || _nota.Text == EscolhaDeVisual.NotaSemNada) DizerNota(null, erro: false); // a nota da leitura (carregando, falha, sem rota) não sobrevive à leitura que deu certo
        _notaDeCarga = false;
        Aparecer();
    }

    /// <summary>Só move as marcas (a escolha foi desfeita ou confirmada); não dispara os eventos.</summary>
    public void Marcar(EstadoDoVisual estado)
    {
        _insignias.Marcar(EscolhaDeVisual.InsigniaMarcada(estado));
        _cores.Marcar(EscolhaDeVisual.CorMarcada(estado));
    }

    /// <summary>O servidor ainda não tem a escolha: o cartão fica, sem seletores, com a explicação (spec: o app sai antes do relay).</summary>
    public void SemRota()
    {
        MostrarFileiras(false, false);
        DizerNota("O servidor ainda não tem esta escolha. Tente de novo mais tarde.", erro: false);
        _notaDeCarga = true;
        Aparecer();
    }

    /// <summary>Sem as fileiras (não deu para ler o que a conta tem): o cartão mostra só o motivo e a próxima ação.</summary>
    public void FalhouAoCarregar(string texto)
    {
        MostrarFileiras(false, false);
        DizerNota(texto, erro: true);
        _notaDeCarga = true;
        Aparecer();
    }

    /// <summary>A nota de estado embaixo do cartão ("Salvando…", "Salvo…", o motivo de uma falha); nulo ou vazio some com a linha.</summary>
    public void DizerNota(string? texto, bool erro)
    {
        _erro = erro;
        _notaDeCarga = false; // quem chama depois de uma nota de leitura (ex.: "Salvando…") a substitui; os três estados de leitura religam o sinal logo após
        _nota.ForeColor = CorDaNota;
        _nota.Text = texto ?? "";
    }
}
