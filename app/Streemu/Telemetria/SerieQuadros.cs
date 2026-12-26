using System.Text;

namespace Streemu.Telemetria;

/// <summary>
/// Grava, por segundo de transmissão, quantos quadros novos a captura entregou e quantos o encoder soltou, com a hora,
/// em <c>quadros-N.csv</c> (um por live, <see cref="SessaoLocal.ArquivoQuadros"/>) na pasta da sessão. Motivo (telemetria de 10/11, live de um PC do grupo no Hookshot):
/// o relatório só tinha mín/mediana/máx da live inteira, e os avisos do vigia só aparecem depois de vários segundos
/// ruins; não dava para dizer quando a captura começou a cair nem se bateu com alguém entrando ou com um Alt+Tab.
/// Não vira evento: um por segundo lotaria o índice do servidor e a linha do tempo do LEIA-ME.
/// Junta 10 s na memória e grava de uma vez (a medida chega na thread da captura e não pode esperar disco).
/// </summary>
public sealed class SerieQuadros
{
    const int Bloco = 10;

    readonly SessaoLocal _sessao;
    readonly object _gate = new();
    readonly StringBuilder _pendente = new();
    int _linhas;
    /// <summary>O arquivo (da live) em que o texto pendente vai cair, e se ele já tem o cabeçalho. Muda quando abre a live seguinte.</summary>
    string _arquivo = "";
    bool _cabecalho;
    /// <summary>A coluna nova vai sempre no fim. Num arquivo que já existia com o cabeçalho antigo (app atualizado e reaberto na mesma pasta) ela não entra: linha e cabeçalho têm que bater.</summary>
    bool _comRepetidos;
    const string ColunaRepetidos = "quadros_repetidos_s";

    public SerieQuadros(SessaoLocal sessao) => _sessao = sessao;

    /// <summary>Lê só a primeira linha (cifrada ou em claro), uma vez por arquivo. Não deu para ler: sem a coluna, como no arquivo antigo.</summary>
    static bool CabecalhoTemRepetidos(string caminho)
    {
        try
        {
            using var f = new StreamReader(new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return f.ReadLine() is { } l && CofreLocal.TextoDaLinha(l).EndsWith(ColunaRepetidos, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <param name="espectadores">Quantos envios a live tem agora (para cruzar a queda com alguém entrando).</param>
    /// <param name="captura">Método da captura agora (ex.: ddagrab, gfxcapture-janela): o vigia troca no meio da live.</param>
    /// <param name="medida">
    /// De onde veio o segundo: "sensor" (o contador de quadros novos falou), "mudo" (o contador está aberto mas passou mais de 1,5 s calado: vale 0
    /// quadros novos), "sem_medida" (o contador fechou e está sendo reaberto, ou a leitura das linhas atrasou com o vídeo ainda saindo: quadros novos vazio) ou "pausa" (o jogo saiu da frente). Antes só havia linha quando o contador falava: numa live de 12/11
    /// às 12:19 ele ficou mudo 2 min 20 s e o quadros.csv simplesmente acabou, sem dizer que a imagem estava parada.
    /// </param>
    /// <param name="gpu">Uso da placa (3D total, 3D do jogo, codificador), em %; nulo = sem leitura.</param>
    /// <param name="repetidos">Dos quadros que saíram, quantos o ffmpeg repetiu (<c>dup=</c>): quase todos repetidos com a captura em dia é a live presa a ~1 FPS. Nulo = desconhecido.</param>
    public void Segundo(long novos, long saindo, int espectadores, string? captura, bool foco, string medida = "sensor", UsoGpu.Amostra? gpu = null, int? repetidos = null)
    {
        string? gravar = null, antigo = null, arquivoAntigo = null; string arquivo;
        var carga = CargaRecente.Host; // valores que já estão na linha deste segundo (nulo = sem leitura, não entra)
        carga.Registrar("gpu_3d_pct", gpu?.Total3d); carga.Registrar("gpu_jogo_3d_pct", gpu?.Jogo3d); carga.Registrar("gpu_encoder_pct", gpu?.Encoder);
        carga.Registrar("gpu_decoder_pct", gpu?.Decoder); carga.Registrar("gpu_app_3d_pct", gpu?.App3d);
        carga.Registrar("cpu_app_nucleo_pct", gpu?.AppCpu); carga.Registrar("cpu_jogo_nucleo_pct", gpu?.JogoCpu);
        SomarNoResumo(ResumoLive.Host, novos, espectadores, medida, gpu); // mesmos valores, agregados por minuto para o live_resumo
        lock (_gate)
        {
            arquivo = _sessao.ArquivoQuadros;
            if (arquivo != _arquivo)
            {
                // abriu outra live: o que sobrou da anterior fecha no arquivo dela, e o novo começa com o cabeçalho (ou sem, se o arquivo já existia: app reaberto na mesma pasta)
                if (_pendente.Length > 0) { arquivoAntigo = _arquivo; antigo = Tirar(); }
                _arquivo = arquivo;
                string caminho = Path.Combine(_sessao.Dir, arquivo);
                _cabecalho = File.Exists(caminho);
                _comRepetidos = !_cabecalho || CabecalhoTemRepetidos(caminho);
            }
            if (!_cabecalho)
            {
                _pendente.Append("hora;quadros_novos_s;quadros_saindo_s;espectadores;captura;jogo_na_frente;medida;gpu_3d_pct;gpu_jogo_3d_pct;gpu_encoder_pct;gpu_decoder_pct;gpu_app_3d_pct;gpu_dwm_3d_pct;cpu_app_nucleo_pct;cpu_jogo_nucleo_pct;" + ColunaRepetidos + "\n");
                _cabecalho = true;
            }
            // novos < 0 = sem medida (o contador tinha fechado e estava sendo reaberto): coluna vazia, nunca um 0 que pareça imagem parada
            _pendente.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(';').Append(novos >= 0 ? novos.ToString() : "").Append(';').Append(saindo)
                .Append(';').Append(espectadores).Append(';').Append(captura ?? "").Append(';').Append(foco ? 1 : 0)
                .Append(';').Append(medida)
                .Append(';').Append(gpu?.Total3d.ToString() ?? "").Append(';').Append(gpu?.Jogo3d.ToString() ?? "").Append(';').Append(gpu?.Encoder.ToString() ?? "")
                .Append(';').Append(gpu?.Decoder.ToString() ?? "")
                .Append(';').Append(gpu?.App3d.ToString() ?? "").Append(';').Append(gpu?.Dwm3d.ToString() ?? "")
                .Append(';').Append(gpu?.AppCpu.ToString() ?? "").Append(';').Append(gpu?.JogoCpu.ToString() ?? "");
            if (_comRepetidos) _pendente.Append(';').Append(repetidos?.ToString() ?? "");
            _pendente.Append('\n');
            if (++_linhas >= Bloco) gravar = Tirar();
        }
        if (antigo != null) _sessao.Acrescentar(arquivoAntigo!, antigo);
        if (gravar != null) _sessao.Acrescentar(arquivo, gravar);
    }

    /// <summary>
    /// Soma um segundo no <c>live_resumo</c> (público para o teste). Em pausa (o jogo saiu da frente ou a janela transmitida minimizou) não há captura:
    /// o 0 não entra nos quadros novos do minuto (puxaria a mediana para 0 como se a captura tivesse parado), só no <c>pausa_s</c>.
    /// </summary>
    public static void SomarNoResumo(ResumoLive resumo, long novos, int espectadores, string medida, UsoGpu.Amostra? gpu)
    {
        if (medida == "pausa") resumo.MarcarPausa();
        else { resumo.Marcar(); resumo.Registrar(ResumoLive.QuadrosNovos, novos >= 0 ? (int)novos : null); }
        resumo.Registrar(ResumoLive.Espectadores, espectadores);
        foreach (var (n, v) in new (string, int?)[] { ("gpu_3d_pct", gpu?.Total3d), ("gpu_jogo_3d_pct", gpu?.Jogo3d), ("gpu_encoder_pct", gpu?.Encoder), ("gpu_decoder_pct", gpu?.Decoder),
            ("gpu_app_3d_pct", gpu?.App3d), ("cpu_app_nucleo_pct", gpu?.AppCpu), ("cpu_jogo_nucleo_pct", gpu?.JogoCpu) }) resumo.Registrar(n, v);
    }

    /// <summary>Grava o que estiver na memória (fim da live, saída do app).</summary>
    public void Descarregar()
    {
        string? gravar; string arquivo;
        lock (_gate) { arquivo = _arquivo; gravar = _linhas > 0 || _pendente.Length > 0 ? Tirar() : null; }
        if (gravar != null) _sessao.Acrescentar(arquivo, gravar);
    }

    string Tirar()
    {
        string s = _pendente.ToString();
        _pendente.Clear();
        _linhas = 0;
        return s;
    }
}
