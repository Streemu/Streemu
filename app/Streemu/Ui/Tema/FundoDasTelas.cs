namespace Streemu.Util;

/// <summary>
/// O fundo que as telas da casca web desenham de verdade: o <c>--tela-fundo</c> (<c>web/src/telas.css</c> liga o <c>--surface</c> a ele), que é só da web e difere do <see cref="Theme.Surface"/> do WinForms. A FONTE do valor é
/// este arquivo: o <c>tests/WebTokens</c> o lê para o <c>--tela-fundo</c> do <c>tokens.css</c> (mude aqui e o teste falha até regenerar com <c>--gerar</c>), e o <c>MainForm.CascaWeb.cs</c> o usa para pintar o vão da troca de página
/// e para o fundo do navegador, para não aparecer um retângulo de outra cor. Fica fora do <c>ThemePalette</c> de propósito: o WinForms não usa, e uma propriedade lá viraria token <c>--*</c> sozinha no gerador.
/// Ex.: <c>FundoDasTelas.De(Theme.IsLight)</c>.
/// </summary>
public static class FundoDasTelas
{
    public static readonly Color Escuro = Color.FromArgb(0x33, 0x28, 0x3D);
    public static readonly Color Claro = Color.FromArgb(0xF9, 0xF4, 0xF6);

    public static Color De(bool claro) => claro ? Claro : Escuro;
}
