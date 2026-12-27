[CmdletBinding()]
param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'dist' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('headscale-gui-build-' + [guid]::NewGuid())
$publish = Join-Path $work 'publish'
$archive = Join-Path $work 'payload.tar.gz'
$name = 'HeadscaleGUI-AlmaLinux10.bundle'

try {
    [void][IO.Directory]::CreateDirectory($work)
    & dotnet publish (Join-Path $repo 'src/HeadscaleGui') -c Release --self-contained false -p:UseAppHost=false -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao publicar o painel.' }

    $deploy = Join-Path $publish 'deploy'
    [void][IO.Directory]::CreateDirectory($deploy)
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'infisical.py') -Destination $deploy
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $publish 'LICENSE')
    Push-Location $work
    try { & tar -czf payload.tar.gz -C publish . } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao empacotar o painel.' }

    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $header = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'almalinux-installer.sh'))
    $header = $header.Replace('__PAYLOAD_SHA256__', $hash).Replace("`r`n", "`n").TrimEnd() + "`n"

    $folder = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
    $bundle = Join-Path $folder.FullName $name
    $staged = Join-Path $folder.FullName ('.headscale-' + [guid]::NewGuid())
    try {
        $output = [IO.File]::Open($staged, [IO.FileMode]::CreateNew)
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes($header)
            $output.Write($bytes, 0, $bytes.Length)
            $inputArchive = [IO.File]::OpenRead($archive)
            try { $inputArchive.CopyTo($output) } finally { $inputArchive.Dispose() }
        } finally { $output.Dispose() }

        Move-Item -LiteralPath $staged -Destination $bundle -Force
        $hash = (Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText("$bundle.sha256", "$hash  $name`n")
        Write-Output $bundle
    } finally {
        if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged }
    }
} finally {
    if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive }
    if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work }
}
