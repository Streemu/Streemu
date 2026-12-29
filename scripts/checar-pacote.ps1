<#
  Trava do build (spec 046, secao 3): confere o pacote de atualizacao ANTES de publicar. So ASCII: o PowerShell 5.1 le .ps1 sem BOM como ANSI.
    1. a pasta do publish so tem o que o zip leva (Streemu.exe, LEIA-ME.txt, diagnostico\diag-entrada.ps1, Licencas\*; com -Completo, tambem ffmpeg\*):
       qualquer outro arquivo (uma DLL solta, por exemplo) seria descartado sem aviso pela atualizacao e o app novo nao abriria nos PCs do grupo;
    2. o zip tem exatamente esses arquivos (dentro de uma pasta raiz Streemu-<versao>\);
    3. o Streemu.exe do zip, extraido numa pasta vazia, abre sozinho: roda --checar-abertura com STREEMU_TEST_DIR numa pasta temporaria, sem janela,
       teto de 120 s. Saida diferente de 0, ou passar do teto, falha o build;
    4. o Streemu.exe do zip nao esta marcado para usar o CET (CETCompat=false no csproj): marcado, ele nao abre num Windows 10 sem atualizacoes com
       processador que tem CET, e o passo 3 nao pega isso porque o PC do build esta atualizado (docs/DESCOBERTAS.md, 2026-12-29).
  Uso: scripts/checar-pacote.ps1 -Zip dist\Streemu-X-atualizacao.zip -Publicado dist\Streemu-X [-Completo]
  Sai com excecao (build-release.ps1 para) na primeira falha, dizendo o que fazer.
#>
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$Publicado, [switch]$Completo)

$ErrorActionPreference = 'Stop'
$esperado = @('Streemu.exe', 'LEIA-ME.txt', 'diagnostico/diag-entrada.ps1')
# Licencas/<arquivo> vem de app/Streemu/Licencas (o texto da licenca de terceiros que o zip precisa levar, plano 045 B6): a lista nasce da pasta para nao esquecer um arquivo novo
$licencas = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '..\app\Streemu\Licencas') -File | ForEach-Object { 'Licencas/' + $_.Name })
$esperado = @($esperado) + $licencas

# o tar do Windows (bsdtar): o tar do Git for Windows nao entende "C:\..."
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
if (-not (Test-Path -LiteralPath $tar)) { $tar = 'tar.exe' }

function Normalizar([string]$s) { ($s -replace '\\', '/').Trim('/') }

# O exe pede o CET? E o bit 0 da entrada de debug do tipo 20 (IMAGE_DEBUG_TYPE_EX_DLLCHARACTERISTICS) do cabecalho PE de 64 bits. Cabecalho estranho = excecao, nunca "nao pede".
function PedeCet([string]$caminho) {
    $f = [IO.File]::OpenRead($caminho); $r = New-Object IO.BinaryReader($f)
    try {
        $f.Position = 0x3C; $pe = $r.ReadUInt32()
        $f.Position = $pe; if ($r.ReadUInt32() -ne 0x4550) { throw "checar-pacote: $caminho nao e um exe do Windows." }
        $f.Position = $pe + 6; $secoes = $r.ReadUInt16()
        $f.Position = $pe + 20; $tamOpcional = $r.ReadUInt16()
        $opcional = $pe + 24
        $f.Position = $opcional; if ($r.ReadUInt16() -ne 0x20B) { throw "checar-pacote: $caminho nao e um exe de 64 bits." }
        $f.Position = $opcional + 112 + 6 * 8; $rva = $r.ReadUInt32(); $tam = $r.ReadUInt32()
        if ($rva -eq 0) { return $false }
        $dir = $null
        for ($i = 0; $i -lt $secoes; $i++) {
            $f.Position = $opcional + $tamOpcional + $i * 40 + 12
            $va = $r.ReadUInt32(); $tamBruto = $r.ReadUInt32(); $bruto = $r.ReadUInt32()
            if ($rva -ge $va -and $rva -lt $va + $tamBruto) { $dir = $rva - $va + $bruto }
        }
        if ($null -eq $dir) { throw "checar-pacote: nao achei a tabela de debug de $caminho." }
        for ($i = 0; $i -lt [Math]::Floor($tam / 28); $i++) {
            $f.Position = $dir + $i * 28 + 12
            $tipo = $r.ReadUInt32(); $null = $r.ReadUInt32(); $null = $r.ReadUInt32(); $onde = $r.ReadUInt32()
            if ($tipo -eq 20) { $f.Position = $onde; return ($r.ReadUInt32() -band 1) -ne 0 }
        }
        return $false
    }
    finally { $r.Dispose() }
}

# 1. publish
$pub = (Resolve-Path -LiteralPath $Publicado).Path
$achados = @(Get-ChildItem -LiteralPath $pub -Recurse -File | ForEach-Object { Normalizar $_.FullName.Substring($pub.Length) })
# .xml e .pdb nao sao carregados: o pacote do WebView2 deixa Microsoft.Web.WebView2.*.xml (so a documentacao dele) ao lado do exe, e isso nunca foi problema
$extras = @($achados | Where-Object { ($esperado -notcontains $_) -and -not ($Completo -and $_ -like 'ffmpeg/*') -and $_ -notmatch '^[^/]+\.(xml|pdb)$' })
if ($extras.Count -gt 0) {
    throw "checar-pacote: a pasta do publish tem arquivo que o zip de atualizacao NAO leva: $($extras -join ', '). O app novo pode depender dele e nao abrir nos PCs. Embuta a parte no exe (PublishSingleFile) ou leve o arquivo no zip e na troca (Updater.ApplyAndRestart)."
}
$faltam = @($esperado | Where-Object { $achados -notcontains $_ })
if ($faltam.Count -gt 0) { throw "checar-pacote: faltam no publish: $($faltam -join ', ')." }

# 2. zip
$lista = @(& $tar -tf $Zip | ForEach-Object { Normalizar $_ } | Where-Object { $_ })
if ($LASTEXITCODE -ne 0) { throw "checar-pacote: o tar nao leu o zip $Zip." }
$arquivosZip = @($lista | ForEach-Object { $partes = $_ -split '/', 2; if ($partes.Count -eq 2) { $partes[1] } else { $null } } | Where-Object { $_ } | Where-Object { $_ -ne 'diagnostico' -and $_ -ne 'Licencas' })
$sobram = @($arquivosZip | Where-Object { $esperado -notcontains $_ })
$faltaZip = @($esperado | Where-Object { $arquivosZip -notcontains $_ })
if ($sobram.Count -gt 0 -or $faltaZip.Count -gt 0) {
    throw "checar-pacote: o zip de atualizacao nao tem exatamente o esperado. Sobram: [$($sobram -join ', ')]. Faltam: [$($faltaZip -join ', ')]."
}

# 3. o exe do zip abre
$tmp = Join-Path $env:TEMP ("checar-pacote-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force (Join-Path $tmp 'extraido'), (Join-Path $tmp 'estado') | Out-Null
$antesTest = $env:STREEMU_TEST_DIR; $antesNoState = $env:STREEMU_NOSTATE
try {
    & $tar -xf $Zip -C (Join-Path $tmp 'extraido')
    if ($LASTEXITCODE -ne 0) { throw "checar-pacote: o tar nao extraiu o zip." }
    $exe = Get-ChildItem -LiteralPath (Join-Path $tmp 'extraido') -Recurse -Filter 'Streemu.exe' | Select-Object -First 1
    if (-not $exe) { throw 'checar-pacote: o zip nao tem Streemu.exe.' }
    if (PedeCet $exe.FullName) {
        throw 'checar-pacote: o Streemu.exe do zip esta marcado para usar o CET e NAO abre num Windows 10 sem atualizacoes. Confira o <CETCompat>false</CETCompat> do app/Streemu/Streemu.csproj.'
    }
    $env:STREEMU_TEST_DIR = Join-Path $tmp 'estado'
    $env:STREEMU_NOSTATE = '1'
    $cron = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $exe.FullName -ArgumentList '--checar-abertura' -WindowStyle Hidden -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit(120000)) {
        try { $p.Kill() } catch { }
        throw 'checar-pacote: o Streemu.exe do zip nao terminou o --checar-abertura em 120 s (matei o processo).'
    }
    $cron.Stop()
    $txt = Join-Path $env:STREEMU_TEST_DIR 'checar-abertura.txt'
    $linha = if (Test-Path -LiteralPath $txt) { ([IO.File]::ReadAllText($txt, [Text.Encoding]::UTF8)).Trim() } else { '(sem checar-abertura.txt)' }
    if ($p.ExitCode -ne 0) {
        throw "checar-pacote: o Streemu.exe do zip NAO abre (--checar-abertura saiu com $($p.ExitCode)): $linha"
    }
    Write-Host ("checar-pacote OK: {0} ({1:N1} s)" -f $linha, $cron.Elapsed.TotalSeconds) -ForegroundColor Green
}
finally {
    $env:STREEMU_TEST_DIR = $antesTest; $env:STREEMU_NOSTATE = $antesNoState
    if (-not $antesTest) { Remove-Item Env:\STREEMU_TEST_DIR -ErrorAction SilentlyContinue }
    if (-not $antesNoState) { Remove-Item Env:\STREEMU_NOSTATE -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
