using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// A superfície de vídeo do Cinema: um Panel nativo que é o MESMO nas duas vistas (a <see cref="FilmeTela"/> e a casca web). Dentro dele, o Panel onde o mpv do arquivo entra (<c>--wid</c>) e o hospedeiro
/// do player da transmissão (<see cref="StreamTela"/>). Trocar de vista muda o pai deste painel (<c>SetParent</c>), nunca o HWND: o mpv não aceita trocar de janela.
/// </summary>
public sealed class CinemaPalco : Panel
{
    public Panel Video { get; } = new() { Dock = DockStyle.Fill, BackColor = Theme.VideoMargin };
    public Panel Transmissao { get; } = new() { Dock = DockStyle.Fill, Visible = false, BackColor = Theme.VideoMargin };

    public CinemaPalco()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.VideoMargin;
        Controls.Add(Transmissao); // o primeiro fica por cima: o player da transmissão cobre o do arquivo quando está à vista
        Controls.Add(Video);
    }
}
