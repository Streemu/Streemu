using System.Reflection;
using System.Text.Json.Nodes;
using Streemu;
using Streemu.Net;
using Streemu.Ui.Web;

/// <summary>
/// Uma conta de mentira para a barra web do <c>--encaixe-barra-check</c>: sem ela o rodapé da barra não tem o avatar, a insígnia nem o XP da própria pessoa (nada de conta no teste), e o cartão do "eu" (o do campo de
/// 2026-12-16: clicar na própria insígnia ou foto deixava a barra cortada) nunca era exercitado. Entra antes de a barra subir, no lugar do Perfil da janela.
/// </summary>
static class BarraEuDeMentira
{
    sealed class Conta : IContaDoPerfil
    {
        public bool TemConta => true;
        public string? ContaId => "c-aaaaaaaaaaaa";
        readonly ResultadoVisual _visual = new(FalhaDoVisual.Nenhuma, Itens: ["mumu-convencida", "mumu-shiny"], Insignia: "mumu-convencida", Insignias07: true,
            Niveis: new Dictionary<string, int> { ["mumu-convencida"] = 7, ["mumu-shiny"] = 12 }, NivelConta: 7, FracaoConta: 0.42, Molduras: new Dictionary<string, int> { ["mumu-shiny"] = 8 },
            Atelie: new AtelieDaConta(95, [], [], new Dictionary<string, CartaNoAtelie>(), null)); // com o Ateliê: o cartão mostra o "Editar perfil"
        public Task<ResultadoVisual> ObterVisualAsync() => Task.FromResult(_visual);
        public Task<ResultadoVisual> EscolherVisualAsync(JsonObject corpo, int? moldura, string? molduraDe) => Task.FromResult(_visual);
        public Task<ResultadoFichario> ObterFicharioAsync(string contaId) => Task.FromResult(new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-convencida", "mumu-shiny"], EmUso: "mumu-convencida",
            Niveis: new Dictionary<string, int> { ["mumu-convencida"] = 7, ["mumu-shiny"] = 12 }, NivelConta: 7));
        public Task<ResultadoVisual> DefinirDestaqueAsync(IReadOnlyList<string> ids) => Task.FromResult(_visual);
        public Task<ResultadoVisual> DefinirFicharioVisualAsync(VisualDoFichario? visual) => Task.FromResult(_visual);
        public Task<ResultadoVisual> MarcarVistasAsync(IReadOnlyList<string> ids) => Task.FromResult(_visual);
    }

    /// <summary>Põe o Perfil de mentira na janela (antes do <c>Shown</c>): os amigos continuam os de <c>STREEMU_TEST_BARRA_AMIGOS</c>.</summary>
    public static void Instalar(MainForm form)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var tipo = typeof(MainForm);
        var sala = (Func<IReadOnlyList<PessoaDaSala>>)Delegate.CreateDelegate(typeof(Func<IReadOnlyList<PessoaDaSala>>), form, tipo.GetMethod("PessoasDaSalaParaOPerfil", Any)!);
        var visual = (Func<VisualPublico?>)Delegate.CreateDelegate(typeof(Func<VisualPublico?>), form, tipo.GetMethod("VisualDaSalaOuDeTeste", Any)!);
        var conta = new Conta();
        var perfil = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, sala, () => "Mimi", _ => null, visual, () => true, (quem, id) => (tipo.GetField("_barraWeb", Any)!.GetValue(form) as CascaWeb)?.EmitirPerfilMudou(quem, id), () => DateTime.UtcNow, () => form.IsDisposed, XpDeTeste: () => "7,80"));
        tipo.GetField("_perfilDaCasca", Any)!.SetValue(form, perfil);
    }
}
