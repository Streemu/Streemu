using System.Diagnostics;
using System.Text.Json.Nodes;
using Streemu.Ui.Web;

namespace Streemu.Telemetria;

/// <summary>
/// O bloco <c>web</c> do <c>telemetria_custo</c> (docs/TELEMETRIA.md): qual interface está em uso e o que os processos do WebView2 deste app gastam.
/// A thread da tela só anota (ids de processo que o próprio WebView2 avisa que mudaram, navegador que subiu ou saiu); memória e CPU são lidas pela
/// thread da telemetria com <see cref="Process"/>, a cada 5 min. Nada de WMI, nada no laço de 1 s, e nada aqui cria um navegador para medir.
/// </summary>
internal static class WebCusto
{
    static volatile int[] _ids = [];
    static int _casca, _barra;
    static int _aberturaMs = -1;
    static readonly object _trava = new();
    static Dictionary<(int, DateTime), TimeSpan> _cpuAntes = [];

    /// <summary>Os processos do ambiente do WebView2 agora (avisado pela thread da tela).</summary>
    public static void Processos(int[] ids) => _ids = ids;

    /// <summary>A casca das telas ou a barra web passou a estar de pé (ou saiu). Só a casca diz se a interface em uso é a web: com ela caída a barra pode seguir de pé sobre as telas WinForms.</summary>
    public static void Entrou(bool barra) => Interlocked.Increment(ref barra ? ref _barra : ref _casca);
    public static void Saiu(bool barra) => Interlocked.Decrement(ref barra ? ref _barra : ref _casca);

    /// <summary>Do começo da criação da casca até o primeiro <c>app.iniciar</c> atendido. Só a primeira abertura da sessão fica.</summary>
    public static void Abriu(double ms) => Interlocked.CompareExchange(ref _aberturaMs, (int)Math.Round(ms), -1);

    public static JsonObject Bloco()
    {
        var o = new JsonObject();
        try
        {
            bool casca = Volatile.Read(ref _casca) > 0;
            o["interface"] = casca ? "web" : "winforms";
            o["casca"] = casca;
            o["barra"] = Volatile.Read(ref _barra) > 0;
            o["ligada"] = ChaveInterfaceWeb.LigadaNaChave;
            o["desistiu"] = FalhasDaCasca.PcDesistiu;
            if (!casca) o["motivo_antiga"] = InterfaceNovaEventos.MotivoDaAntiga(Environment.GetEnvironmentVariable("STREEMU_UI"), FalhasDaCasca.PcDesistiu, CascaWeb.Sessao.Fallback,
                ChaveInterfaceWeb.LigadaNaChave, AmbienteWeb.SemRuntimeConhecido, ChaveInterfaceWeb.InterfaceNova, ChaveInterfaceWeb.ServidorRespondeu);
            int abertura = Volatile.Read(ref _aberturaMs);
            if (abertura >= 0) o["abertura_ms"] = abertura;
            o["erros_pagina"] = ErroWeb.LerPagina();
            o["erros_ponte"] = ErroWeb.LerPonte();
            o["quedas_processo"] = ErroWeb.LerQuedas();
            Medir(o);
        }
        catch { }
        return o;
    }

    static void Medir(JsonObject o)
    {
        lock (_trava)
        {
            int processos = 0;
            long memoria = 0;
            var cpu = TimeSpan.Zero;
            var agora = new Dictionary<(int, DateTime), TimeSpan>();
            foreach (int id in _ids)
            {
                try
                {
                    using var p = Process.GetProcessById(id);
                    if (!p.ProcessName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) continue; // o id de um processo que saiu pode ter sido reusado
                    var chave = (id, p.StartTime);
                    var total = p.TotalProcessorTime;
                    memoria += p.WorkingSet64;
                    cpu += total - _cpuAntes.GetValueOrDefault(chave);
                    agora[chave] = total;
                    processos++;
                }
                catch { /* o processo saiu entre o aviso e a leitura */ }
            }
            _cpuAntes = agora;
            if (processos == 0) return;
            o["processos"] = processos;
            o["ws_mb"] = (int)(memoria / 1048576);
            o["cpu_ms"] = Math.Round(cpu.TotalMilliseconds);
        }
    }

    /// <summary>Só testes: sessão nova.</summary>
    internal static void ReiniciarParaTeste()
    {
        _ids = [];
        Interlocked.Exchange(ref _casca, 0);
        Interlocked.Exchange(ref _barra, 0);
        Interlocked.Exchange(ref _aberturaMs, -1);
        lock (_trava) _cpuAntes = [];
    }
}
