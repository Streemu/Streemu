using System.Text.Json.Nodes;
using Streemu.Ui;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>Um jeito de entrar, como a vista o mostra: <c>Codigo</c> é <c>principal</c>, <c>assistir</c> ou <c>tenho</c> (o botão dele).</summary>
public sealed record OpcaoDaEntrada(string Codigo, string Titulo, string Detalhe);

/// <summary>
/// O painel de entrada em texto (11.1): o que aparece e quais botões valem. Campo nulo = a vista mantém o que o botão já tinha (o mesmo que o WinForms fazia).
/// </summary>
/// <param name="Tipo"><c>criar</c>, <c>entrada</c>, <c>baixando</c> ou <c>encerrada</c>.</param>
/// <param name="Estado">O "estado" do anúncio (rolando, pausado, aguardo); nulo sem cabeçalho de sessão.</param>
public sealed record EntradaDoCinema(string Tipo, string Titulo, string Subtitulo, string? Estado, bool ComEstado, string CapaSemente, bool Poster, JsonObject? Anuncio,
    string Pergunta, string Rodape, IReadOnlyList<OpcaoDaEntrada> Opcoes)
{
    public string? RotuloPrincipal { get; init; }
    public bool? PrincipalPrimario { get; init; }
    public bool? PrincipalHabilitado { get; init; }
    public string? RotuloAssistir { get; init; }
    public bool? AssistirHabilitado { get; init; }
    public string? DicaAssistir { get; init; }
    public string? RotuloTenho { get; init; }
    public bool? TenhoHabilitado { get; init; }
}

/// <summary>
/// A entrada numa sessão (11.1; mockup "Cinema Formas de entrada", 2026-11-15): o que o painel mostra em cada caso. Sem anúncio, criar a
/// própria sessão; com o anúncio de um amigo, os três jeitos de entrar; baixando, o progresso e o "Parar"; sessão que sumiu, só o aviso.
/// </summary>
public sealed partial class CinemaMotor
{
    void AtualizarCard(Sessao? s, JsonObject? anuncio)
    {
        Entrada = null;
        if (s != null || !_selecao.Detail || _listaCinema) return;
        string? semRede = _lig.SemRede();
        if (_selecao.Missing && !Ocupado) { Entrada = Encerrada(anuncio); return; }
        if (_baixando != null) { Entrada = EntradaBaixando(anuncio); return; }
        if (!Ocupado) Livre = true;
        Entrada = anuncio == null ? EntradaCriar(semRede) : EntradaPara(anuncio, semRede);
    }

    static EntradaDoCinema Cabecalho(string tipo, JsonObject? anuncio, string titulo, string pergunta, string rodape, params OpcaoDaEntrada[] opcoes)
    {
        string dono = (string?)anuncio?["anfitriao"] ?? "um amigo";
        return new(tipo, titulo, $"Com {dono}", (string?)anuncio?["estado"], true, (string?)anuncio?["filme"] ?? titulo, true, anuncio, pergunta, rodape, opcoes);
    }

    EntradaDoCinema Encerrada(JsonObject? anuncio) =>
        Cabecalho("encerrada", anuncio, (string?)anuncio?["nome"] ?? "Sessão encerrada", "Esta sessão não está mais disponível", "Volte ao Cinema e escolha uma sessão atual.")
            with { PrincipalHabilitado = false, TenhoHabilitado = false, AssistirHabilitado = false };

    EntradaDoCinema EntradaBaixando(JsonObject? anuncio) =>
        Cabecalho("baixando", anuncio, (string?)anuncio?["nome"] ?? "Filme", "Baixando o filme", "O que já veio fica guardado: dá para fechar o app e continuar depois.",
            new OpcaoDaEntrada("principal", "Baixar e assistir", Linha)) with { RotuloPrincipal = "Parar o download", PrincipalPrimario = false, PrincipalHabilitado = true, TenhoHabilitado = false };

    EntradaDoCinema EntradaCriar(string? semRede) =>
        new("criar", "Assistir um filme com o grupo", "", null, false, "", false, null, "Escolha o filme",
            semRede ?? "O arquivo vai direto do seu PC para o dos amigos, sem servidor no meio.",
            [new("principal", "Um filme do seu PC", "O grupo fica sabendo e quem quiser entra: com o mesmo arquivo, ou baixando de você.")])
        { RotuloPrincipal = "Escolher arquivo", PrincipalPrimario = true, PrincipalHabilitado = semRede == null && Livre, TenhoHabilitado = Livre };

    EntradaDoCinema EntradaPara(JsonObject anuncio, string? semRede)
    {
        string dono = (string?)anuncio["anfitriao"] ?? "o amigo", filme = (string?)anuncio["filme"] ?? "";
        long tam = Download.TamanhoDe(filme);
        // download parado na última pasta: o botão já diz que continua (conferido a cada 2 s, é leitura de disco)
        ConsultarParcial(filme);
        bool continua = _parcial is long feito && tam > 0;
        string baixar = continua ? $"Continua de onde parou ({_parcial * 100 / tam}% de {Tamanho(tam)}) e entra após a conferência."
            : $"Baixe o arquivo original ({Tamanho(tam)}) e entre após a conferência.";
        bool comStream = anuncio["stream"]?.GetValue<bool>() == true;
        string semBaixar = comStream ? $"Pela transmissão de {dono}; a qualidade pode ser reduzida." : $"{dono} ainda não ligou \"Transmitir para quem não tem o arquivo\" na sessão.";
        return Cabecalho("entrada", anuncio, (string?)anuncio["nome"] ?? "Filme", "Como você quer assistir?", semRede ?? "",
            new("assistir", "Assistir sem baixar", semBaixar),
            new("principal", "Baixar e assistir", baixar),
            new("tenho", "Já tenho o arquivo", "Escolha seu arquivo para conferir se corresponde ao da sessão."))
            with
            {
                RotuloAssistir = "Assistir agora", AssistirHabilitado = comStream && semRede == null && !Participando,
                DicaAssistir = comStream ? "Vê agora pela conexão direta, sem baixar o arquivo. A imagem sai em qualidade menor que a do arquivo." : $"{dono} ainda não ligou \"Transmitir para quem não tem o arquivo\".",
                RotuloPrincipal = continua ? "Continuar e assistir" : "Baixar e assistir", PrincipalPrimario = false, PrincipalHabilitado = semRede == null && Livre,
                RotuloTenho = "Escolher arquivo", TenhoHabilitado = Livre,
            };
    }
}
