using Streemu.Ui.Insignias.Pacotes;

namespace Streemu;

public partial class MainForm
{
    /// <summary>
    /// A cada segundo (<c>GroupTick</c>): dá o compasso do baixador de pacotes de insígnias (spec 043, passo 2; só com a chave por conta da 0.7.0 ou <c>STREEMU_TEST_FICHARIO=1</c>). O "ocupado" é calculado aqui, na thread da interface,
    /// porque a thread de fundo do baixador não pode tocar em controle: live, Cinema, transmissão ou assistindo pausam o download (exceto o da insígnia nova, que baixa devagar).
    /// </summary>
    void TiqueDosPacotesDeInsignias() => PacotesDeInsignias.Tique(Busy || NoCinema, _conta is { } c ? c.ObterPosseDePacotesAsync : null);
}
