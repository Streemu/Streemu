using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// A tela de entrada (sem conta) como a <see cref="Ui.EntradaView"/> e a rota <c>entrada</c> da casca a mostram: o passo, a dica ou o erro e se o navegador não abriu.
/// Nunca guarda o código: ele chega na ação, vai ao servidor e some.
/// </summary>
internal sealed class ModeloDaEntrada
{
    public const string DicaNavegador = "O navegador abriu: entre ou crie a conta por lá e digite aqui o código de 6 dígitos.";
    public const string ErroDoTamanho = "O código tem 6 dígitos. Confira o que a página mostrou e digite de novo.";
    public const string ErroSemPedido = "Primeiro pegue o código: apague o campo e toque em Entrar no Streemu para abrir o navegador.";
    public const string NaoComecou = "Não consegui começar a entrada. Tente de novo.";
    public const string NavegadorNaoAbriu = "Não consegui abrir o navegador. Copie o endereço abaixo e cole no navegador.";
    public const string CodigoRecusado = "O servidor não aceitou o código. Tente de novo.";

    /// <summary>1 = esperando a pessoa começar; 2 = navegador pedido, esperando o código.</summary>
    public int Passo { get; private set; } = 1;
    public bool Ocupado { get; set; }
    public string Dica { get; private set; } = "";
    public bool DicaEhErro { get; private set; }
    /// <summary>Só quando o navegador não abriu. Nunca vai à página (leva o número do pedido): a página pede para o app copiar.</summary>
    public string? Endereco { get; private set; }

    /// <summary>O motivo diz que o pedido de login acabou (venceu, já foi usado ou estourou as tentativas): o código digitado não serve mais, só um pedido novo.</summary>
    public static bool PedidoAcabou(string? erro) => erro is "pedido_vencido" or "pedido_usado" or "muitas_tentativas";

    public void IrParaPasso(int n)
    {
        Passo = n == 2 ? 2 : 1;
        if (Passo == 1) { Endereco = null; Dica = ""; DicaEhErro = false; }
        else if (Endereco == null) { Dica = DicaNavegador; DicaEhErro = false; } // sem navegador, o motivo do erro continua à vista
    }

    public void MostrarErro(string texto) { Dica = texto; DicaEhErro = true; }
    public void MostrarEndereco(string url) => Endereco = url;
    /// <summary>Um pedido novo de entrada: o endereço que sobrou do anterior não vale mais.</summary>
    public void EsquecerEndereco() => Endereco = null;

    /// <summary>As regras do botão: só os dígitos (colar aceita "405 618"). Nulo = não envia, e o motivo fica na dica.</summary>
    public string? Conferir(string texto)
    {
        string digitos = new(texto.Where(char.IsAsciiDigit).ToArray());
        if (digitos.Length != 6) { MostrarErro(ErroDoTamanho); return null; }
        if (Passo != 2) { MostrarErro(ErroSemPedido); return null; }
        Dica = ""; DicaEhErro = false;
        return digitos;
    }

    public JsonObject ParaJson() => new()
    {
        ["passo"] = Passo,
        ["ocupado"] = Ocupado,
        ["dica"] = Dica.Length == 0 ? null : new JsonObject { ["texto"] = Dica, ["erro"] = DicaEhErro },
        ["temEndereco"] = Endereco != null,
    };
}

/// <summary>O que a espera de uma ação da conta (vincular, sair de todos, excluir) está mostrando, na <see cref="Ui.ContaAcoesView"/> e na página.</summary>
internal sealed class ModeloDaContaNaTela
{
    public const string NavegadorNaoAbriu = "Não consegui abrir o navegador. Copie o endereço e cole nele.";

    public string? Espera { get; private set; }
    public string? Aviso { get; private set; }
    public bool AvisoEhErro { get; private set; }
    /// <summary>Só quando o navegador não abriu; vai à área de transferência pelo app, nunca à página.</summary>
    public string? Endereco { get; private set; }

    string? _conta;
    /// <summary>Sobe quando a conta entra, sai ou é trocada. A página solta o rascunho do nome sem precisar saber qual é a conta.</summary>
    public int Geracao { get; private set; }

    /// <summary>De quem é o que a tela mostra (nulo = sem conta). Mudou: o aviso e o endereço (que leva o número do pedido) eram da outra conta e saem. Devolve se mudou.</summary>
    public bool DaConta(string? id)
    {
        if (id == _conta) return false;
        _conta = id;
        Geracao++;
        Aviso = null; AvisoEhErro = false; Endereco = null;
        return true;
    }

    public void Esperando(string texto) { Espera = texto; Aviso = null; AvisoEhErro = false; Endereco = null; }

    public void Livre(string? aviso = null, bool erro = false, string? endereco = null)
    {
        Espera = null; Aviso = aviso; AvisoEhErro = aviso != null && erro; Endereco = endereco;
    }
}

internal sealed record DadosDaMinhaConta(
    bool TemConta, string Nome, string? Avatar, bool TemAvatarEscolhido, bool UsarDiscord, bool ParticiparDiscord, string? Metodo, bool GoogleVinculado,
    string? FotoSituacao = null, bool FotoPodeTentar = false);

/// <param name="Entrar">Mostra a tela de entrada (pode ser adiado para depois da resposta).</param>
/// <param name="EscolherAvatar">Abre o diálogo do Windows. <c>Recusa</c> = a imagem não serve (a frase diz o motivo); <c>Aviso</c> = serviu, com ressalva.</param>
internal sealed record FonteDaMinhaConta(
    Func<DadosDaMinhaConta> Dados,
    ModeloDaContaNaTela Tela,
    Func<string, Task<(bool Ok, string Texto)>> MudarNome,
    Func<Task<(string? Recusa, string? Aviso)>> EscolherAvatar,
    Action RemoverAvatar,
    Action TentarFoto,
    Action<bool> UsarDiscord,
    Action<bool> ParticiparDiscord,
    Action Entrar,
    Func<DialogoWeb, Task<string?>> Perguntar,
    Func<Task> SairDestePc,
    Action<AcaoConta> Rodar,
    Action Cancelar,
    Func<bool> CopiarEndereco);

/// <summary>Os módulos da rota <c>entrada</c> e do Perfil (<c>minhaconta</c>): lista fechada de ações, com a regra conferida aqui (CONTRATO-INTERFACE).</summary>
internal static class ContaDaPonte
{
    public const string NomeDoModulo = "minhaconta";

    static RecusaDaPonte Recusa(string frase) => new(Ponte.Motivo.ValorInvalido, frase);

    public static ModuloDaPonte Entrada(ModeloDaEntrada modelo, Func<Task> entrar, Func<string, Task> concluir, Action privacidade, Func<bool> copiarEndereco, Action mudou) =>
        new ModuloDaPonte(RotasDaCasca.Entrada, modelo.ParaJson)
            .AcaoAsync("entrar", async (_, _) =>
            {
                if (!modelo.Ocupado) await entrar();
                return null;
            })
            .AcaoAsync("codigo", async (d, _) =>
            {
                string texto = d.Texto("codigo", 24); // o teto é o do campo nativo: colar com espaços passa
                if (modelo.Ocupado) throw Recusa("Ainda estou conferindo. Espere um instante e tente de novo.");
                if (modelo.Conferir(texto) is { } digitos) await concluir(digitos);
                else mudou();
                return null;
            })
            .Acao("privacidade", _ => { privacidade(); return null; })
            .Acao("copiarEndereco", _ =>
            {
                if (modelo.Endereco == null) throw Recusa("Não há endereço para copiar. Toque em Entrar no Streemu de novo.");
                if (!copiarEndereco()) throw Recusa("Não consegui copiar o endereço. Tente de novo.");
                return null;
            });

    /// <summary>A frase de "você está com a conta..." (a mesma da <see cref="Ui.ContaAcoesView"/>).</summary>
    static string Situacao(DadosDaMinhaConta d) => Ui.ContaAcoesView.TextoDaSituacao(d.TemConta, d.Metodo, d.GoogleVinculado);

    public static JsonObject Estado(DadosDaMinhaConta d, ModeloDaContaNaTela tela) => new()
    {
        ["temConta"] = d.TemConta,
        ["geracao"] = tela.Geracao,
        ["nome"] = d.Nome,
        ["nomeMaximo"] = ApelidosLocais.Limite,
        ["avatar"] = d.Avatar,
        ["temAvatar"] = d.TemAvatarEscolhido,
        ["foto"] = d.FotoSituacao == null ? null : new JsonObject { ["texto"] = d.FotoSituacao, ["tentar"] = d.FotoPodeTentar },
        ["usarDiscord"] = d.UsarDiscord,
        ["participarDiscord"] = d.ParticiparDiscord,
        ["situacao"] = Situacao(d),
        ["podeVincular"] = Ui.ContaAcoesView.PodeVincular(d.TemConta, d.Metodo, d.GoogleVinculado),
        ["espera"] = tela.Espera,
        ["aviso"] = tela.Aviso == null ? null : new JsonObject { ["texto"] = tela.Aviso, ["erro"] = tela.AvisoEhErro },
        ["temEndereco"] = tela.Endereco != null,
        ["textos"] = new JsonObject
        {
            ["sairDestePc"] = Ui.ContaAcoesView.TextoSairDestePc + " " + Ui.ContaAcoesView.TextoTrocaDeSenha,
            ["vincular"] = Ui.ContaAcoesView.TextoVincular,
            ["sairDeTodos"] = Ui.ContaAcoesView.TextoSairDeTodos,
            ["excluir"] = Ui.ContaAcoesView.TextoExcluirResumo,
        },
    };

    /// <summary>A caixinha da primeira vez (spec 027, seção 6.1). Sem rótulo no campo: no diálogo de reserva o texto é o rótulo. É do app, não de uma tela: a troca de tela do login não a cancela.</summary>
    public static DialogoWeb PerguntaDoNome(string sugestao) => new("Escolha seu nome", "Como seus amigos devem ver você?\nÉ o nome da sua conta, igual em todos os aparelhos.",
        [new("salvar", "Salvar", TipoDeBotao.Primario), new("depois", "Agora não")], Campo: new(ApelidosLocais.Limite, sugestao)) { Global = true };

    /// <summary>A resposta de "Escolha seu nome" só vale para a conta que foi perguntada: nulo (desistiu), sem conta ou outra conta = descarta.</summary>
    public static bool RespostaDoNomeVale(string? resposta, string? contaDaPergunta, string? contaAgora) => resposta != null && contaAgora != null && contaAgora == contaDaPergunta;

    public const string NomeEmBranco = "O nome ficou em branco. Para escolher depois, vá em Configurações > Perfil.";

    public static DialogoWeb PerguntaSairDestePc =>new("Sair deste PC", "Sair da conta neste PC? Você precisará entrar de novo para transmitir e assistir.",
        [new("sim", "Sair", TipoDeBotao.Primario), new("nao", "Cancelar")]);

    public static DialogoWeb PerguntaSairDeTodos => new("Sair de todos os dispositivos", Ui.ContaAcoesView.ConfirmaSairDeTodos,
        [new("sim", "Sair de todos", TipoDeBotao.Perigo), new("nao", "Cancelar")]);

    public static DialogoWeb PerguntaExcluir => new("Excluir minha conta", Ui.ContaAcoesView.ConfirmaExcluir,
        [new("sim", "Excluir minha conta", TipoDeBotao.Perigo), new("nao", "Cancelar")]);

    public static ModuloDaPonte MinhaConta(FonteDaMinhaConta f)
    {
        void ExigeConta() { if (!f.Dados().TemConta) throw Recusa("Entre na sua conta para fazer isso."); }
        void ExigeLivre() { if (f.Tela.Espera != null) throw Recusa("Termine ou cancele o que está aberto no navegador antes."); }
        bool salvando = false;

        async Task<bool> Confirmou(DialogoWeb pergunta)
        {
            ExigeConta(); ExigeLivre();
            if (await f.Perguntar(pergunta) != "sim") return false;
            ExigeConta(); ExigeLivre(); // a pessoa pode ter demorado: a conta caiu ou outra ação começou
            return true;
        }

        return new ModuloDaPonte(NomeDoModulo, () => Estado(f.Dados(), f.Tela))
            .AcaoAsync("salvarNome", async (d, _) =>
            {
                string nome = (d.TextoOpcional("nome", 200) ?? "").Trim();
                if (!f.Dados().TemConta) throw Recusa("Entre na sua conta para mudar o nome.");
                if (nome.Length == 0) throw Recusa("Escreva um nome com pelo menos uma letra.");
                if (nome.Length > ApelidosLocais.Limite) throw Recusa($"O nome tem no máximo {ApelidosLocais.Limite} letras. Encurte e salve de novo.");
                if (salvando) throw Recusa("Ainda estou salvando o nome. Espere um instante.");
                if (nome == f.Dados().Nome) return new JsonObject { ["ok"] = true, ["texto"] = "" };
                salvando = true;
                try
                {
                    var (ok, texto) = await f.MudarNome(nome);
                    return new JsonObject { ["ok"] = ok, ["texto"] = texto };
                }
                finally { salvando = false; }
            })
            .AcaoAsync("escolherAvatar", async (_, _) =>
            {
                var (recusa, aviso) = await f.EscolherAvatar();
                if (recusa != null) throw Recusa(recusa);
                return aviso == null ? null : new JsonObject { ["aviso"] = aviso };
            }, TimeSpan.FromMinutes(25)) // o diálogo de arquivo do Windows não é uma pergunta da casca: a procura conta no prazo
            .Acao("removerAvatar", _ =>
            {
                if (!f.Dados().TemAvatarEscolhido) throw Recusa("Não há imagem escolhida para remover.");
                f.RemoverAvatar();
                return null;
            })
            .Acao("tentarFoto", _ =>
            {
                if (!f.Dados().FotoPodeTentar) throw Recusa("Não há envio de foto para tentar de novo.");
                f.TentarFoto();
                return null;
            })
            .Acao("usarDiscord", d => { f.UsarDiscord(d.Booleano("ligado")); return null; })
            .Acao("participarDiscord", d => { f.ParticiparDiscord(d.Booleano("ligado")); return null; })
            .AcaoAsync("entrar", (_, _) =>
            {
                if (f.Dados().TemConta) throw Recusa("Você já está na sua conta.");
                f.Entrar();
                return Task.FromResult<JsonObject?>(null);
            })
            .AcaoAsync("sairDestePc", async (_, _) =>
            {
                if (await Confirmou(PerguntaSairDestePc)) await f.SairDestePc();
                return null;
            })
            .Acao("vincular", _ =>
            {
                ExigeConta(); ExigeLivre();
                var d = f.Dados();
                if (!Ui.ContaAcoesView.PodeVincular(d.TemConta, d.Metodo, d.GoogleVinculado)) throw Recusa("Só quem entra por e-mail e senha, sem Google ligado, pode vincular.");
                f.Rodar(AcaoConta.Vincular);
                return null;
            })
            .AcaoAsync("sairDeTodos", async (_, _) =>
            {
                if (await Confirmou(PerguntaSairDeTodos)) f.Rodar(AcaoConta.SairDeTodos);
                return null;
            })
            .AcaoAsync("excluir", async (_, _) =>
            {
                if (await Confirmou(PerguntaExcluir)) f.Rodar(AcaoConta.Excluir);
                return null;
            })
            .Acao("cancelar", _ => { f.Cancelar(); return null; })
            .Acao("copiarEndereco", _ =>
            {
                if (f.Tela.Endereco == null) throw Recusa("Não há endereço para copiar. Peça a ação de novo.");
                if (!f.CopiarEndereco()) throw Recusa("Não consegui copiar o endereço. Tente de novo.");
                return null;
            });
    }
}
