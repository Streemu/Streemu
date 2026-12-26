using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>
/// O evento <c>palco_web</c> (docs/TELEMETRIA.md): um por sessão do palco na casca, quando ele esvazia. Só contagens e tempos, sem nome, id de conta, endereço nem título;
/// sai pela mesma sessão dos outros eventos (diagnóstico desligado e modo anônimo valem igual).
/// </summary>
internal sealed class ContagemDoPalco
{
    public int LivesMax, Hospedadas, JanelaPropria, PrimeiraImagemMs, LayoutRecusado, LayoutAtrasado, TrocasDePreset, TelaCheia, JanelaPequena, Consertos;
    public bool CascaCaiu;
    string? _preset;

    public void Preset(string preset)
    {
        if (_preset != null && _preset != preset) TrocasDePreset++;
        _preset = preset;
    }

    /// <summary>A primeira imagem de uma live: dentro da peça ou em janela própria, e quanto demorou (fica o pior caso).</summary>
    public void Imagem(bool hospedada, TimeSpan espera)
    {
        if (hospedada) Hospedadas++; else JanelaPropria++;
        PrimeiraImagemMs = Math.Max(PrimeiraImagemMs, (int)Math.Min(espera.TotalMilliseconds, int.MaxValue));
    }

    /// <summary>Grava e zera. Palco que não teve live não grava nada.</summary>
    public void Enviar(Action<string, JsonObject>? destino)
    {
        if (LivesMax == 0) return;
        destino?.Invoke("palco_web", new JsonObject
        {
            ["lives_max"] = LivesMax, ["hospedadas"] = Hospedadas, ["janela_propria"] = JanelaPropria, ["primeira_imagem_ms"] = PrimeiraImagemMs,
            ["layout_recusado"] = LayoutRecusado, ["layout_atrasado"] = LayoutAtrasado, ["preset"] = _preset, ["trocas_de_preset"] = TrocasDePreset, ["tela_cheia"] = TelaCheia,
            ["janela_pequena"] = JanelaPequena, ["consertos"] = Consertos, ["casca_caiu"] = CascaCaiu,
        });
        LivesMax = Hospedadas = JanelaPropria = PrimeiraImagemMs = LayoutRecusado = LayoutAtrasado = TrocasDePreset = TelaCheia = JanelaPequena = Consertos = 0;
        CascaCaiu = false;
        _preset = null;
    }
}
