param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Command,
    [string]$DataDirectory = "",
    [int]$TimeoutMs = 5000
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($DataDirectory)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $containerRoot = Split-Path -Parent $repoRoot
    $containerData = Join-Path $containerRoot '.tmp\echo-ui-test'
    $DataDirectory = if (Test-Path -LiteralPath $containerData) { $containerData } else { Join-Path $repoRoot '.tmp\echo-ui-test' }
}
$normalized = [System.IO.Path]::GetFullPath($DataDirectory).TrimEnd('\', '/').ToUpperInvariant()
$sha = [System.Security.Cryptography.SHA256]::Create()
$hash = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($normalized))
$pipeName = 'EchoClip.Dev.' + ([System.BitConverter]::ToString($hash, 0, 8) -replace '-', '')
$pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', $pipeName, [System.IO.Pipes.PipeDirection]::InOut)
$pipe.Connect($TimeoutMs)
try {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $writer = New-Object System.IO.StreamWriter($pipe, $utf8, 4096, $true)
    $writer.AutoFlush = $true
    $reader = New-Object System.IO.StreamReader($pipe, $utf8, $false, 4096, $true)
    $writer.WriteLine($Command)
    $reader.ReadLine()
}
finally {
    $pipe.Dispose()
}
