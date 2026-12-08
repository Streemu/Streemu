<#
  Carimbo do codigo que vai no exe entregue (spec 004; interface web, spec 048 D4).

  Imprime um SHA-256 (64 hex minusculos) calculado so sobre o que ENTRA no exe: a arvore do git de app/Streemu e os ids dos
  insumos de web/ que o Streemu.csproj embute (src, public, package.json, package-lock.json, tsconfig.json, gerar-novidades.mjs). O app
  oferece a atualizacao quando esse carimbo muda, entao:
    - mudanca so em web/testes, web/LEIA-ME.md ou nos .mjs de comparar/servir NAO muda o carimbo (nao entra no exe: entregar
      seria uma entrega falsa, o exe novo seria igual ao antigo);
    - mudanca em web/src, web/public, web/tsconfig.json ou no pacote npm MUDA o carimbo (muda o exe).
  O MESMO valor sai nos tres lugares que o gravam: o Streemu.csproj (BuildInfo.Tree), o build-main.yml e o publico/.github/workflows/atualizacao.yml.
  Se um caminho de web/ nao existe no ref (copia do codigo sem web/), entra o marcador "-" e o resultado continua determinista.
  Sem git (ou ref/app/Streemu inexistente) sai com codigo 1 e sem nenhuma saida; o csproj deixa o carimbo vazio e o app dev nao se atualiza.

  Uso: scripts/arvore-da-entrega.ps1 [-Ref HEAD] [-Raiz <pasta do repositorio>]
#>
[CmdletBinding()]
param(
    [string]$Ref = 'HEAD',
    [string]$Raiz = ''
)

$ErrorActionPreference = 'Continue'

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { exit 1 }

if (-not $Raiz) {
    $Raiz = "$(& git -C $PSScriptRoot rev-parse --show-toplevel 2>$null)".Trim()
    if (-not $Raiz) { $Raiz = "$(& git rev-parse --show-toplevel 2>$null)".Trim() }
}
if (-not $Raiz) { exit 1 }

function Get-Oid([string]$caminho, [bool]$obrigatorio) {
    $o = "$(& git -C $Raiz rev-parse --verify --quiet "${Ref}:$caminho" 2>$null)".Trim()
    if ($LASTEXITCODE -ne 0 -or $o -notmatch '^[0-9a-f]{40,64}$') {
        if ($obrigatorio) { exit 1 }
        return '-'
    }
    return $o
}

$linhas = New-Object System.Collections.Generic.List[string]
$linhas.Add('app/Streemu=' + (Get-Oid 'app/Streemu' $true))
foreach ($c in 'web/src', 'web/public', 'web/package.json', 'web/package-lock.json', 'web/tsconfig.json', 'web/gerar-novidades.mjs') {
    $linhas.Add("$c=" + (Get-Oid $c $false))
}

$texto = ($linhas -join "`n") + "`n"
$sha = [Security.Cryptography.SHA256]::Create()
try { $hash = $sha.ComputeHash((New-Object Text.UTF8Encoding($false)).GetBytes($texto)) } finally { $sha.Dispose() }
Write-Output (($hash | ForEach-Object { $_.ToString('x2') }) -join '')
exit 0
