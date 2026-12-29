Streemu - transmissão de tela entre amigos (P2P)
=====================================================

O que é: um app para transmitir o jogo para os amigos e assistir os deles, com conexão direta
entre os PCs. O Discord continua sendo a call de voz; o áudio do Discord não entra na transmissão.

INSTALAR
Jeito mais fácil: abra o Streemu-X.Y.Z-instalador.exe e clique em Avançar até o fim. Ele
não pede administrador, cria o atalho na área de trabalho e pergunta se o Streemu deve
iniciar com o Windows (dá para mudar depois na caixa "Iniciar com o Windows", em
Configurações > Sistema, ou no botão direito do ícone da bandeja). Para desinstalar: Configurações > Aplicativos
> Aplicativos instalados > Streemu. Seus ajustes ficam guardados.
"O Windows protegeu o computador" também aparece no instalador: "Mais informações" > "Executar
assim mesmo".
Se o PC não servir (Windows 10 anterior à versão 2004, Windows de 32 bits ou processador ARM com
Windows 10), a instalação parar no meio ou o Streemu não abrir depois de copiado, o instalador
mostra o motivo, o que fazer e um relatório para copiar e mandar no grupo. Se o Streemu não abriu,
atualize o Windows (Windows Update), reinicie o PC e abra o instalador de novo.

Pelo zip (sem instalar):
1. Extraia o .zip INTEIRO numa pasta (ex.: C:\Streemu). A pasta "ffmpeg" precisa ficar
   ao lado do Streemu.exe. Quem já tem a pasta ffmpeg: use o zip de atualização e copie
   a pasta "ffmpeg" da instalação antiga para a nova.
2. Se tiver um Streemu aberto (ícone perto do relógio), botão direito > Sair.
3. Abra o Streemu.exe.
   - "O Windows protegeu o computador": "Mais informações" > "Executar assim mesmo".
   - Firewall do Windows: clique em "Permitir" (privada e pública).
   - Não precisa de nenhum arquivo de configuração: o endereço do servidor já vem dentro do app.

SUA CONTA STREEMU
- Para transmitir e assistir é preciso entrar numa conta Streemu (Google, ou e-mail e senha). Na primeira vez
  o app abre o navegador no site do Streemu; no fim a página mostra um código de 6 dígitos, que você digita no app.
- Tudo da conta fica em Configurações > Conta:
  - "Sair deste PC": encerra só a sessão deste computador.
  - "Vincular o Google" (só para quem criou a conta com e-mail e senha): liga um Google à mesma conta. Depois dá
    para entrar por qualquer um dos dois e cair na mesma conta, com os mesmos grupos. O navegador abre, você entra
    com e-mail e senha e escolhe o Google; o app avisa quando terminar. Se esse Google já for de outra conta
    Streemu, nada muda.
  - "Sair de todos os dispositivos": encerra a sessão do Streemu em todos os outros computadores (este continua
    entrado). Use se trocou a senha por suspeita: trocar a senha NÃO encerra as sessões já abertas.
  - "Excluir minha conta": apaga a conta, tira você de todos os grupos (se for a última pessoa, o grupo acaba) e
    apaga as suas atividades e a conta de login. NÃO apaga o diagnóstico que o app já enviou (ele tem o pedido de
    exclusão próprio). Não tem volta: o navegador pede que você entre de novo e digite EXCLUIR. Se o mesmo e-mail
    entrar depois, a conta nova começa vazia.

INTERFACE NOVA
- O Streemu tem uma interface nova, com fichário de insígnias, nível, reações e emotes na live. Quem acabou de
  instalar já abre nela; quem usava a antiga recebe um convite. Para ligar ou voltar à antiga, use Configurações > Sistema.
  Ela usa o WebView2, da Microsoft: se faltar no seu PC, o instalador e o convite oferecem instalar.
- Seu perfil: clique no seu nome na barra lateral. "Ver fichário" abre as suas insígnias e "Editar perfil" muda a fonte, o efeito
  e a placa do seu nome.

ATIVIDADE RECENTE (ícone de pulso na barra lateral)
- O ícone de pulso, no rodapé da barra lateral (ao lado do sino), abre o painel com o que o grupo fez: quem está ao vivo
  ou transmitiu (e por quanto tempo), quem começou a assistir a quem, quem abriu um filme (sem o nome dele) e quem entrou
  ou saiu do grupo. Até 20 linhas, com rolagem. Fecha com Esc ou clicando fora.
- O ícone fica colorido com um ponto quando alguém entra ao vivo, abre um filme ou começa a assistir você depois da
  última vez que você abriu o painel.
- Transmissão privada não aparece em lugar nenhum desta lista. Só para quem entrou com conta.

CONTINUAR ASSISTINDO
- Clique na foto de um amigo > "Continuar assistindo" e escolha o tempo de espera: 5, 10 ou 20 minutos, ou "Até o amigo voltar".
  Quando ele fechar a live, o Streemu espera; se ele abrir outra (ou transmitir um filme no Cinema) dentro do prazo, você entra
  sozinho, no último volume que você usou com ele. Se você já está assistindo outra live ou transmitindo, ele só avisa.
- Para parar de esperar: clique na foto dele > "Parar de esperar" ou "Fechar a live". O amigo não sabe que você o acompanha.
  A espera só vale com o Streemu aberto.

PESSOAS OFFLINE E APELIDOS
- Quem é do grupo e está com o Streemu fechado aparece na barra lateral, numa seção "OFFLINE — N" depois dos online, com a
  foto esmaecida. A barra recolhida (só os avatares) não mostra os offline. Clicar nele não faz nada além de abrir o
  menu da foto, que tem "Dar apelido..." e "Silenciar avisos".
- Apelido: clique na foto da pessoa > "Dar apelido..." (depois vira "Mudar apelido..." e "Tirar apelido"). Até 24
  caracteres. SÓ VOCÊ vê o apelido: ele aparece na barra, nos cartões de live, no player, nos avisos e no menu da
  bandeja, e o menu da foto mostra "apelido (nome real)". Ele não vai para o grupo nem para o diagnóstico.
  O apelido precisa de 2 letras ou mais e não pode repetir o seu nome ou o apelido de outro amigo (o Streemu
  avisa e não salva). Dois amigos com o mesmo nome podem ter apelidos diferentes para você os separar.

SEUS GRUPOS (Grupos, na barra lateral)
- Você pode estar em vários grupos ao mesmo tempo. A barra lateral e o Início mostram as pessoas de todos juntas
  (quem está em dois grupos aparece uma vez só). Com mais de um grupo, o título "Amigos" da barra vira um seletor:
  "Todos os grupos" ou um grupo só. O seletor só muda a lista da barra.
- Criar: "Criar grupo", dê um nome. O link do convite é copiado: mande para quem você quer no grupo.
- Entrar: abra o link de convite (o Streemu abre e pergunta antes de entrar) ou cole o código ou o link em "Entrar
  com código". Convite que não vale mais: peça um novo a quem te convidou.
- Sair: quem é membro tem o botão "Sair" no cartão do grupo; o dono acha "Sair do grupo" no menu "Mais". Ele avisa que você deixa de ver as pessoas do grupo. Se for a última pessoa, o grupo é apagado.
- Cada grupo é um cartão com "Copiar convite" à vista. Quem criou o grupo também acha, no menu "Mais", "Renomear" e "Trocar convite" (o antigo deixa de valer na hora), e "Remover" uma pessoa no próprio cartão.
  Quem é removido é avisado e só volta com um convite novo.

APOIAR (coração, na barra lateral)
- O Streemu é feito por dois amigos, nas horas livres, e não tem anúncio. O item **Apoiar** abre um recado da Mumu e do Streemu e o botão
  **Apoiar no site**, que abre a página streemu.com.br/apoie no navegador. O pagamento é todo no site: o app não pede valor, cartão nem Pix e você não precisa de conta.
  Se o Windows não abrir o navegador, a tela mostra o endereço e o botão **Copiar link**.

O GRUPO
- Na barra lateral aparece quem está com o Streemu aberto. Quem está transmitindo aparece
  no Início como AO VIVO, com o jogo e o botão "Assistir".
- Seu nome fica em Configurações > Perfil ("Nome da conta"). É como os amigos te veem, igual em todos os seus
  aparelhos: troque, saia do campo (ou aperte Enter) e a mudança vale em todos eles. O nome do Discord não
  vira mais o seu nome; o Discord só continua mostrando seu avatar.
- Avatar (no mesmo lugar): "Meu avatar..." escolhe uma imagem do PC (GIF anima com o mouse em cima), ou deixe
  marcado "Usar meu avatar do Discord". Os amigos veem na lista e na barra do player.
- Fechar a janela NÃO fecha o app: ele fica na bandeja (perto do relógio) para os amigos te
  acharem. Para sair de verdade: botão direito no ícone > Sair.

TRANSMITIR
- Mais rápido: botão direito no ícone da bandeja > "Transmitir <nome do jogo>" (usa a última
  qualidade que você escolheu).
- Ou "Transmitir" (na barra lateral ou na bandeja): escolha o jogo em "Aplicativos" (ou um
  monitor em "Telas"), a resolução (720p, 1080p, 1440p ou Fonte), 30, 60, 90 ou 120 FPS (90 e 120 são beta, até 1440p) e o áudio, e
  clique em "Ao vivo". A janela lembra a sua última escolha.
- Transmitindo, o botão direito na bandeja tem "Qualidade" (trocar FPS e resolução),
  "Trocar janela..." e "Parar transmissão". Quem assiste vê alguns segundos parado e o player
  não fecha.
- **Transmissão privada:** na janela "Transmitir", em "PRIVADA", escolha "Só convidados" e marque
  quem pode ver (até 5 amigos; a sala é de 6 pessoas contando você). Quem não foi convidado não
  vê a live na lista nem no Discord. Cada convidado recebe um card com cadeado no Início e aceita
  ou recusa. Com a live no ar, o botão "Convidados" convida mais gente ou remove alguém. Quem
  está numa versão antiga do Streemu não vê o convite: peça para atualizar.
- **Menu da foto:** na barra lateral, clique na foto de um amigo para **Convidar** (para uma
  transmissão privada), **Silenciar avisos** dele ou, se ele está ao vivo, **Assistir**. Sem live
  no ar, "Convidar" abre a janela Transmitir já em "Só convidados" com ele marcado. O convite
  toca um som e avisa, a não ser que o sino esteja silenciado; silenciar um amigo não cala os
  convites dele.
- **Som na live para quem assiste:** quando alguém entra na sua live, quem já está assistindo ouve
  um som curto; quando alguém sai, ouve outro, mais baixo. Quem entra não ouve o próprio som, e
  sair e voltar em poucos segundos não toca nada. O som toca no Streemu de cada espectador (o
  sino de silenciar dele o cala; quem está numa versão antiga não ouve). Para desligar: Configurações >
  Transmissão. Você continua ouvindo os sons de sempre.
- **Sino de notificações** (barra lateral): silencia balões, sons e o alerta de atualização por
  15 min, 1 h, 3 h, 8 h, 24 h ou até você ligar de novo. A atualização automática continua.
- Só o jogo aparece: se você der Alt+Tab ou abrir outra janela, os amigos veem a tela
  "Transmissão pausada" (o som do jogo continua) até você voltar para o jogo. Para mostrar a
  tela inteira, escolha um monitor na aba "Telas".
- Janela minimizada: se a janela que você transmite minimizar ou for para a bandeja, a live entra em
  "Transmissão pausada" e volta sozinha quando a janela reaparece. Para não pausar, deixe a janela
  aberta ou transmita o monitor.
- **Oferta de 30 FPS:** transmitindo em 60 FPS, se o PC não der conta (chegam bem menos quadros que 60),
  aparece um aviso discreto. Com o jogo na frente ele fica num canto e some em 15 s: Ctrl+Alt+F3 troca
  a live para 30 FPS. Vale só para essa live; a próxima volta ao que você escolheu. Para não ver mais o
  aviso sobre o jogo: "Não mostrar no jogo" no próprio aviso, ou em Configurações > Aparência > Avançados
  (o card dentro da janela do Streemu continua).
- **FPS que acompanha o PC e quem assiste:** em 90 ou 120 FPS, se por cerca de um minuto a captura entrega
  bem menos quadros novos que isso E o encoder também falha (jogo pesado, placa no limite), a live desce
  um degrau sozinha (90 para 60, 120 para 90), uma vez, e quem assiste fica uns segundos parado. Cutscene,
  menu ou jogo parado a 30 quadros não contam, porque aí o PC está em dia. Nunca fica abaixo de 60 sozinha e não sobe
  de volta na mesma live. Para desligar: Transmitir > Avançados > "Baixar o FPS sozinho quando o PC não
  acompanha" (também em Configurações > Aparência > Avançados). Além disso, a live não manda mais quadros
  do que o monitor de quem assiste mostra (um amigo em 60 Hz faz a live de 90 ir a 60) e volta quando ele sai.
  Esse limite nunca leva a live abaixo de 60 FPS e não age numa live de 60 ou menos.
- No seu perfil do Discord aparece "Transmitindo <jogo>", a qualidade, quantos assistem e o
  botão "Assistir" (só os outros veem o botão). Precisa do Discord aberto no PC e de
  "Compartilhar minha atividade" ligado.
- Imagem escura para os amigos? Se o HDR do Windows estiver ligado, o app avisa: desligue em
  Configurações > Sistema > Tela > HDR enquanto transmite.
- Se a imagem travar depois de um load do jogo, o app reabre a captura sozinho.

ASSISTIR
- Clique em "Assistir" no Início, na bandeja, ou no perfil do amigo no Discord.
  Pelo Discord, na primeira vez o navegador pergunta se pode abrir o app ("Abrir Streemu?"): marque "sempre
  permitir". Se o Streemu estiver fechado, ele abre sozinho.
- Dá para assistir até 4 lives ao mesmo tempo, dentro da janela principal.
- Ctrl + e Ctrl - aumentam e diminuem a interface; Ctrl 0 volta ao normal.
- Passe o mouse sobre o vídeo: aparece uma barra com mudo, volume, a qualidade da transmissão,
  tela cheia e fechar, e quem está assistindo (LIVE em quem transmite; "+N" abre a lista).
  O volume e o mudo ficam guardados.
- Com o mouse sobre o vídeo: roda = volume, M = mudo.
- Janela pequena: botão na barra do player, ou Ctrl+Alt+M com o jogo em foco (se outro programa
  já usa o M, o app usa Ctrl+Alt+J ou Ctrl+Alt+K e avisa; a dica do botão mostra qual). Ela fica no
  canto, por cima de tudo; arraste pela barra. O mesmo botão (ou atalho) volta ao normal.
- Duplo clique ou F = tela cheia; Esc ou Q = fechar.
- Imagem preta? Em Configurações > Assistir, desmarque "Decodificar na placa de vídeo". Se a placa de
  vídeo falhar ao abrir a live, o Streemu já tenta de novo por outro caminho e, se preciso, pela CPU.
- **Denunciar uma live:** a bandeira vermelha na barra do player abre a denúncia daquela live (categoria,
  texto opcional e, se quiser, uma imagem da tela do player). Quem transmite não fica sabendo quem denunciou.
- Experimental: em Configurações > Perfil, "Discord: botão Participar sem navegador". Quem transmite marca; no Discord
  o botão vira "Participar" e a stream abre direto, sem navegador e sem pedido. Se aparecer
  "Pedir para participar", o Streemu de quem transmite aceita sozinho. Os dois precisam
  estar na versão mais nova.

ATUALIZAR
- O Streemu se atualiza SOZINHO: quando você não está transmitindo nem assistindo, ele confere a cada
  poucos minutos e, achando versão nova, baixa, troca e reabre sozinho em alguns segundos (se estava na
  bandeja, volta para a bandeja). Assim todo o grupo fica sempre na mesma versão. O instalador também já
  traz a versão mais nova ao instalar.
- Enquanto espera ficar parado, aparece uma faixa azul no topo da janela ("Nova versão do Streemu").
  Quem quiser antes clica em "Atualizar agora". Passe o mouse no texto para ver o que mudou.
- Para procurar na hora: botão "Procurar atualização", em Configurações > Sistema. Ele diz se você já
  está na versão mais nova ou mostra o que mudou e pergunta se quer atualizar.
- Canal de atualização, também em Configurações > Sistema: **Nightly** (padrão) recebe as versões de
  teste primeiro; **Stable** recebe as versões compiladas no repositório público, que qualquer pessoa
  pode conferir. Por enquanto os dois recebem as mesmas atualizações.
- Transmitindo ou assistindo, ele não atualiza sozinho (a atualização fecha o app); se você clicar
  em "Atualizar agora" nessa hora, ele pergunta antes.
- A pasta ffmpeg e as suas escolhas continuam como estavam.
- Algumas atualizações são obrigatórias: com os avisos silenciados, o sino mostra um ponto para lembrar.
- Se a versão nova quebrar ao abrir, o Streemu volta sozinho para a anterior e avisa que a nova
  não abriu; ele só tenta a mesma versão de novo depois de 24 horas. Se mesmo assim não abrir,
  abra o "Streemu.old.exe" que fica na pasta (é a anterior) e mande o relatório no grupo.

ENVIAR ARQUIVO
- "Enviar arquivo", na barra lateral (ou no menu da foto de um amigo): escolha o amigo e os arquivos e
  clique em "Enviar arquivos". O amigo aceita ou recusa; se a conexão cair, o envio retoma de onde parou.
  A aba "Histórico" mostra o que você mandou e recebeu.

NOVIDADES E TEMA
- "Novidades", na barra lateral, mostra o que mudou em cada versão. Depois de uma atualização ele ganha o
  selo "NOVO" até você abrir. Também em Configurações > Sistema > "Ver novidades".
- O botão de tema, na barra lateral, troca entre o tema escuro e o claro.
- Quando você transmite, assiste ou está no Cinema, um selo no botão do Streemu na barra de tarefas do
  Windows mostra isso.

FILME
- "Filme", na barra lateral: assistir um arquivo de vídeo junto com os amigos, sincronizado.
  Quem não tem o arquivo pode baixar do anfitrião ou assistir pela transmissão.

COMO USAR, DO ZERO
1. Instale o Streemu e abra.
2. Entre na sua conta (o app abre o navegador; no fim digite o código de 6 dígitos).
3. Crie um grupo ou entre num por convite (link ou código que alguém do grupo te mandou). Só se entra em grupo por convite.
4. Veja quem está ao vivo na barra lateral e clique para assistir pela sala do grupo.
Não há mais "código do amigo" nem senha do grupo: tudo passa pela conta e pelo convite.

PROBLEMA?
- Viu um bug (travou, áudio estourou, imagem ruim)? Clique em "Marcar problema" (a bandeira no pé
  da barra lateral, acima de Configurações), aperte Ctrl+Alt+B (funciona com o jogo na frente) ou use a
  bandeja. Isso marca a hora exata e manda o diagnóstico na hora; não precisa copiar nada.
- Diagnóstico (Configurações > Diagnóstico). Ele tem três estados:
  - **Ligado** (padrão, interruptor "Enviar diagnóstico"): vai para a equipe do Streemu o log do app,
    os relatórios, os dados do PC (processador, placa de vídeo e driver, memória, Windows, tela, áudio
    e rede) e as métricas das lives, com o seu nome no app e no Discord. Sem IP, sem senhas, sem o
    nome do seu usuário do Windows.
  - **Anônimo** (interruptor "Enviar diagnóstico anônimo", que só aparece com o de cima desligado):
    sobe o mesmo, mas sem o seu nome, o seu Discord nem o nome dos amigos (trocados por "pessoa-1",
    "pessoa-2"...) e sem a nota do Marcar problema. Anônimo não é anonimato completo: o jogo, o
    horário e o hardware ainda podem te reconhecer.
  - **Desligado** (os dois interruptores desligados): nenhum log, dado do PC nem série sai do PC. Só
    sobe algo se você marcar um problema e apertar "Enviar só isto" depois de ver o que vai. Quem
    tinha desligado numa versão antiga continua desligado.
- O que nunca desliga (camada essencial): a sua conta, os grupos, a moderação e a contagem de uso (o
  app abriu, uma live aconteceu, algo grave falhou). A contagem não guarda quem foi: o servidor soma
  1 no dia e descarta o pedido.
- A série segundo a segundo da live fica 7 dias só no seu PC. Ela sobe só se você marcar um problema,
  se o app tiver uma falha grave, se a imagem travar forte por alguns minutos ou se um amigo da mesma
  live marcar um problema; o app avisa quando envia. A série do player de quem assiste (quadros
  perdidos e taxa do monitor) é a exceção: sobe junto com o diagnóstico normal, no Ligado e no Anônimo
  (com "só enviar a série quando eu marcar" ela espera a marcação).
- Cifrado: o log, o histórico e o que o diagnóstico guarda no seu PC só a sua conta do Windows abre.
  O que sobe sai do app cifrado, e só a equipe do Streemu abre, com uma chave que não fica no servidor.
- Prazos: no servidor, logs, métricas e relatórios ficam 120 dias; o perfil do PC e os nomes, 180 dias
  depois do último diagnóstico que o seu PC mandou (no Desligado só sai a camada essencial, que não
  conta). No seu PC, o log fica 30 dias, a série 7 dias e o histórico do que foi
  enviado 30 dias.
- Códigos do aparelho: o diagnóstico reconhece o PC por um resumo (hash) do identificador do Windows,
  e não pelo nome. O login da conta manda resumos do PC e da placa-mãe misturados com uma chave do
  servidor, só para a moderação poder bloquear um aparelho banido; eles ficam enquanto o bloqueio valer.
  No Anônimo vai outro código, que não liga ao PC, e o da placa-mãe não vai.
- Recado para a Mumu: leva o texto, a versão do app e, só se você marcar a caixa, a sua conta. Nunca
  IP, nome do PC nem hardware. Fica 365 dias, só a equipe lê, e não depende do diagnóstico. Apagar a
  conta apaga os recados assinados.
- A equipe usa ferramentas de IA para ler o diagnóstico técnico, sem o seu nome; elas não treinam com
  os seus dados e não decidem nada sobre você.
- "Ver o que é enviado" mostra o que sobe e o que fica no PC; o histórico de 30 dias abre ou apaga
  cada envio. Para apagar tudo do servidor, peça à equipe do Streemu no grupo: em até 5 dias úteis.
- O botão "Sobre o diagnóstico" explica tudo (o que vai, por que podemos, quem vê, por quanto tempo,
  onde fica, o que a IA lê e como apagar). Ele também lembra que, na conexão direta, o amigo recebe o
  IP do seu PC, e que o Discord mostra que você está ao vivo e o jogo. A mesma página aparece no
  instalador, e a política completa está em https://www.streemu.com.br/privacidade.
- Logo acima da bandeira fica o sinal do diagnóstico: ✓ verde = tudo o que o app gravou já chegou
  ao servidor; ✕ vermelho = não está chegando (passe o mouse para ver o motivo; nada se perde, ele
  tenta de novo sozinho); ○ cinza = desligado ou começando.
- "Copiar relatório" (Configurações > Diagnóstico) e cole no Discord ou numa issue do GitHub.
- "Abrir pasta de logs" mostra os logs de cada sessão.
- "Firewall do Windows..." mostra se o Firewall está bloqueando o app e, se estiver, oferece
  liberar sozinho (o Windows pede permissão de administrador uma vez). O instalador já libera
  na instalação se a caixa "Liberar o Streemu no Firewall" ficar marcada.
- Testes sem abrir a tela (o resultado vai num .txt ao lado do .exe):
  "Streemu.exe --relay-check" (relay do grupo), "Streemu.exe --discord-check" (Discord)
  e, com o jogo aberto, "Streemu.exe --capture-test" (captura, ~1 min).

Créditos: ffmpeg/ffplay (https://ffmpeg.org, build de https://www.gyan.dev/ffmpeg/builds/, GPL),
NAudio (MIT).
