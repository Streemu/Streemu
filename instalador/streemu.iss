; Instalador do Streemu (Inno Setup 6). Quem gera é o scripts/build-release.ps1, que passa:
;   /DVersao=0.2.5  /DOrigem=<pasta dist\Streemu-X.Y.Z pronta>  /DSaida=<pasta dist>
; Instala por usuário (sem administrador) em %LOCALAPPDATA%\Programs\Streemu: a pasta precisa ser gravável para a
; atualização automática (spec 004) trocar o exe.
; O estado (%LOCALAPPDATA%\Streemu) não é tocado.
; O instalador não leva grupo.json (spec 022): o app tem o endereço do servidor embutido e não usa senha.
; No fim da instalação o instalador roda "Streemu.exe --atualizar" (sem janela): o app traz a última versão da main para a pasta instalada
; (spec 004, seção 7). Por isso um instalador antigo também instala a versão mais nova; sem internet isso falha em silêncio e o app
; se atualiza sozinho na primeira abertura.
; Arte do assistente: a Mumu jogando, reduzida por instalador/arte/gerar-arte.ps1 (tamanhos por DPI explicados lá).

#ifndef Versao
  #define Versao "0.0.0"
#endif
#ifndef Origem
  #error Passe /DOrigem=<pasta da release> (o build-release.ps1 faz isso)
#endif
#ifndef Saida
  #define Saida "..\dist"
#endif

#define Nome "Streemu"
#define Exe "Streemu.exe"
; mesmo valor que o app grava em "Iniciar com o Windows" (Util/StartWithWindows.cs): app e instalador veem a mesma escolha
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
#define RunValor "Streemu"
#define DiscordAppId "1568336028157218906"
; servidor que recebe o "Enviar para a equipe" do relatório de falha (o mesmo do app: Net/RelayConfig.cs, UrlPadrao); os testes passam /DServidor=<Worker local>
#ifndef Servidor
  #define Servidor "https://streemu-relay.streemu.workers.dev"
#endif
#define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\{4A4DCC89-4B0D-462F-88DB-30FDC59451D3}_is1"

[Setup]
; AppId fixo do Streemu: é ele que faz um instalador novo atualizar a instalação existente em vez de criar outra
AppId={{4A4DCC89-4B0D-462F-88DB-30FDC59451D3}
AppName={#Nome}
AppVersion={#Versao}
AppVerName={#Nome} {#Versao}
AppPublisher={#Nome} (grupo de amigos)
DefaultDirName={localappdata}\Programs\{#Nome}
; ao atualizar, o Inno reaproveita a pasta da instalação anterior
UsePreviousAppDir=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
; O Streemu precisa do Windows 10 2004 (build 19041) ou mais novo, 64 bits. Quem confere é o InitializeSetup (no [Code]), e não
; MinVersion/ArchitecturesAllowed: com eles o Inno só mostra "não suporta a versão do Windows" e fecha, sem dizer o que fazer e sem
; nada para a pessoa mandar ao suporte. O Setup é de 32 bits, então abre até num Windows de 32 bits e consegue montar o relatório.
ArchitecturesInstallIn64BitMode=x64compatible
; log em %TEMP% ("Setup Log AAAA-MM-DD #NNN.txt"): o relatório de falha diz onde ele está e traz o fim dele
SetupLogging=yes
OutputDir={#Saida}
OutputBaseFilename={#Nome}-{#Versao}-instalador
SetupIconFile=..\app\Streemu\streemu.ico
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Nome}
Compression=lzma2/ultra64
SolidCompression=yes
#if Ver >= EncodeVer(6, 6, 0)
; claro ou escuro conforme o Windows (o app é escuro; quem usa o Windows escuro vê o instalador escuro também)
WizardStyle=modern dynamic
#else
WizardStyle=modern
#endif
#if Ver >= EncodeVer(6, 5, 2)
; a Mumu jogando nas páginas de boas-vindas e de fim, e o rosto dela no canto das outras páginas. PNG com transparência
; (Inno Setup 6.5.2 ou mais novo); o Setup escolhe o tamanho que combina com o DPI do PC.
WizardImageFile=arte\mumu-lateral-202.png,arte\mumu-lateral-269.png,arte\mumu-lateral-336.png,arte\mumu-lateral-430.png,arte\mumu-lateral-534.png
WizardSmallImageFile=arte\mumu-canto-58.png,arte\mumu-canto-77.png,arte\mumu-canto-97.png,arte\mumu-canto-124.png,arte\mumu-canto-159.png
; lilás bem claro atrás da Mumu (o AccentSoft do app, clareado); no escuro, o fundo da janela do app (Theme.Surface)
WizardImageBackColor=#EEE9FC
#if Ver >= EncodeVer(6, 6, 0)
WizardImageBackColorDynamicDark=#2A2640
#endif
#else
  #pragma message "Inno Setup anterior ao 6.5.2: o instalador sai sem a Mumu (PNG). Atualize com: winget upgrade JRSoftware.InnoSetup"
#endif
; página "Privacidade e diagnóstico" antes de instalar (spec 018, D7). O texto é o mesmo do app: o build-release.ps1 o tira do próprio exe
; (Streemu.exe --exportar-privacidade) e passa /DPrivacidade=<arquivo>. Sem ele, o instalador sai sem a página.
#ifdef Privacidade
InfoBeforeFile={#Privacidade}
#else
  #pragma message "Sem /DPrivacidade: o instalador sai sem a página de privacidade (use o scripts/build-release.ps1)"
#endif
; fecha o app (e o ffmpeg/ffplay dele) antes de trocar os arquivos; o app sai de verdade no fim de sessão
CloseApplications=yes
CloseApplicationsFilter={#Exe},ffmpeg.exe,ffplay.exe
RestartApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Messages]
WelcomeLabel2=Isto instala o [name/ver] neste PC, só para o seu usuário (não precisa de administrador).%n%nA Mumu já pegou o controle. Clique em Avançar.
WizardInfoBefore=Privacidade e diagnóstico
InfoBeforeLabel=O que o Streemu envia, para quê, quem vê e como desligar.
InfoBeforeClickLabel=Dá para ler de novo no app, em Configurações > Diagnóstico > "Sobre o diagnóstico". Clique em Avançar para continuar.

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"
Name: "inicio"; Description: "Iniciar o {#Nome} com o Windows (fica na bandeja, perto do relógio)"; GroupDescription: "Ao ligar o PC:"
Name: "firewall"; Description: "Liberar o {#Nome} no Firewall do Windows (o Windows pede permissão de administrador uma vez)"; GroupDescription: "Rede:"
Name: "webview2"; Description: "Instalar o WebView2, componente gratuito da Microsoft (a interface nova precisa dele)"; GroupDescription: "Falta neste PC:"; Check: FaltaWebView2

[Files]
Source: "{#Origem}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Nome}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#Nome}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#RunValor}"; ValueData: """{app}\{#Exe}"" --inicio"; Tasks: inicio; Flags: uninsdeletevalue

[Run]
; Check: AppAbre confere, antes da primeira entrada, se o app recém-copiado abre neste PC (no [Code]). Se não abre, nenhuma destas roda e o relatório de falha aparece.
; O código de saída de --instalar-webview2 e --atualizar não serve de sinal: eles também falham sem internet.
; quem baixa da Microsoft, confere a assinatura e instala é o próprio app (Ui/Web/InstaladorDoWebView2.cs); se falhar, a instalação segue e o app oferece de novo
Filename: "{app}\{#Exe}"; Parameters: "--instalar-webview2"; StatusMsg: "Instalando o WebView2, da Microsoft (pode levar alguns minutos)..."; Flags: runhidden waituntilterminated; Tasks: webview2; Check: AppAbre
Filename: "{app}\{#Exe}"; Parameters: "--atualizar"; StatusMsg: "Trazendo a versão mais nova do {#Nome} (sem internet, ele se atualiza sozinho ao abrir)..."; Flags: runhidden waituntilterminated; Check: AppAbre
Filename: "{app}\{#Exe}"; Description: "Abrir o {#Nome} agora"; Flags: nowait postinstall skipifsilent; Check: AppAbre

[UninstallDelete]
; o que o app cria ao lado do exe (relay-check.txt, discord-check.txt, exe antigo da atualização)
Type: filesandordirs; Name: "{app}"

[Code]
{ O WebView2 Runtime existe? As chaves da documentação da Microsoft (por PC e por usuário); vazio ou 0.0.0.0 = não instalado. }
function VersaoWebView2(const Raiz: Integer; const Chave: String): Boolean;
var
  V: String;
begin
  Result := RegQueryStringValue(Raiz, Chave + '\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0');
end;

function FaltaWebView2(): Boolean;
begin
  Result := not (VersaoWebView2(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients')
    or VersaoWebView2(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients')
    or VersaoWebView2(HKCU, 'Software\Microsoft\EdgeUpdate\Clients'));
end;

{ Na desinstalação, apaga do registro o que o próprio app grava (Run, streemu://, discord-<id>://), mas só quando
  aponta para ESTA pasta: um Streemu de zip em outra pasta continua funcionando. }
function PointsHere(const Value: String): Boolean;
begin
  Result := Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0;
end;

procedure CleanKey(const Key: String);
var
  Cmd: String;
begin
  if RegQueryStringValue(HKCU, Key + '\shell\open\command', '', Cmd) and PointsHere(Cmd) then
    RegDeleteKeyIncludingSubkeys(HKCU, Key);
end;

{ Mesmo comando do app (FirewallCheck.AllowThisApp): apaga as regras antigas deste exe (bloqueio vence permissão) e cria
  a de entrada. Sem isso, a primeira abertura da pasta instalada mostrava o aviso do Windows e o app acusava bloqueio.
  Recusar o UAC não é erro: o app oferece liberar depois pelo botão "Firewall do Windows...".
  A regra se chama Streemu, o mesmo nome que o app cria e procura (`FirewallCheck`). }
procedure AllowFirewall();
var
  Exe, Params: String;
  Code: Integer;
begin
  Exe := ExpandConstant('{app}\{#Exe}');
  Params := '/s /c "netsh advfirewall firewall delete rule name=all program="' + Exe + '" & ' +
            'netsh advfirewall firewall add rule name="Streemu" dir=in action=allow program="' + Exe + '" enable=yes profile=any"';
  if ShellExec('runas', ExpandConstant('{sys}\cmd.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Log('Firewall: liberado (codigo ' + IntToStr(Code) + ')')
  else
    Log('Firewall: nao liberado (' + SysErrorMessage(Code) + ')');
end;

{ ---------- Relatório de falha ----------
  Quando o PC não serve (Windows anterior ao 10 2004, ou sem x64), a instalação para no meio ou o app copiado não abre, o
  instalador mostra o que aconteceu e um relatório pronto para a pessoa mandar à equipe ou ao amigo que passou o Streemu:
  - Enviar para a equipe: POST {#Servidor}/telemetria/instalador (relay/telemetria.js), só com os campos do relatório. Só sai
    quando a pessoa clica: nada é enviado sozinho. O servidor confere cada campo, filtra o log e não guarda IP.
  - Copiar (cola no WhatsApp/Discord) e Salvar (arquivo .txt na Área de Trabalho), para quem prefere mandar por conta própria
    ou está sem internet.
  O relatório não leva o nome do usuário do Windows (trocado por <usuario> nos caminhos), seguindo o que o app promete no README.
  Em modo silencioso (/SILENT, /VERYSILENT) a janela não aparece e nada é enviado: o relatório vai só para o log. }
const
  BuildMinimo = 19041;
  WM_COPY = $0301;
  EM_SETSEL = $00B1;
  LinhasDoLog = 40;
  { o servidor recusa corpo acima de 8 KB: o log vai cortado (do começo) até o JSON caber com folga }
  JsonMax = 7000;

var
  RelatorioMemo: TNewMemo;
  BotaoEnviar, BotaoCopiar, BotaoSalvar: TNewButton;
  { o que vai para o servidor, guardado quando o relatório é montado }
  EnvioMotivo, EnvioLog: String;
  Instalando, Concluido, Cancelado: Boolean;
  { resultado do AppAbre: conferido uma vez só; FalhaAoAbrir vazio = abre }
  AberturaConferida: Boolean;
  FalhaAoAbrir: String;

function RaizWinNT(): Integer;
begin
  if IsWin64 then Result := HKLM64 else Result := HKLM;
end;

function LerWinNT(const Nome: String): String;
begin
  if not RegQueryStringValue(RaizWinNT(), 'SOFTWARE\Microsoft\Windows NT\CurrentVersion', Nome, Result) then
    Result := '';
end;

{ "Windows 10 Pro 1909", "Windows 11 Home 24H2": nome e versão, sem build }
function NomeDoWindows(): String;
var
  V: TWindowsVersion;
  Versao: String;
begin
  GetWindowsVersionEx(V);
  Result := LerWinNT('ProductName');
  if Result = '' then Result := 'Windows';
  { o registro continua dizendo "Windows 10" no 11 (mesma correção do app em Telemetria/Perfil.cs) }
  if V.Build >= 22000 then StringChangeEx(Result, 'Windows 10', 'Windows 11', True);
  { DisplayVersion ("22H2") só existe a partir do 20H2; antes o nome era ReleaseId ("1909") }
  Versao := LerWinNT('DisplayVersion');
  if Versao = '' then Versao := LerWinNT('ReleaseId');
  if Versao <> '' then Result := Result + ' ' + Versao;
end;

{ o "número de revisão" depois do build (10.0.19045.5737); -1 quando o registro não tem }
function UbrDoWindows(): Integer;
var
  Ubr: Cardinal;
begin
  if RegQueryDWordValue(RaizWinNT(), 'SOFTWARE\Microsoft\Windows NT\CurrentVersion', 'UBR', Ubr) then Result := Ubr
  else Result := -1;
end;

function DescreverWindows(): String;
var
  V: TWindowsVersion;
begin
  GetWindowsVersionEx(V);
  Result := NomeDoWindows() + ' (build ' + IntToStr(V.Major) + '.' + IntToStr(V.Minor) + '.' + IntToStr(V.Build);
  if UbrDoWindows() >= 0 then Result := Result + '.' + IntToStr(UbrDoWindows());
  Result := Result + ')';
  if V.ServicePackMajor > 0 then Result := Result + ' SP' + IntToStr(V.ServicePackMajor);
end;

{ x86, x64, arm64 ou desconhecida: os valores que o servidor aceita }
function Arquitetura(): String;
begin
  case ProcessorArchitecture of
    paX86: Result := 'x86';
    paX64: Result := 'x64';
    paArm64: Result := 'arm64';
  else
    Result := 'desconhecida';
  end;
end;

function DescreverSistema(): String;
begin
  case ProcessorArchitecture of
    paX86: Result := '32 bits (x86)';
    paX64: Result := '64 bits (x64)';
    paArm64: Result := 'ARM64';
  else
    Result := 'arquitetura desconhecida';
  end;
  if IsX64Compatible then Result := Result + ', roda programas x64'
  else Result := Result + ', não roda programas x64';
end;

function Idioma(): String;
begin
  Result := Lowercase(Format('%.4x', [GetUILanguage]));
end;

function SemUsuario(const Texto: String): String;
var
  U: String;
begin
  Result := Texto;
  U := GetUserNameString;
  if U <> '' then StringChangeEx(Result, '\' + U + '\', '\<usuario>\', True);
end;

function FimDoLog(): String;
var
  Linhas: TArrayOfString;
  I, De: Integer;
  Arq: String;
begin
  Result := '';
  Arq := ExpandConstant('{log}');
  if (Arq = '') or not LoadStringsFromLockedFile(Arq, Linhas) then
  begin
    Result := '(não consegui ler o log)' + #13#10;
    exit;
  end;
  De := GetArrayLength(Linhas) - LinhasDoLog;
  if De < 0 then De := 0;
  for I := De to GetArrayLength(Linhas) - 1 do
    Result := Result + Linhas[I] + #13#10;
end;

function MontarRelatorio(const Motivo: String; const ComLog: Boolean): String;
var
  NL: String;
begin
  NL := #13#10;
  Result := '--- Streemu: a instalação não deu certo ---' + NL +
    'Motivo: ' + Motivo + NL +
    'Instalador: {#Nome} {#Versao}' + NL +
    'Windows: ' + DescreverWindows() + NL +
    'Sistema: ' + DescreverSistema() + NL +
    'Idioma do Windows: ' + Idioma() + NL +
    'Quando: ' + GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':') + NL +
    'Log da instalação: ' + ExpandConstant('{log}') + NL;
  EnvioLog := '';
  if ComLog then
  begin
    EnvioLog := SemUsuario(FimDoLog());
    Result := Result + NL + 'Fim do log:' + NL + EnvioLog;
  end;
  Result := SemUsuario(Result);
end;

{ texto JSON só com ASCII: aspas, barra e tudo fora de 32..126 viram escape (ç). Assim o corpo não depende de como o
  WinHTTP converte a string para bytes. }
function JsonTexto(const S: String): String;
var
  I, C: Integer;
begin
  Result := '"';
  for I := 1 to Length(S) do
  begin
    C := Ord(S[I]);
    if (C = 34) or (C = 92) then Result := Result + '\' + S[I]
    else if (C < 32) or (C > 126) then Result := Result + '\u' + Lowercase(Format('%.4x', [C]))
    else Result := Result + S[I];
  end;
  Result := Result + '"';
end;

function JsonDoRelatorio(): String;
var
  V: TWindowsVersion;
  Trecho, X64, Ubr: String;
begin
  GetWindowsVersionEx(V);
  if IsX64Compatible then X64 := 'true' else X64 := 'false';
  if UbrDoWindows() >= 0 then Ubr := IntToStr(UbrDoWindows()) else Ubr := 'null';
  Trecho := EnvioLog;
  repeat
    Result := '{"motivo":' + JsonTexto(EnvioMotivo) +
      ',"instalador":' + JsonTexto('{#Versao}') +
      ',"windows":' + JsonTexto(NomeDoWindows()) +
      ',"build":' + IntToStr(V.Build) + ',"ubr":' + Ubr +
      ',"arquitetura":' + JsonTexto(Arquitetura()) + ',"x64":' + X64 +
      ',"idioma":' + JsonTexto(Idioma());
    if Trecho <> '' then Result := Result + ',"log":' + JsonTexto(Trecho);
    Result := Result + '}';
    { grande demais: fica com o fim do log, que é onde está o erro }
    if Length(Result) > JsonMax then Trecho := Copy(Trecho, Length(Trecho) div 4, Length(Trecho));
  until (Length(Result) <= JsonMax) or (Trecho = '');
end;

procedure EnviarClick(Sender: TObject);
var
  Http: Variant;
  Status: Integer;
begin
  BotaoEnviar.Enabled := False;
  BotaoEnviar.Caption := 'Enviando...';
  Status := 0;
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.Open('POST', '{#Servidor}/telemetria/instalador', False);
    Http.SetRequestHeader('Content-Type', 'application/json');
    Http.SetTimeouts(10000, 10000, 15000, 15000);
    Http.Send(JsonDoRelatorio());
    Status := Http.Status;
  except
    Log('Envio do relatório: ' + GetExceptionMessage);
  end;
  Log('Envio do relatório: HTTP ' + IntToStr(Status));
  if Status = 200 then
    BotaoEnviar.Caption := 'Enviado para a equipe'
  else
  begin
    BotaoEnviar.Caption := 'Tentar enviar de novo';
    BotaoEnviar.Enabled := True;
#ifndef TesteRelatorio
    MsgBox('Não consegui enviar agora (sem internet, ou o servidor não respondeu). Use Copiar ou Salvar e mande para o ' +
      'suporte ou para o amigo que te passou o {#Nome}.', mbError, MB_OK);
#endif
  end;
end;

procedure CopiarClick(Sender: TObject);
begin
  { WM_COPY na caixa de texto: copia como Unicode (acentos certos), sem depender de clip.exe nem do PowerShell }
  SendMessage(RelatorioMemo.Handle, EM_SETSEL, 0, -1);
  SendMessage(RelatorioMemo.Handle, WM_COPY, 0, 0);
  BotaoCopiar.Caption := 'Copiado!';
end;

function ArquivoDoRelatorio(): String;
begin
#ifdef RelatorioEm
  Result := '{#RelatorioEm}';
#else
  Result := ExpandConstant('{userdesktop}\Streemu - erro na instalação.txt');
#endif
end;

procedure SalvarClick(Sender: TObject);
var
  Linhas: TArrayOfString;
begin
  SetArrayLength(Linhas, 1);
  Linhas[0] := RelatorioMemo.Text;
  if SaveStringsToUTF8File(ArquivoDoRelatorio(), Linhas, False) then
    BotaoSalvar.Caption := 'Salvo na Área de Trabalho'
  else
    MsgBox('Não consegui salvar o arquivo. Use o botão Copiar.', mbError, MB_OK);
end;

{ Motivo: o texto que a pessoa lê no relatório. MotivoCodigo: o que vai para o servidor (windows_antigo, sem_x64, parou_no_meio,
  app_nao_abre, separados por vírgula; o servidor descarta motivo que não conhece). }
procedure MostrarRelatorio(const Titulo, Explicacao, Motivo, MotivoCodigo: String; const ComLog: Boolean);
var
  Form: TSetupForm;
  Texto: TNewStaticText;
  Fechar: TNewButton;
  Relatorio: String;
  M: Integer;
begin
  Relatorio := MontarRelatorio(Motivo, ComLog);
  EnvioMotivo := MotivoCodigo;
  Log('Relatório de falha:' + #13#10 + Relatorio);
  if WizardSilent then exit;

  M := ScaleX(12);
  Form := CreateCustomForm(ScaleX(600), ScaleY(400), False, False);
  try
    Form.Caption := Titulo;

    Texto := TNewStaticText.Create(Form);
    Texto.Parent := Form;
    Texto.Left := M;
    Texto.Top := M;
    Texto.Width := Form.ClientWidth - 2 * M;
    Texto.AutoSize := False;
    Texto.WordWrap := True;
    Texto.Height := ScaleY(110);
    Texto.Caption := Explicacao + #13#10#13#10 +
      'Para a gente ajudar, clique em Enviar para a equipe: vai só o relatório abaixo, sem o seu nome. Se preferir mandar ' +
      'você mesmo (ou estiver sem internet), use Copiar e cole na conversa com o suporte ou com o amigo que te passou o ' +
      '{#Nome}, ou Salvar para gerar um arquivo na Área de Trabalho.';

    RelatorioMemo := TNewMemo.Create(Form);
    RelatorioMemo.Parent := Form;
    RelatorioMemo.Left := M;
    RelatorioMemo.Top := Texto.Top + Texto.Height + M;
    RelatorioMemo.Width := Form.ClientWidth - 2 * M;
    RelatorioMemo.Height := Form.ClientHeight - RelatorioMemo.Top - ScaleY(23) - 2 * M;
    RelatorioMemo.ReadOnly := True;
    RelatorioMemo.ScrollBars := ssVertical;
    RelatorioMemo.WordWrap := False;
    RelatorioMemo.Text := Relatorio;

    BotaoEnviar := TNewButton.Create(Form);
    BotaoEnviar.Parent := Form;
    BotaoEnviar.Left := M;
    BotaoEnviar.Top := Form.ClientHeight - ScaleY(23) - M;
    BotaoEnviar.Width := ScaleX(160);
    BotaoEnviar.Height := ScaleY(23);
    BotaoEnviar.Caption := 'Enviar para a equipe';
    BotaoEnviar.OnClick := @EnviarClick;

    BotaoCopiar := TNewButton.Create(Form);
    BotaoCopiar.Parent := Form;
    BotaoCopiar.Left := BotaoEnviar.Left + BotaoEnviar.Width + ScaleX(8);
    BotaoCopiar.Top := BotaoEnviar.Top;
    BotaoCopiar.Width := ScaleX(90);
    BotaoCopiar.Height := ScaleY(23);
    BotaoCopiar.Caption := 'Copiar';
    BotaoCopiar.OnClick := @CopiarClick;

    BotaoSalvar := TNewButton.Create(Form);
    BotaoSalvar.Parent := Form;
    BotaoSalvar.Left := BotaoCopiar.Left + BotaoCopiar.Width + ScaleX(8);
    BotaoSalvar.Top := BotaoEnviar.Top;
    BotaoSalvar.Width := ScaleX(170);
    BotaoSalvar.Height := ScaleY(23);
    BotaoSalvar.Caption := 'Salvar';
    BotaoSalvar.OnClick := @SalvarClick;

    Fechar := TNewButton.Create(Form);
    Fechar.Parent := Form;
    Fechar.Width := ScaleX(90);
    Fechar.Height := ScaleY(23);
    Fechar.Left := Form.ClientWidth - Fechar.Width - M;
    Fechar.Top := BotaoEnviar.Top;
    Fechar.Caption := 'Fechar';
    Fechar.ModalResult := mrCancel;
    Fechar.Cancel := True;

    Form.ActiveControl := BotaoEnviar;
#ifdef TesteRelatorio
    { teste automático (scripts de teste, nunca na release): envia, copia e salva sem clique }
    EnviarClick(nil);
    CopiarClick(nil);
    SalvarClick(nil);
#endif
    Form.ShowModal();
  finally
    Form.Free();
  end;
end;

function InitializeSetup(): Boolean;
var
  V: TWindowsVersion;
  Explicacao, Motivo, Codigo: String;
  VersaoVelha, Sem64: Boolean;
begin
  Result := True;
  GetWindowsVersionEx(V);
  VersaoVelha := (V.Major < 10) or ((V.Major = 10) and (V.Build < BuildMinimo));
  Sem64 := not IsX64Compatible;
#ifdef TesteRelatorio
  VersaoVelha := True;
#endif
  if not (VersaoVelha or Sem64) then exit;

  Explicacao := '';
  Motivo := '';
  Codigo := '';
  if VersaoVelha then
  begin
    Explicacao := 'O {#Nome} precisa do Windows 10 versão 2004 (maio de 2020) ou mais nova, ou do Windows 11. ' +
      'Este PC está com o ' + DescreverWindows() + '. ';
    if V.Major < 10 then
      Explicacao := Explicacao + 'Para usar o {#Nome}, o PC precisa passar para o Windows 10 ou 11.'
    else
      Explicacao := Explicacao + 'Atualize pelo Windows Update (Configurações > Atualização e Segurança > Windows Update) e abra o instalador de novo.';
    Motivo := 'Windows antigo demais (precisa do build ' + IntToStr(BuildMinimo) + ' ou mais novo)';
    Codigo := 'windows_antigo';
  end;
  if Sem64 then
  begin
    if Explicacao <> '' then Explicacao := Explicacao + #13#10#13#10;
    if ProcessorArchitecture = paArm64 then
      Explicacao := Explicacao + 'Este é um Windows 10 em processador ARM, que não roda programas de 64 bits (x64) como o {#Nome}. No Windows 11 ele funciona.'
    else
      Explicacao := Explicacao + 'O {#Nome} só funciona no Windows de 64 bits, e este Windows é de 32 bits. Para conferir: Configurações > Sistema > Sobre > Tipo de sistema.';
    if Motivo <> '' then Motivo := Motivo + '; ';
    Motivo := Motivo + 'Windows sem suporte a programas x64';
    if Codigo <> '' then Codigo := Codigo + ',';
    Codigo := Codigo + 'sem_x64';
  end;
#ifdef TesteRelatorio
  { o teste também manda o trecho do log (o caminho de "parou no meio"), que é o que mais pesa no corpo e tem acentos }
  MostrarRelatorio('{#Nome}: este PC não consegue instalar', Explicacao, Motivo, Codigo + ',parou_no_meio', True);
#else
  MostrarRelatorio('{#Nome}: este PC não consegue instalar', Explicacao, Motivo, Codigo, False);
#endif
  Result := False;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  { quem cancela não teve falha: não mostra relatório no fim }
  Cancelado := True;
end;

procedure DeinitializeSetup();
begin
  if Instalando and not Concluido and not Cancelado then
    MostrarRelatorio('{#Nome}: a instalação parou no meio',
      'A instalação do {#Nome} não terminou e o que foi copiado foi desfeito. Costuma ser antivírus bloqueando a gravação ' +
      'de um arquivo, disco cheio, ou o {#Nome} aberto em outra conta deste PC. Tente de novo; se continuar, mande o relatório.',
      'A instalação parou no meio', 'parou_no_meio', True);
end;

{ O app que acabou de ser copiado abre neste PC? Roda "Streemu.exe --checar-abertura" (sem janela nem rede; não cria o estado.json, então o
  app continua se vendo como instalação nova). Descoberta de 2026-12-29: num Windows 10 22H2 sem atualizações o exe caía antes do Main
  (0x80131506) e o instalador terminava com a tela de sucesso.
  É Check das entradas de [Run], e não ssPostInstall: o Inno processa o [Run] ANTES do ssPostInstall. O Check da primeira entrada roda
  com os arquivos já copiados; as outras usam o resultado guardado. }
function AppAbre(): Boolean;
var
  Codigo, Tentativa: Integer;
  Rodou: Boolean;
begin
  if not AberturaConferida then
  begin
    AberturaConferida := True;
    WizardForm.StatusLabel.Caption := 'Conferindo se o {#Nome} abre neste PC...';
    { o antivírus pode segurar o exe recém-copiado por alguns segundos (5 = acesso negado, 32 e 33 = arquivo em uso): tenta de novo a cada
      2 s, por até 30 s, como o guarda da atualização (Util/GuardaDaAtualizacao.cs). Outro erro, ou exe que rodou e falhou, não se repete. }
    Tentativa := 0;
    repeat
      if Tentativa > 0 then Sleep(2000);
      Tentativa := Tentativa + 1;
      Rodou := Exec(ExpandConstant('{app}\{#Exe}'), '--checar-abertura', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Codigo);
    until Rodou or not ((Codigo = 5) or (Codigo = 32) or (Codigo = 33)) or (Tentativa > 15);
    if Tentativa > 1 then Log('Abertura do app: ' + IntToStr(Tentativa) + ' tentativas (o exe estava preso)');
    if not Rodou then
    begin
      FalhaAoAbrir := 'o Windows não deixou abrir: ' + SysErrorMessage(Codigo);
      { várias mensagens do Windows trazem %1 no lugar do nome do programa }
      StringChangeEx(FalhaAoAbrir, '%1', '{#Exe}', True);
    end
    else if Codigo <> 0 then
      FalhaAoAbrir := 'código ' + Format('0x%.8x', [Codigo]);
    if FalhaAoAbrir = '' then Log('Abertura do app: ok')
    else Log('Abertura do app: falhou (' + FalhaAoAbrir + ')');
  end;
  Result := FalhaAoAbrir = '';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  { sem isto a última página diria que deu certo, logo depois do relatório }
  if (CurPageID = wpFinished) and not AppAbre() then
  begin
    WizardForm.FinishedHeadingLabel.Caption := 'O {#Nome} não abriu neste PC';
    WizardForm.FinishedLabel.Caption := 'Os arquivos foram copiados, mas o {#Nome} ainda não funciona aqui.' + #13#10#13#10 +
      'Atualize o Windows pelo Windows Update, reinicie o PC e abra este instalador de novo.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then Instalando := True;
  if CurStep = ssPostInstall then
  begin
    Concluido := True;
    if not AppAbre() then
      MostrarRelatorio('{#Nome}: o app não abriu neste PC',
        'O {#Nome} foi copiado, mas não abriu neste PC. Costuma ser falta de atualização do Windows. Abra o Windows Update, instale ' +
        'tudo o que aparecer, reinicie o PC e abra este instalador de novo. Se continuar, pode ser o antivírus: mande o relatório.',
        'O app não abre depois de instalado (' + FalhaAoAbrir + ')', 'app_nao_abre', False)
    else if WizardIsTaskSelected('firewall') then
      AllowFirewall();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Cmd: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if RegQueryStringValue(HKCU, '{#RunKey}', '{#RunValor}', Cmd) and PointsHere(Cmd) then
      RegDeleteValue(HKCU, '{#RunKey}', '{#RunValor}');
    CleanKey('Software\Classes\Streemu');
    CleanKey('Software\Classes\discord-{#DiscordAppId}');
  end;
end;
