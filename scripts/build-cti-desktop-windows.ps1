[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$')] [string] $Version,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $DotnetExe = 'dotnet',
    [string] $InnoCompiler = 'ISCC.exe',
    [switch] $VerifyInstall,
    [switch] $VerifyScheduler
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'The Windows installer must be built on Windows with PowerShell 7.' }
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$setupName = "CTI-Desktop-Setup-$Version-Windows-x64"
if ((Test-Path -LiteralPath (Join-Path $output "$setupName.exe")) -or
    (Test-Path -LiteralPath (Join-Path $output "$setupName.exe.sha256"))) { throw 'Refusing to overwrite an existing setup or checksum.' }
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath.TrimEnd('\')
$stage = (New-Item -ItemType Directory -Path (Join-Path $temp ('cti-desktop-setup-' + [guid]::NewGuid().ToString('N')))).FullName
$stage = (Resolve-Path -LiteralPath $stage).ProviderPath
$script = Join-Path $repo 'installer/desktop/cti-desktop.iss'
$payload = Join-Path $stage 'payload'

function Run-Exe([string] $Path, [string] $Arguments) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$(Split-Path -Leaf $Path) returned $($process.ExitCode)." }
}

function Compile-Setup([string] $Name, [switch] $Smoke) {
    $compilerArgs = @('/Q', "/O$stage", "/F$Name", "/DAppVersion=$Version", "/DPublishDirectory=$payload")
    if ($Smoke) { $compilerArgs += '/DSmokeBuild' }
    & $InnoCompiler @compilerArgs $script
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed: $Name" }
}

function Copy-DistributionNotices {
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $payload 'LICENSE.txt')
    $notices = Join-Path $payload 'ThirdPartyNotices'
    New-Item -ItemType Directory -Path $notices | Out-Null
    $assets = Get-Content -LiteralPath (Join-Path $stage 'build/obj/CtiDesktop/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $deps = Get-Content -LiteralPath (Join-Path $payload 'CtiDesktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $packages = @($deps.libraries.Keys | Where-Object {$deps.libraries[$_].type -eq 'package'} | Sort-Object)
    foreach ($key in $packages) {
        if ($key -notmatch '^[a-zA-Z0-9._-]+/[a-zA-Z0-9.+-]+$') { throw "Unexpected dependency identifier: $key" }
        $package = $assets.libraries[$key]
        $relative = if ($package -and $package.path) { $package.path } else { $key.ToLowerInvariant() }
        if ($relative -notmatch '^[a-zA-Z0-9._-]+/[a-zA-Z0-9.+-]+$') { throw "Unexpected package path: $relative" }
        $root = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $relative } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (!$root) { continue }
        $prefix = $key -replace '/', '-'
        Get-ChildItem -LiteralPath $root -File | Where-Object Name -match '^(license|licence|copying|notice|third[-_. ]?party[-_. ]?notices)(\.|$)' |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $notices "$prefix-$($_.Name)") }
    }
    $packages | Set-Content -LiteralPath (Join-Path $notices 'Runtime packages.txt') -Encoding utf8
}

try {
    $project = Join-Path $repo 'app/cti-desktop/CtiDesktop.csproj'
    $publishArgs = @('publish',$project,'-r','win-x64','--self-contained','-c','Release','-o',$payload,
        '--artifacts-path',(Join-Path $stage 'build'),'--warnaserror','-p:NuGetAuditMode=all',"-p:Version=$Version")
    & $DotnetExe @publishArgs
    if ($LASTEXITCODE -ne 0) { throw 'Windows application publishing failed.' }
    foreach ($item in Get-ChildItem -LiteralPath $payload -File -Force -Recurse) {
        if ($item.Extension -notin @('.dll','.exe','.json','.pdb') -or
            ($item.Extension -eq '.json' -and $item.Name -notmatch '^Cti(Core|Desktop)\.(deps|runtimeconfig)\.json$')) {
            throw "Unexpected file in published application: $($item.Name)"
        }
    }
    Copy-DistributionNotices
    if (!(Test-Path -LiteralPath (Join-Path $payload 'CtiDesktop.exe') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $payload 'hostfxr.dll') -PathType Leaf)) { throw 'The self-contained Windows output is incomplete.' }
    Run-Exe (Join-Path $payload 'CtiDesktop.exe') '--smoke-test'
    if ($VerifyScheduler) {
        Run-Exe (Join-Path $payload 'CtiDesktop.exe') '--verify-windows-scheduler'
        Write-Host 'PASS: an isolated Windows background task was registered disabled, enabled, and removed.'
    }
    Compile-Setup $setupName

    if ($VerifyInstall) {
        Compile-Setup 'Smoke-CTI-Setup' -Smoke
        $install = Join-Path $stage 'install-check'
        $independent = Join-Path $stage 'archive-sentinel.txt'
        "CTI independent data fixture $([guid]::NewGuid())" | Set-Content -LiteralPath $independent -Encoding utf8
        $sentinelHash = (Get-FileHash -LiteralPath $independent).Hash
        $silent = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
        Run-Exe (Join-Path $stage 'Smoke-CTI-Setup.exe') ($silent + ' /DIR="' + $install + '"')
        if (!(Test-Path -LiteralPath (Join-Path $install 'LICENSE.txt')) -or
            !(Test-Path -LiteralPath (Join-Path $install 'hostfxr.dll')) -or
            (Test-Path -LiteralPath (Join-Path $install 'CtiCore.exe'))) { throw 'Installed payload did not match the intended desktop-only package.' }
        Run-Exe (Join-Path $install 'CtiDesktop.exe') '--smoke-test'
        Run-Exe (Join-Path $install 'unins000.exe') $silent
        if ((Test-Path -LiteralPath (Join-Path $install 'CtiDesktop.exe')) -or
            (Get-FileHash -LiteralPath $independent).Hash -ne $sentinelHash) { throw 'Uninstall or external-data preservation check failed.' }
        Write-Host 'PASS: isolated setup, installed executable, uninstaller and independent data fixture.'
    }

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $binary = Join-Path $output "$setupName.exe"
    Copy-Item -LiteralPath (Join-Path $stage "$setupName.exe") -Destination $binary
    $hash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $setupName.exe" | Set-Content -LiteralPath "$binary.sha256" -Encoding ascii
    Write-Host "Local offline installer: $binary"
}
finally {
    $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
    if ($resolved -ne $stage -or [IO.Path]::GetDirectoryName($resolved) -ne $temp -or
        [IO.Path]::GetFileName($resolved) -notmatch '^cti-desktop-setup-[0-9a-f]{32}$') {
        throw 'Refusing to remove an unexpected temporary build directory.'
    }
    if (@(Get-Item -LiteralPath $stage -Force; Get-ChildItem -LiteralPath $stage -Recurse -Force) |
        Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
        throw 'Unreviewed reparse point under the temporary installer build directory.'
    }
    Remove-Item -LiteralPath $stage -Recurse -Force
}
