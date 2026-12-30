using System.Diagnostics;

namespace Streemu.Ui.Web;

internal enum SituacaoDaFalta { Aguardando, Confirmada, Desmentida }

/// <summary>
/// Antes de o app abrir sozinho o cartão que instala, a falta do WebView2 tem de se confirmar (spec 053, 4.10): uma segunda leitura, fora da thread da tela, pelo menos 3 s depois da primeira, feita
/// durante a espera da tela inicial, para o cartão sair na hora de sempre. Com um atualizador da Microsoft rodando, espera e confere de novo, até o teto. Só a thread da tela chama.
/// </summary>
internal sealed class ConfirmacaoDaFalta(Func<RuntimeDoPc> perguntar, Func<bool> atualizando, Func<TimeSpan> agora,
    Func<TimeSpan, Task>? esperar = null, Func<Func<Task<(RuntimeDoPc, bool)>>, Task<(RuntimeDoPc, bool)>>? foraDaTela = null, Action? aoConfirmar = null)
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(3), Reconferir = TimeSpan.FromSeconds(5), TetoDoAtualizador = TimeSpan.FromMinutes(2);

    Task<(RuntimeDoPc Runtime, bool Atualizando)>? _leitura;
    TimeSpan? _atualizadorDesde; // sobrevive ao Recomecar: um atualizador preso não esconde o cartão para sempre
    bool _confirmada, _desmentida;

    /// <summary>A tela deixou de servir (a live começou, a janela sumiu): a próxima vez lê de novo.</summary>
    public void Recomecar() => (_leitura, _confirmada, _desmentida) = (null, false, false);

    /// <summary>Chamado a cada tique em que o cartão seria aberto. Nunca bloqueia. <see cref="SituacaoDaFalta.Desmentida"/> sai uma vez só.</summary>
    /// <param name="primeiraEm">Quando a resposta guardada ("falta") foi lida.</param>
    public SituacaoDaFalta Avancar(TimeSpan primeiraEm)
    {
        if (_confirmada) return SituacaoDaFalta.Confirmada;
        if (_desmentida) return SituacaoDaFalta.Aguardando;
        _leitura ??= Ler(primeiraEm + Intervalo - agora());
        if (!_leitura.IsCompleted) return SituacaoDaFalta.Aguardando;
        var (runtime, emAtualizacao) = _leitura.IsCompletedSuccessfully ? _leitura.Result : (RuntimeDoPc.SemResposta, false);
        _leitura = null;
        if (runtime != RuntimeDoPc.Falta) { _desmentida = true; return SituacaoDaFalta.Desmentida; }
        if (!emAtualizacao) _atualizadorDesde = null;
        else if (agora() - (_atualizadorDesde ??= agora()) < TetoDoAtualizador) { _leitura = Ler(Reconferir); return SituacaoDaFalta.Aguardando; }
        _confirmada = true;
        aoConfirmar?.Invoke(); // o que se sabia do PC pode ter sido lido no meio de uma atualização: o diagnóstico do registro se relê
        return SituacaoDaFalta.Confirmada;
    }

    Task<(RuntimeDoPc, bool)> Ler(TimeSpan espera) => (foraDaTela ?? (f => Task.Run(f)))(async () =>
    {
        if (espera > TimeSpan.Zero) await (esperar ?? Task.Delay)(espera);
        var runtime = perguntar();
        return (runtime, runtime == RuntimeDoPc.Falta && atualizando());
    });

    /// <summary>
    /// Há um instalador ou atualizador do WebView2 ou do Edge rodando? Só os nomes dos processos: nada é aberto. O <c>setup.exe</c> do EdgeWebView fica de fora (o nome é genérico, e saber de quem é
    /// pediria abrir o processo). O <c>MicrosoftEdgeUpdate.exe</c> parado em segundo plano conta igual: por isso o teto.
    /// </summary>
    public static bool AtualizadorDaMicrosoft()
    {
        try
        {
            foreach (var nome in new[] { "MicrosoftEdgeUpdate", "MicrosoftEdgeWebview2Setup" })
            {
                var achados = Process.GetProcessesByName(nome);
                foreach (var processo in achados) processo.Dispose();
                if (achados.Length > 0) return true;
            }
            return false;
        }
        catch (Exception) { return false; }
    }
}
