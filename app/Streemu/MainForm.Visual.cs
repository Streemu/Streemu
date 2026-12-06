using Streemu.Net;
using Streemu.Ui.Insignias;

namespace Streemu;

/// <summary>
/// A ligação do cartão "Insígnia e cor" do Perfil (spec 042, 4.3) com a janela. A lógica (ler, salvar em fila, a escolha otimista e a nota de estado) está em
/// <see cref="VisualDoPerfil"/>; aqui ficam só o que ele precisa da janela e os nomes que os outros partials já chamam.
/// </summary>
public sealed partial class MainForm
{
    VisualDoPerfil? _visualDoPerfil;

    /// <summary>Nasce no primeiro uso (o RefreshSide pode vir antes da página de ajustes); o cartão em si só nasce no <see cref="CriarMenuDeVisual"/>.</summary>
    VisualDoPerfil Visual => _visualDoPerfil ??= new VisualDoPerfil(new(
        Conta: () => _conta,
        Sala: () => _room,
        PerfilAberto: () => _settingsView && _settingsPage?.SelectedCategory == "Perfil",
        RelayoutDosAjustes: () => _settingsPage?.RelayoutPage(),
        Vitrine: () => _vitrineInsignias,
        VisualDaSalaOuDeTeste: VisualDaSalaOuDeTeste,
        AtualizarPrevia: () => _previaDoNome?.Atualizar(),
        AtualizarFichario: AtualizarFichario,
        AtualizarBarra: () =>
        {
            if (_vitrineInsignias) _side.SetProfile(string.IsNullOrWhiteSpace(_nick.Text) ? Nick : _nick.Text, null, VisualProprio()); // o RefreshSide não roda na vitrine
            else RefreshSide();
        },
        AplicarNovas: AplicarNovas,
        AbrirRevelacao: AbrirRevelacao,
        Ui: Ui,
        Encerrado: () => IsDisposed,
        ReleituraDasCartas: ReleituraDasCartas));

    MenuDeVisual CriarMenuDeVisual() => Visual.CriarMenu();
    bool VisualEscolhidoNoPerfil(out VisualPublico? visual) => Visual.EscolhidoNoPerfil(out visual);
    void ConferirMenuDeVisual() => Visual.ConferirMenu();
    void ConferirInsignias07() => Visual.ConferirInsignias07();
    Task LerInsignias07Async() => Visual.LerInsignias07Async();
    void EscolherNoMenu(Func<EstadoDoVisual, EstadoDoVisual> muda) => Visual.EscolherNoMenu(muda);
    void PrepararVitrineDoMenuDeVisual(bool semInsigniaEmUso = false) => Visual.PrepararVitrine(semInsigniaEmUso);
}
