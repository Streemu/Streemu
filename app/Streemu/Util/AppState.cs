using System.Text.Json;

namespace Streemu.Util;

/// <summary>Um grupo da conta, como o servidor listou.</summary>
public sealed class GrupoSalvo
{
    public string Id { get; set; } = "";
    public string Nome { get; set; } = "";
}

/// <summary>
/// Guarda entre aberturas: o apelido, a conta, as escolhas da interface e o que ajuda a abrir mais rápido. Fica em %LOCALAPPDATA%\Streemu\estado.json.
/// O segredo, a porta local e o código do amigo (modo por código) saíram na spec 022; o estado.json antigo continua abrindo porque o
/// leitor ignora campos que a classe não tem mais.
/// </summary>
public sealed class AppState
{
    /// <summary>OBSOLETO (spec 027): o nome agora é da conta (<see cref="ContaNome"/>). Fica só para ler o estado antigo: o apelido salvo vai uma vez ao servidor, na migração, enquanto a conta não tem nome.</summary>
    public string? Nick { get; set; }
    /// <summary>OBSOLETO (spec 027): ninguém mais lê nem grava. Fica só para o estado.json antigo continuar abrindo.</summary>
    public bool? NickManual { get; set; }
    /// <summary>O nome da conta, como o servidor deu (spec 027). Nulo = a conta ainda não tem nome ou o servidor ainda não respondeu com ele.</summary>
    public string? ContaNome { get; set; }
    /// <summary>Já mostrei a caixinha "Escolha seu nome" a esta pessoa (conta sem nome depois do renovar): só aparece uma vez.</summary>
    public bool EscolhaDeNomeMostrada { get; set; }
    /// <summary>Última conta do Discord vista (nome, id e código do avatar): na abertura o nome e a foto aparecem antes de o Discord conectar.</summary>
    public string? DiscordNome { get; set; }
    public string? DiscordId { get; set; }
    public string? DiscordAvatar { get; set; }
    /// <summary>Endereço com que a operadora entrega meus pacotes a outros clientes dela (ex.: 100.90.x.x).</summary>
    public string? AltEndpoint { get; set; }
    /// <summary>Servidor do grupo (Worker da Cloudflare) que entrega credenciais do relay de reserva.</summary>
    public string? RelayUrl { get; set; }
    // A RelaySenha (spec 022) saiu na A8 do plano 018: o estado.json antigo continua abrindo (o leitor ignora campo que a classe não tem) e o próximo Save a leva embora.
    /// <summary>Volume do player (0 a 100) e mudo, guardados entre transmissões.</summary>
    public int PlayerVolumePercent { get; set; } = 100;
    public bool PlayerMuted { get; set; }
    /// <summary>Dicas de uso discretas na interface (Ajustes > Aparência). Padrão ligado: estado.json antigo, sem o campo, carrega como ligado.</summary>
    public bool DicasDeUso { get; set; } = true;
    /// <summary>A pessoa já usou o botão de recolher a barra lateral: a dica dele nunca mais aparece.</summary>
    public bool DicaBarraVista { get; set; }
    /// <summary>Hora (ms Unix) da atividade mais nova que a pessoa já viu no painel de atividade: o ponto do ícone só acende com algo depois dela.</summary>
    public long AtividadeVista { get; set; }
    /// <summary>Por grupo, a hora (ms Unix) do aviso de emote mais novo já mostrado ao dono na central ou no menu do sino (spec 061).</summary>
    public Dictionary<string, long> AvisosDeEmoteVistos { get; set; } = new();
    /// <summary>OBSOLETO: escala única, sem saber em que monitor foi escolhida. Escolhida a 125% e aplicada a 300% ela deixava a interface enorme e a barra lateral fora de medida. Substituída por <see cref="InterfaceScaleByDpi"/>; o valor antigo é ignorado.</summary>
    public double InterfaceScale { get; set; } = 1;
    /// <summary>Escala da interface (Ctrl + / Ctrl -) de cada DPI do Windows (96, 120, 144, 288...): 1 = normal, de 0,8 a 1,75. Cada monitor lembra a sua.</summary>
    public Dictionary<int, double> InterfaceScaleByDpi { get; set; } = new();
    /// <summary>Escala guardada para este DPI (1 quando a pessoa nunca ajustou nele).</summary>
    public double InterfaceScaleFor(int dpi) => InterfaceScaleByDpi.TryGetValue(dpi, out var scale) ? scale : 1;
    /// <summary>Tema claro escolhido no botão da barra lateral; o padrão é o escuro.</summary>
    public bool TemaClaro { get; set; }
    /// <summary>O tema segue o "modo do aplicativo" do Windows (só se escolhe nas Configurações da interface web); o botão da barra volta ao manual.</summary>
    public bool TemaAutomatico { get; set; }
    /// <summary>Selo "AO VIVO" sobre a tela de quem transmite: escondido pelo usuário (padrão: aparece), canto (0 = cima/esquerda, 1 = cima/direita, 2 e 3 = embaixo) e abrir a própria live ao começar.</summary>
    public bool LiveBadgeHidden { get; set; }
    public int LiveBadgeCorner { get; set; }
    /// <summary>Como o selo aparece: estilo (0 bolinha, 1 bolinha com número, 2 pílula com texto), tamanho (0 a 2), opacidade (30 a 100 %) e se pisca.</summary>
    public int LiveBadgeStyle { get; set; }
    public int LiveBadgeSize { get; set; } = 1;
    public int LiveBadgeOpacity { get; set; } = 75;
    public bool LiveBadgeBlink { get; set; }
    /// <summary>Spec 040: fotos de quem assiste no selo. Escondidas pelo usuário (padrão: aparecem), modo (0 sempre, 1 só quando alguém entra ou sai) e ancorar perto do centro em monitor largo.</summary>
    public bool LiveBadgeViewersHidden { get; set; }
    public int LiveBadgeViewersMode { get; set; }
    public bool LiveBadgeCenterOnWide { get; set; }
    public bool OpenMyLiveOnStart { get; set; }
    /// <summary>Spec 041: não aceitar reações na minha live; não mostrá-las sobre o jogo; o lugar (<c>LugarDasReacoes</c>) e o tamanho (0 a 2) delas; e esconder as mensagens dos vídeos que assisto.</summary>
    public bool ReacoesDesligadas { get; set; }
    public bool ReacoesForaDaMinhaTela { get; set; }
    public int ReacoesLugar { get; set; } = 1;
    public int ReacoesTamanho { get; set; } = 1;
    public bool ReacoesDosOutrosEscondidas { get; set; }
    /// <summary>A aura do botão Reagir já apareceu na primeira live assistida (spec 041): não aparece mais.</summary>
    public bool ReacoesApresentadas { get; set; }
    /// <summary>Ajustes > Aparência: não mandar aos espectadores o som de "alguém entrou/saiu" (spec 014). Falso = ligado, que é o padrão.</summary>
    public bool SomNaLiveDesligado { get; set; }
    /// <summary>Ajustes > Aparência > Animações leves (spec 042, 14): a revelação de insígnia nova vira na hora, sem antecipação, efeitos nem som ambiente (só o som da revelação), e a insígnia interativa fica em modo leve.
    /// Falso = a animação completa toca sempre, até na live e com jogo em tela cheia (padrão).</summary>
    public bool AnimacoesLeves { get; set; }
    /// <summary>Ajustes > Aparência > Avançados: não avisar por cima do jogo que a live está abaixo de 60 FPS; o card na janela do Streemu continua. Falso = aviso ligado (padrão).</summary>
    public bool OfertaFpsSobreOJogoDesligada { get; set; }
    /// <summary>Transmitir > Avançados (e Ajustes > Aparência > Avançados): NÃO baixar o FPS da live sozinho quando a captura não acompanha (<c>Media/FpsDaLive.cs</c>). Falso = ligado (padrão), inclusive em estado salvo
    /// antigo, que não tem o campo. Só vale para a regra da captura; o limite pela taxa do monitor de quem assiste fica sempre ativo.</summary>
    public bool FpsSegueCapturaDesligado { get; set; }
    /// <summary>Usa o avatar do Discord (quando não há imagem escolhida no PC). Ligado por padrão (spec 005).</summary>
    public bool UsarAvatarDiscord { get; set; } = true;
    /// <summary>Onde a janela pequena do player ficou (largura 0 = nunca foi usada).</summary>
    public int MiniX { get; set; }
    public int MiniY { get; set; }
    public int MiniWidth { get; set; }
    public int MiniHeight { get; set; }
    /// <summary>Pipeline de encoder que funcionou da última vez, por GPU e tamanho de fonte (ver <see cref="PipelineMemory"/>).</summary>
    public Dictionary<string, string> PipelineMemory { get; set; } = new();
    /// <summary>Placa (com o driver) em que o Vulkan do ffplay falhou e quantas vezes; com duas falhas o app abre as lives direto pelo Direct3D 11 até o reteste de 30 dias (ver <see cref="Media.VulkanMemoria"/>). Nulo = sem falha lembrada.</summary>
    public Media.VulkanBloqueio? VulkanBloqueio { get; set; }
    /// <summary>Placa (com o driver) em que o Vulkan do ffplay abre mas não decodifica vídeo: as próximas lives de amigo preferem o Direct3D 11 até o reteste de 30 dias (ver <see cref="Media.PlacaSemVulkan"/>). Nulo = nunca visto.</summary>
    public Media.VulkanSemDecodificacao? VulkanSemDecodificacao { get; set; }
    /// <summary>Falhas SEGUIDAS da casca web neste PC (spec 053, 4.5; <c>Ui/Web/FalhasDaCasca.cs</c>): com 3 o PC volta para a WinForms mesmo com a conta aceita. Cada sessão com fallback da casca soma 1 (sem contar a falta do runtime); zera quando uma sessão abre bem e termina sem queda nem fallback, ou quando a pessoa religa a interface nova. Só um número, sem motivo nem texto de erro.</summary>
    public int CascaFalhasSeguidas { get; set; }
    /// <summary>A última resposta confirmada do servidor sobre a interface nova nesta conta (<c>ChaveInterfaceWeb</c>): o PC já abre nela antes de ler a conta, sem conta ou sem rede.</summary>
    public bool InterfaceWebLembrada { get; set; }
    /// <summary>Este PC nasceu sem estado salvo e nenhuma conta foi lida ainda (spec 053, 4.12): o app abre na interface nova e aceita por quem nunca escolheu. Cai na primeira resposta definitiva do servidor.</summary>
    public bool InstalacaoNova { get; set; }
    /// <summary>Este PC nasceu sem estado salvo (spec 053, 4.13). Não cai nunca: quem é novo não vê a opção de voltar à interface antiga enquanto está na nova.</summary>
    public bool NasceuNaInterfaceNova { get; set; }
    /// <summary>Este PC já abriu uma vez na interface nova por ser o padrão (spec 053, 4.13), ou já escolheu a antiga: a abertura não é forçada de novo, quem manda é a resposta do servidor.</summary>
    public bool InterfacePadraoAplicada { get; set; }
    /// <summary>"Agora não" no cartão que instala o WebView2 para conta liberada (spec 053, 4.13): o cartão só volta depois desta hora, só neste PC.</summary>
    public DateTime OfertaWebView2AdiadaAte { get; set; }
    /// <summary>A pessoa já respondeu ("Agora não" ou X) ao cartão que conserta o WebView2 (spec 053, 4.14): o adiamento acima só é ignorado antes disso.</summary>
    public bool ConsertoWebView2Oferecido { get; set; }
    /// <summary>Id desta instalação na sala do grupo (não expira: é como os amigos acham você).</summary>
    public string? InstallId { get; set; }
    /// <summary>Última escolha da janela Transmitir: altura (0 = Fonte), FPS, modo de áudio e o processo da janela.</summary>
    public int GoLiveHeight { get; set; } = 0; // 0 = Original (Fonte): padrão até a pessoa escolher outra qualidade (issue #173)
    /// <summary>Migração do padrão para Original já aplicada neste estado (ver <see cref="Load"/>).</summary>
    public bool GoLiveOriginalPadrao { get; set; }
    public int GoLiveFps { get; set; } = 60;
    public int GoLiveAudio { get; set; }
    public string? GoLiveProcess { get; set; }
    /// <summary>Experimental: no Discord, botão "Participar" nativo (sem navegador) no lugar do botão-link "Assistir".</summary>
    public bool DiscordJoinNativo { get; set; }
    /// <summary>Não avisar quando um amigo começa uma live ou abre um filme (Ajustes > Assistir; os avisos vêm ligados).</summary>
    public bool AvisosDesligados { get; set; }
    /// <summary>Canal da atualização automática (Configurações > Sistema): "nightly" (padrão) ou "stable". Ver <see cref="Updater.NormalizarCanal"/>.</summary>
    // o literal é o Updater.CanalNightly: o AppState vai para o núcleo (app/Streemu.Nucleo), que não enxerga o Updater do app; o valor está gravado nas configurações e não muda
    public string CanalAtualizacao { get; set; } = "nightly";
    /// <summary>Sino de silenciar (spec 012): "até ligar de novo" e, com prazo, o fim dele em milissegundos Unix (0 = sem prazo).</summary>
    public bool SilencioIndefinido { get; set; }
    /// <summary>Já viu, uma vez, o aviso de que fechar a janela só esconde o Streemu na bandeja (guardado: o sino silenciado não pode escondê-lo para sempre).</summary>
    public bool DicaBandejaVista { get; set; }
    public long SilencioAteUnixMs { get; set; }
    /// <summary>Ids (na sala) dos amigos cujos avisos de live e filme foram calados pelo menu da foto (spec 013).</summary>
    public List<string> AmigosSilenciados { get; set; } = new();
    /// <summary>Apelidos que só esta pessoa vê (plano 019, etapa 7): id da conta do amigo → apelido (até 24 caracteres). Nunca sai do PC: não vai ao log nem à telemetria.</summary>
    public Dictionary<string, string> ApelidosLocais { get; set; } = new();
    /// <summary>"Continuar assistindo" (spec 038): id do amigo → minutos de espera própria (5, 10 ou 20; 0 = até o amigo voltar; -1 = usar o prazo padrão). Amigo que não está aqui não é acompanhado. Só no PC.</summary>
    public Dictionary<string, int> AmigosAcompanhados { get; set; } = new();
    /// <summary>Minutos de espera de quem não escolheu outro prazo (spec 038, D2). 10 por padrão: "até voltar" só por escolha explícita.</summary>
    public int AcompanharPrazoPadraoMinutos { get; set; } = 10;
    /// <summary>Último volume (0 a 100) usado com cada amigo, para a live dele abrir no volume que a pessoa deixou (spec 038, D5). Sem entrada, vale <see cref="PlayerVolumePercent"/>. Só no PC.</summary>
    public Dictionary<string, int> VolumePorAmigo { get; set; } = new();
    /// <summary>
    /// A ordem que a pessoa deu às próprias insígnias no fichário da interface web (spec 048, F7b): id da conta → ids das insígnias, na ordem escolhida (até 500; só as que a conta tinha ao gravar).
    /// Por conta, para uma conta nunca herdar a ordem de outra no mesmo PC. É a cópia local: quando o servidor guarda a ordem na conta, a leitura dela substitui esta (amigo vê a ordem padrão). Vai cifrada junto da identidade (a chave é o id da conta).
    /// </summary>
    public Dictionary<string, List<string>> FicharioOrdem { get; set; } = new();
    /// <summary>Ids das contas cuja ordem local (<see cref="FicharioOrdem"/>) o servidor ainda não confirmou: a próxima leitura da conta a reenvia. Identidade, como a chave de <see cref="FicharioOrdem"/>.</summary>
    public List<string> FicharioOrdemPendente { get; set; } = new();
    /// <summary>Foto de perfil no servidor (spec 058), por conta: o id cuja cópia está neste PC, ou vazio se a conta já passou pelo primeiro envio (ou removeu). Sem a chave, ainda não.</summary>
    public Dictionary<string, string> FotosDaConta { get; set; } = new();
    /// <summary>A conta que ficou com a pasta de sempre da foto; as outras têm subpasta própria (não herdam a foto).</summary>
    public string? FotoDono { get; set; }
    /// <summary>Por conta, o pedido que o servidor ainda não confirmou: <c>enviar:&lt;base&gt;</c> ou <c>remover:&lt;base&gt;</c>, onde base é o id que o servidor tinha na hora do
    /// pedido (vazio = nenhuma, <c>?</c> = ainda não se sabia). Se ele mudou quando der para retomar, o pedido é abandonado.</summary>
    public Dictionary<string, string> FotosPendentes { get; set; } = new();
    /// <summary>O cartão das outras versões (spec 063), por conta: a resposta que o servidor ainda não confirmou e o dia do último "mostrou".</summary>
    public Dictionary<string, string> OutrasVersoesPorConta { get; set; } = new();
    /// <summary>
    /// As dicas animadas da primeira vez do fichário que a pessoa já viu (ids de <c>fichario-gestos-modelo.ts</c>) o guia do Ateliê já aberto (<c>guia-atelie</c>) e a primeira entrada em Insígnias com o Ateliê (<c>atelie-novidade</c>, apaga o NOVO da barra lateral). Só neste PC. A página da casca é entregue por <c>NavigateToString</c> (origem <c>about:blank</c>),
    /// onde o <c>localStorage</c> não existe: antes as dicas eram "gravadas" ali, a gravação falhava calada e elas voltavam a cada abertura. Agora a ponte (<c>app.iniciar</c> e <c>fichario.dicas.vistas</c>) é o armazém.
    /// </summary>
    public List<string> FicharioDicasVistas { get; set; } = new();
    /// <summary>Telemetria (spec 009): ligada por padrão; a pessoa desliga em Ajustes > Diagnóstico.</summary>
    public bool TelemetriaDesligada { get; set; }
    /// <summary>
    /// Estado do diagnóstico escolhido em Ajustes (spec 018, D14): "completo", "anonimo" ou "desligado". Nulo = estado salvo antes dos três estados:
    /// vale <see cref="TelemetriaDesligada"/> (verdadeiro = Desligado; o app nunca liga o anônimo sozinho). Ver <c>Envio.ModoDosAjustes</c>.
    /// <see cref="TelemetriaDesligada"/> continua gravada junto (verdadeira no Anônimo e no Desligado) para o que ainda lê só ela.
    /// </summary>
    public string? TelemetriaModo { get; set; }
    /// <summary>Id aleatório do diagnóstico anônimo (quando a pessoa desliga o diagnóstico): não vem do Windows, do Discord nem do InstallId, então não liga o que sobe anônimo ao que já subiu com o nome.</summary>
    public string? TelemetriaIdAnonimo { get; set; }
    /// <summary>Já viu o aviso de que o app manda diagnóstico (mostrado uma vez, na primeira abertura com a telemetria).</summary>
    public bool TelemetriaAvisoVisto { get; set; }
    /// <summary>Qual versão do aviso de diagnóstico a pessoa já leu (<c>TextoDiagnostico.VersaoDoAviso</c>): o aviso volta uma vez quando o texto muda de um jeito que importa.</summary>
    public int TelemetriaAvisoVersao { get; set; }
    /// <summary>Já viu o aviso único de que o app conta o tempo de uso da conta (spec 018, D39; spec 042, 7.7; <c>TextoDiagnostico.FaixaDoUso</c>). Mostrado uma vez, vale nos três estados do diagnóstico.</summary>
    public bool UsoAvisoVisto { get; set; }
    /// <summary>"Só enviar a série da live quando eu marcar" (spec 018, D37): a resposta da pergunta única depois do primeiro Apagar. Só o disparo da marcação sobe a série (<c>GravadorLocal</c>). Nunca desliga o diagnóstico.</summary>
    public bool TelemetriaSoQuandoMarcar { get; set; }
    /// <summary>A pergunta de depois do primeiro Apagar já foi feita (uma vez só, seja qual for a resposta).</summary>
    public bool TelemetriaPerguntouApagar { get; set; }
    /// <summary>Hash do perfil do PC que o servidor já tem: o perfil completo só vai de novo quando muda (ou a cada 7 dias).</summary>
    /// <summary>Dia do primeiro uso (para o convite da pesquisa esperar alguns dias). Gravado uma vez.</summary>
    public DateTime PrimeiroUsoEm { get; set; }
    /// <summary>"respondeu", "nunca" (não perguntar mais) ou vazio. Só local; não vai para a telemetria.</summary>
    public string? PesquisaEstado { get; set; }
    /// <summary>"Agora não" no convite da pesquisa: só pergunta de novo depois desta data.</summary>
    public DateTime PesquisaAdiadaAte { get; set; }
    /// <summary>Conta Streemu (spec 019). Só existem depois de entrar. A sessão dura até a pessoa sair.</summary>
    public string? ContaId { get; set; }
    public string? DispositivoId { get; set; }
    /// <summary>Segredo do dispositivo, cifrado pelo <see cref="Cofre"/> (base64). Nunca em texto puro, nunca em log.</summary>
    public string? ContaSegredoProtegido { get; set; }
    /// <summary>Como entrou: "google.com" ou "password".</summary>
    public string? ContaMetodo { get; set; }
    /// <summary>Esta conta ligou um Google depois de criada por e-mail e senha (etapa 6). Só some o botão "Vincular o Google"; o servidor não guarda isso.</summary>
    public bool ContaGoogleVinculado { get; set; }
    /// <summary>Grupos da conta como o servidor disse da última vez (a sala é a fonte da verdade; isto só evita uma tela vazia ao abrir).</summary>
    public List<GrupoSalvo> Grupos { get; set; } = new();
    /// <summary>Chaves (<see cref="Novidades.Chave"/>) das novidades que a pessoa já viu, até 400. Nulo = nunca abriu um app com a tela Novidades: na primeira vez marca tudo como visto, sem selo.</summary>
    public List<string>? NovidadesVistas { get; set; }
    /// <summary>Último recado da Mumu que o servidor deu (spec 031): aparece na aba mesmo sem internet. Vazio = só o recado padrão.</summary>
    public string? MumuRecadoId { get; set; }
    public string? MumuRecadoTexto { get; set; }
    /// <summary>A última resposta inteira de <c>/recado</c> (a lista do histórico), lida de novo com <see cref="Streemu.Net.RecadoDaMumu.LerLista"/> quando não há internet.</summary>
    public string? MumuRecadosJson { get; set; }
    /// <summary>O id do recado mais novo que a pessoa já viu na aba: diferente do mais novo do servidor = recado novo (a Mumu acorda e o recado ganha destaque).</summary>
    public string? MumuRecadoVisto { get; set; }
    /// <summary>A pose sorteada para o recado <see cref="MumuPoseRecado"/> (o mesmo recado mantém a mesma pose enquanto for o mais novo).</summary>
    public string? MumuPose { get; set; }
    public string? MumuPoseRecado { get; set; }
    /// <summary>As poses que já saíram no sorteio; a próxima sai das que faltam e, usadas todas, a roda recomeça (spec 031, 5).</summary>
    public List<string>? MumuPosesUsadas { get; set; }
    public string? TelemetriaPerfilHash { get; set; }
    public DateTime TelemetriaPerfilEm { get; set; }
    public DateTime SavedAt { get; set; }
    /// <summary>
    /// Os campos de identidade (<see cref="CamposDeIdentidade"/>) cifrados pelo <see cref="Cifrador"/> (o cofre local; spec 018, D21). Só existe no arquivo: ao ler, o conteúdo volta
    /// para os campos de sempre e este fica nulo; ao gravar, os campos saem do JSON em claro e vão para cá. Preferências e escolhas da interface seguem legíveis.
    /// </summary>
    public string? IdentidadeCifrada { get; set; }

    /// <summary>O que identifica a pessoa, a conta ou os amigos dela e por isso vai cifrado no estado.json (D21).</summary>
    sealed class CamposDeIdentidade
    {
        public string? Nick { get; set; }
        public string? ContaNome { get; set; }
        public string? DiscordNome { get; set; }
        public string? DiscordId { get; set; }
        public string? DiscordAvatar { get; set; }
        public string? AltEndpoint { get; set; }
        public string? InstallId { get; set; }
        public string? ContaId { get; set; }
        public string? DispositivoId { get; set; }
        public string? TelemetriaIdAnonimo { get; set; }
        public List<GrupoSalvo>? Grupos { get; set; }
        public Dictionary<string, string>? ApelidosLocais { get; set; }
        public List<string>? AmigosSilenciados { get; set; }
        public Dictionary<string, List<string>>? FicharioOrdem { get; set; }
        public List<string>? FicharioOrdemPendente { get; set; }
        public Dictionary<string, string>? FotosDaConta { get; set; }
        public string? FotoDono { get; set; }
        public Dictionary<string, string>? FotosPendentes { get; set; }
        public Dictionary<string, string>? OutrasVersoesPorConta { get; set; }
    }

    CamposDeIdentidade TirarIdentidade() => new()
    {
        Nick = Nick, ContaNome = ContaNome, DiscordNome = DiscordNome, DiscordId = DiscordId, DiscordAvatar = DiscordAvatar, AltEndpoint = AltEndpoint,
        InstallId = InstallId, ContaId = ContaId, DispositivoId = DispositivoId, TelemetriaIdAnonimo = TelemetriaIdAnonimo,
        Grupos = Grupos, ApelidosLocais = ApelidosLocais, AmigosSilenciados = AmigosSilenciados, FicharioOrdem = FicharioOrdem, FicharioOrdemPendente = FicharioOrdemPendente,
        FotosDaConta = FotosDaConta, FotoDono = FotoDono, FotosPendentes = FotosPendentes, OutrasVersoesPorConta = OutrasVersoesPorConta,
    };

    void ZerarIdentidade()
    {
        Nick = ContaNome = DiscordNome = DiscordId = DiscordAvatar = AltEndpoint = InstallId = ContaId = DispositivoId = TelemetriaIdAnonimo = null;
        Grupos = new(); ApelidosLocais = new(); AmigosSilenciados = new(); FicharioOrdem = new(); FicharioOrdemPendente = new();
        FotosDaConta = new(); FotoDono = null; FotosPendentes = new(); OutrasVersoesPorConta = new();
    }

    bool TemIdentidadeEmClaro() =>
        new[] { Nick, ContaNome, DiscordNome, DiscordId, DiscordAvatar, AltEndpoint, InstallId, ContaId, DispositivoId, TelemetriaIdAnonimo }.Any(x => !string.IsNullOrEmpty(x))
        || Grupos.Count > 0 || ApelidosLocais.Count > 0 || AmigosSilenciados.Count > 0 || FicharioOrdem.Count > 0 || FicharioOrdemPendente.Count > 0 || FotosDaConta.Count > 0 || FotoDono != null || FotosPendentes.Count > 0 || OutrasVersoesPorConta.Count > 0;

    void AplicarIdentidade(CamposDeIdentidade i)
    {
        Nick = i.Nick; ContaNome = i.ContaNome; DiscordNome = i.DiscordNome; DiscordId = i.DiscordId; DiscordAvatar = i.DiscordAvatar; AltEndpoint = i.AltEndpoint;
        InstallId = i.InstallId; ContaId = i.ContaId; DispositivoId = i.DispositivoId; TelemetriaIdAnonimo = i.TelemetriaIdAnonimo;
        Grupos = i.Grupos ?? new(); ApelidosLocais = i.ApelidosLocais ?? new(); AmigosSilenciados = i.AmigosSilenciados ?? new(); FicharioOrdem = i.FicharioOrdem ?? new(); FicharioOrdemPendente = i.FicharioOrdemPendente ?? new();
        FotosDaConta = i.FotosDaConta ?? new(); FotoDono = i.FotoDono; FotosPendentes = i.FotosPendentes ?? new(); OutrasVersoesPorConta = i.OutrasVersoesPorConta ?? new();
    }

    /// <summary>Só os testes: troca o arquivo do estado (e liga a leitura e a gravação mesmo com STREEMU_NOSTATE=1) para provar o que fica no disco sem tocar no estado.json do usuário.</summary>
    public static string? ArquivoParaTeste { get; set; }

    static string FilePath => ArquivoParaTeste ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "estado.json");

    /// <summary>STREEMU_NOSTATE=1: não lê nem grava o estado (testes que não podem mexer no código salvo do usuário).</summary>
    static readonly bool Disabled = Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1";
    /// <summary>Falso com STREEMU_NOSTATE=1: nada que o usuário escolheu deve ser lido nem gravado no disco (também vale para o avatar).</summary>
    public static bool Persists => !Disabled;

    public static AppState Load()
    {
        if (Disabled && ArquivoParaTeste == null) return new AppState { InterfacePadraoAplicada = true }; // sem estado não há PC antigo para forçar na interface nova: a instância de teste segue a conta
        try
        {
            if (!File.Exists(FilePath)) return new AppState { InstalacaoNova = true, NasceuNaInterfaceNova = true }; // arquivo que existe e não abre não é instalação nova
            else
            {
                var s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    var cifrador = Cifrador.Atual;
                    if (s.IdentidadeCifrada != null)
                    {
                        // gravado pela A8: a identidade volta para os campos de sempre. Se este usuário do Windows não abre (outro PC, outra conta), a pessoa entra como nova.
                        var i = cifrador.Abrir(s.IdentidadeCifrada) is { } json ? JsonSerializer.Deserialize<CamposDeIdentidade>(json) : null;
                        // não abriu: o campo fica como veio (o Save sem chave o mantém) e a próxima abertura com a chave devolve a conta
                        if (i != null) { s.AplicarIdentidade(i); s.IdentidadeCifrada = null; }
                        // chave aberta e a identidade não abre com ela (arquivo de outro PC ou a chave foi recriada, no cofre local): nunca vai abrir, a pessoa entra como nova
                        else if (cifrador.ChaveAberta) { s.IdentidadeCifrada = null; Log.Info("A identidade guardada no estado não abre com a chave deste PC (outro PC ou chave recriada); entro como nova."); }
                        else Log.Info("Não consegui abrir a identidade guardada no estado (outro usuário do Windows, perfil ainda carregando ou arquivo estragado).");
                    }
                    else if (cifrador.Ligado && s.TemIdentidadeEmClaro()) s.Save(); // estado de antes da A8: lido em claro e regravado cifrado, sem perder nada
                    // migração única (issue #173): todo mundo cai em Original, inclusive quem já tinha 1080 salvo; depois disso a escolha da pessoa vale
                    if (!s.GoLiveOriginalPadrao) { s.GoLiveHeight = 0; s.GoLiveOriginalPadrao = true; }
                    return s;
                }
            }
        }
        catch (Exception e) { Log.Info("Não consegui ler o estado salvo: " + e.Message); }
        return new AppState();
    }

    public void Save()
    {
        if (Disabled && ArquivoParaTeste == null) return;
        try
        {
            SavedAt = DateTime.Now;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Grava num temporário e troca de uma vez: quem lê no meio (outra instância, o exe novo da atualização automática)
            // pegava o arquivo pela metade, o Load falhava e o app voltava "zerado", com apelido sumido e InstallId NOVO
            // (uma pessoa virava várias na sala do grupo; ver DESCOBERTAS 2026-11-08).
            string temp = FilePath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(ParaOArquivo(), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) { Log.Info("Não consegui salvar o estado: " + e.Message); }
    }

    /// <summary>A cópia que vai para o disco: com a identidade cifrada e fora dos campos em claro. Sem a chave local (ou com a cifra desligada) vai tudo como antes.</summary>
    AppState ParaOArquivo()
    {
        var cifrador = Cifrador.Atual;
        if (!cifrador.Ligado) return this;
        // a chave abriu depois do Load (o cofre local tenta de novo em segundo plano): a conta guardada volta antes de a identidade atual, que é só a de uma pessoa nova, a sobrescrever
        if (IdentidadeCifrada != null)
        {
            try
            {
                if (cifrador.Abrir(IdentidadeCifrada) is { } json && JsonSerializer.Deserialize<CamposDeIdentidade>(json) is { } i)
                {
                    AplicarIdentidade(i); IdentidadeCifrada = null;
                    Log.Info("A chave local abriu depois da abertura do app; a conta guardada voltou.");
                }
            }
            catch { }
        }
        string cifrada = cifrador.Linha(JsonSerializer.Serialize(TirarIdentidade()));
        if (!cifrada.StartsWith(cifrador.Prefixo, StringComparison.Ordinal)) return this; // sem chave: prefere guardar do jeito de antes a perder a conta
        var copia = JsonSerializer.Deserialize<AppState>(JsonSerializer.Serialize(this))!;
        copia.ZerarIdentidade();
        copia.IdentidadeCifrada = cifrada;
        return copia;
    }
}
