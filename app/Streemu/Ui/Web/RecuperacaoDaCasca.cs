using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// Quando o app tenta abrir a casca de novo na MESMA sessão (spec 053, 4.5), sem janela e com relógio de fora: só para a criação que falhou ou passou do prazo (<c>criar_falhou</c> e
/// <c>criar_demorou</c>). Sem o runtime não adianta, e queda de processo tem a regra dela (<see cref="EstadoDaCasca"/>). Motivo de campo: num PC lento, reaberto por atualização, a criação
/// passou de 10 s e a pessoa ficou horas na interface antiga, com o PC já folgado.
/// <para>Até duas tentativas sozinhas, <see cref="Esperas"/> depois da última falha; o botão "Tentar de novo" não conta nesse teto. Quem diz se o momento serve (app parado, tela inicial) é a
/// <c>MainForm</c>: aqui a condição que não vale não gasta a tentativa.</para>
/// <para>Só a casca das telas: falha só da barra lateral não é tentada de novo (ela tem a de sempre no lugar e não muda o que a pessoa usa).</para>
/// </summary>
/// <param name="agora">O relógio (só cresce); os testes dão o seu.</param>
internal sealed class TentativasDaCasca(Func<TimeSpan> agora)
{
    public static readonly IReadOnlyList<TimeSpan> Esperas = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5)];

    /// <summary>Depois de largar uma tentativa (a live começou, a pessoa mudou de tela), quanto a próxima sozinha espera: a condição que oscila não pode criar navegador em sequência.</summary>
    public static readonly TimeSpan EsperaDepoisDeLargar = TimeSpan.FromSeconds(30);

    TimeSpan _falhouEm, _naoAntesDe;
    bool _pendente, _manual;
    int _automaticas;

    /// <summary>Quantas tentativas (sozinhas e pelo botão) já começaram nesta sessão; vai à telemetria quando uma delas dá certo.</summary>
    public int Tentativa { get; private set; }
    /// <summary>Há uma tentativa em curso.</summary>
    public bool EmCurso { get; private set; }

    public static bool SeTenta(MotivoDoFallbackWeb? motivo) => motivo is MotivoDoFallbackWeb.CriarFalhou or MotivoDoFallbackWeb.CriarDemorou;

    /// <summary>A casca das telas (ou uma tentativa) falhou: a próxima tentativa sozinha conta a partir de agora.</summary>
    public void Falhou(MotivoDoFallbackWeb? motivo)
    {
        EmCurso = false;
        _pendente = SeTenta(motivo);
        _falhouEm = agora();
    }

    /// <summary>Já passou o tempo de uma tentativa sozinha (falta só o momento servir).</summary>
    public bool Devida => _pendente && !EmCurso && _automaticas < Esperas.Count && agora() - _falhouEm >= Esperas[_automaticas] && agora() >= _naoAntesDe;

    public bool ComecarAutomatica()
    {
        if (!Devida) return false;
        _automaticas++;
        Comecar(manual: false);
        return true;
    }

    public bool ComecarManual()
    {
        if (!_pendente || EmCurso) return false;
        Comecar(manual: true);
        return true;
    }

    /// <summary>A tentativa em curso não deu, seja pelo que for (até queda do navegador dela): segue tentável, dentro do mesmo teto. O motivo da sessão não muda, e o botão não pode virar enfeite.</summary>
    public void FalhouATentativa()
    {
        EmCurso = false;
        _falhouEm = agora();
    }

    void Comecar(bool manual) { Tentativa++; EmCurso = true; _manual = manual; }

    /// <summary>O momento deixou de servir no meio (live, pedido de assistir, a pessoa mudou de tela): a tentativa é devolvida, não gasta. A próxima sozinha espera <see cref="EsperaDepoisDeLargar"/>; o botão não espera.</summary>
    public void Descartar()
    {
        if (!EmCurso) return;
        EmCurso = false;
        Tentativa--;
        if (!_manual) _automaticas--;
        _naoAntesDe = agora() + EsperaDepoisDeLargar;
    }

    public void Recuperou() { EmCurso = false; _pendente = false; }
}

/// <summary>Os textos do aviso de falha e da opção de Sistema quando a casca não abriu (spec 053, 4.5 e 5): o que houve e o que fazer.</summary>
internal static class AvisoDaCasca
{
    public const string Botao = ConviteInterfaceNova.TentarDeNovo, Fechar = "Fechar", Abrindo = "Abrindo...";
    public const string NotaFalhou = "Não abriu neste PC. Tente de novo.";
    public const string NotaPcDesistiu = "Falhou 3 vezes neste PC. Desligue para tentar de novo.";
    /// <summary>A casca caiu (não é tentada de novo por fora): a saída é reabrir o app. Sem botão ao lado, a nota não pode mandar tentar de novo.</summary>
    public static readonly string NotaCaiu = $"Caiu neste PC. Reabra o {UiBrand.Name}.";
    public static readonly string NaoAbriuDeNovo = $"Não abriu de novo. Reabra o {UiBrand.Name}; se repetir, avise o grupo.";

    /// <summary>A nota da opção em Sistema com a casca em falha.</summary>
    public static string Nota(MotivoDoFallbackWeb motivo) => motivo == MotivoDoFallbackWeb.ProcessoCaiu ? NotaCaiu : NotaFalhou;

    public static string Texto(MotivoDoFallbackWeb motivo, bool pcDesistiu)
    {
        if (pcDesistiu) return "A interface nova falhou 3 vezes e voltei para a antiga. Para tentar de novo, desligue Interface antiga em Configurações > Sistema.";
        return motivo switch
        {
            MotivoDoFallbackWeb.RuntimeAusente => "A interface nova não abriu e voltei para a antiga. Falta o WebView2: para instalar, clique em Instalar em Configurações > Sistema.",
            MotivoDoFallbackWeb.ProcessoCaiu => $"A interface nova caiu e voltei para a antiga. Reabra o {UiBrand.Name}; se repetir, avise o grupo.",
            _ => "A interface nova não abriu e voltei para a antiga. Clique em Tentar de novo.",
        };
    }
}
