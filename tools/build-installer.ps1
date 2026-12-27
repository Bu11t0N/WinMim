[CmdletBinding()]
param(
    [string]$Wix = 'wix',
    [string]$UiExtension = 'WixToolset.UI.wixext',
    [string]$Output,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [ValidateSet('Developer Build', 'Preview')][string]$Channel,
    [switch]$AllowDirty,
    [string]$NetFxExtension = 'WixToolset.Netfx.wixext',
    [string]$BalExtension = 'WixToolset.BootstrapperApplications.wixext',
    [string]$BundleOutput
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$projectProperties = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
if (!$Version) {
    $Version = $projectProperties.Project.PropertyGroup.Version
}
if (!$Channel) {
    $Channel = $projectProperties.Project.PropertyGroup.WinMimChannel
    if (!$Channel) { $Channel = 'Preview' }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid installer version' }
$parsedVersion = [Version]::Parse($Version)
$ProductName = if ($parsedVersion.Major -ge 4) {
    if ($Channel -eq 'Developer Build') { "WinMim $($parsedVersion.Major).$($parsedVersion.Minor) Developer Build $($parsedVersion.Build)" }
    else { "WinMim $($parsedVersion.Major).$($parsedVersion.Minor) $Channel Build $($parsedVersion.Build)" }
} else {
    "WinMim $Version $Channel"
}
$channelToken = if ($Channel -eq 'Developer Build') { 'DeveloperBuild' } else { 'Preview' }
$SetupFileName = "WinMim-$channelToken-$Version-x64-Setup.exe"
if (!$BundleOutput) { $BundleOutput = if ($Output) { $Output } else { Join-Path $root "build/installer/$SetupFileName" } }
$BundleOutput = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BundleOutput)
$staging = Join-Path $root ('build/installer/staging-' + [Guid]::NewGuid().ToString('N'))
$internalMsi = Join-Path $staging "WinMim-Internal-$Version.msi"
$payload = Join-Path $staging 'payload'
New-Item -ItemType Directory -Path $payload -Force | Out-Null

function Copy-PayloadFile([string]$Source, [string]$Relative, [string]$Sha256 = '') {
    $target = [IO.Path]::GetFullPath((Join-Path $payload $Relative))
    if (!$target.StartsWith($payload + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Invalid payload path: $Relative"
    }
    if ($Sha256 -and (Get-FileHash -LiteralPath $Source).Hash -ne $Sha256) {
        throw "Payload checksum mismatch: $Relative"
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $target
}

Push-Location -LiteralPath $root
try {
    $headSha = (git -c safe.directory=* rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $headSha -notmatch '^[0-9a-f]{40}$') {
        throw "Failed to determine valid Git HEAD SHA (got '$headSha')."
    }
    $dirtyTracked = @(git -c safe.directory=* status --porcelain --untracked-files=no)
    if ($LASTEXITCODE -ne 0) { throw 'Failed to inspect git status.' }
    if (-not $AllowDirty -and $dirtyTracked.Count -gt 0) {
        throw "Refusing to build installer from a dirty working tree (tracked changes would produce a stale embedded Git SHA). Commit changes first or pass -AllowDirty."
    }

    $app = Join-Path $staging 'app'
    $cli = Join-Path $staging 'cli'
    dotnet publish src/AeroForge.App -c Release --no-self-contained -p:Version=$Version "-p:WinMimChannel=$Channel" -p:SourceRevisionId=$headSha -o $app --nologo
    if ($LASTEXITCODE -ne 0) { throw 'WinMim publish failed' }
    dotnet publish src/AeroForge.Cli -c Release --no-self-contained -p:Version=$Version "-p:WinMimChannel=$Channel" -p:SourceRevisionId=$headSha -o $cli --nologo
    if ($LASTEXITCODE -ne 0) { throw 'WinMim CLI publish failed' }

    foreach ($file in @('WinMim.exe', 'WinMim.dll', 'WinMim.deps.json', 'WinMim.runtimeconfig.json', 'AeroForge.Core.dll')) {
        Copy-PayloadFile (Join-Path $app $file) $file
    }
    foreach ($file in @('AeroForge.Cli.exe', 'AeroForge.Cli.dll', 'AeroForge.Cli.deps.json', 'AeroForge.Cli.runtimeconfig.json', 'AeroForge.Core.dll')) {
        Copy-PayloadFile (Join-Path $cli $file) "cli/$file"
    }

    $expectedFileVersion = "$Version.0"
    $expectedProductVersion = "$Version+$headSha"
    foreach ($relBin in @('WinMim.exe', 'WinMim.dll', 'AeroForge.Core.dll', 'cli/AeroForge.Cli.exe', 'cli/AeroForge.Cli.dll', 'cli/AeroForge.Core.dll')) {
        $binPath = Join-Path $payload $relBin
        $vi = [Diagnostics.FileVersionInfo]::GetVersionInfo($binPath)
        if ($vi.FileVersion -ne $expectedFileVersion) {
            throw "Provenance check failed for ${relBin}: FileVersion '$($vi.FileVersion)' != '$expectedFileVersion'"
        }
        if ($vi.ProductVersion -ne $expectedProductVersion) {
            throw "Provenance check failed for ${relBin}: ProductVersion '$($vi.ProductVersion)' != '$expectedProductVersion'"
        }
        if ($vi.ProductName -ne $ProductName) {
            throw "Provenance check failed for ${relBin}: ProductName '$($vi.ProductName)' != '$ProductName'"
        }
    }
    Write-Output "Verified provenance for 6 binaries: FileVersion=$expectedFileVersion ProductVersion=$expectedProductVersion ProductName='$ProductName'"
    foreach ($file in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'sbom.cdx.json', 'third-party.lock.json',
                        'tools/Set-SevenDesktop.ps1', 'docs/XP-IMPLEMENTATION.md', 'docs/SEVEN-IMPLEMENTATION.md')) {
        Copy-PayloadFile $file $file
    }

    $tracked = @(git -c safe.directory=* ls-files -- content/catalog.json content/classic95 content/licenses content/xp content/seven)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate tracked content' }
    if ((Test-Path -LiteralPath 'content/xp/pack-source.json') -and ($tracked -notcontains 'content/xp/pack-source.json')) {
        $tracked += 'content/xp/pack-source.json'
    }
    if ((Test-Path -LiteralPath 'content/seven/pack-source.json') -and ($tracked -notcontains 'content/seven/pack-source.json')) {
        $tracked += 'content/seven/pack-source.json'
    }
    foreach ($file in $tracked) { Copy-PayloadFile $file $file }

    $catalog = Get-Content -LiteralPath content/catalog.json -Raw | ConvertFrom-Json
    $lock = Get-Content -LiteralPath third-party.lock.json -Raw | ConvertFrom-Json
    $managedFiles = @($catalog.runtimeFiles) + @($catalog.modules | ForEach-Object { $_.binaries })
    foreach ($file in $managedFiles) {
        $path = "content/$($file.path)"
        Copy-PayloadFile $path $path $file.sha256
    }
    foreach ($file in $lock.classicRuntime.files.PSObject.Properties) {
        $path = "content/classic-runtime/retrobar/$($file.Name)"
        Copy-PayloadFile $path $path $file.Value
    }
    $engineSource = "vendor/sources/windhawk-v$($lock.windhawk.version).zip"
    Copy-PayloadFile $engineSource $engineSource $lock.windhawk.sourceArchiveSha256
    $panelSource = 'vendor/sources/retrobar-source.zip'
    Copy-PayloadFile $panelSource $panelSource $lock.classicRuntime.sourceArchiveSha256

    & (Join-Path $payload 'cli/AeroForge.Cli.exe') verify --content (Join-Path $payload 'content')
    if ($LASTEXITCODE -ne 0) { throw 'Staged WinMim catalog verification failed' }

    function ConvertTo-RtfUnicode([string]$Text) {
        $sb = New-Object System.Text.StringBuilder
        $normalized = $Text -replace "`r`n", "`n" -replace "`r", "`n"
        foreach ($ch in $normalized.ToCharArray()) {
            $code = [int][char]$ch
            if ($ch -eq '\') { [void]$sb.Append('\\') }
            elseif ($ch -eq '{') { [void]$sb.Append('\{') }
            elseif ($ch -eq '}') { [void]$sb.Append('\}') }
            elseif ($ch -eq "`n") { [void]$sb.Append('\par ') }
            elseif ($code -gt 127) {
                $signed = if ($code -gt 32767) { $code - 65536 } else { $code }
                [void]$sb.Append('\u' + $signed + '?')
            }
            else { [void]$sb.Append($ch) }
        }
        return $sb.ToString()
    }

    $disclaimerRu = @"
ВАЖНО — ПРЕДУПРЕЖДЕНИЕ ($ProductName)
WinMim находится в активной разработке. Мы не можем гарантировать, что всё сработает идеально и что на вашем ПК не возникнут сбои или нежелательные изменения интерфейса/системы.
Рекомендуем запускать WinMim в виртуальной машине или как минимум создать точку восстановления Windows перед первым применением темы.

Как создать точку восстановления Windows:
1. Нажмите Win+R, введите SystemPropertiesProtection.exe и нажмите Enter.
2. Выберите системный диск (обычно C:) -> «Настроить…» -> включите защиту системы, если она отключена.
3. Нажмите «Создать…», укажите имя (например, «До WinMim») и дождитесь завершения.
4. Для отката откройте то же окно -> «Восстановление системы…» и выберите созданную точку.

Нашли баг? Сообщите о нём на GitHub Issues: https://github.com/Bu11t0N/WinMim/issues
"@

    $disclaimerEn = @"
IMPORTANT — DISCLAIMER ($ProductName)
WinMim is actively in development. We cannot guarantee that everything will work cleanly or that no issues or unintended visual/system changes will occur on your PC.
We recommend running WinMim in a virtual machine, or at least creating a Windows Restore Point before applying any theme.

How to create a Windows Restore Point:
1. Press Win+R, run SystemPropertiesProtection.exe.
2. Select your system drive (usually C:) -> Configure... -> enable system protection if disabled.
3. Click Create..., enter a name (e.g. "Before WinMim"), and wait for completion.
4. To roll back later, open the same window -> System Restore... and pick your saved point.

Found a bug? Please report it on GitHub Issues: https://github.com/Bu11t0N/WinMim/issues
"@

    $licenseRtf = Join-Path $staging 'LICENSE.rtf'
    $licenseRaw = Get-Content -LiteralPath LICENSE -Raw
    $rtf = '{\rtf1\ansi\ansicpg1251\deff0{\fonttbl{\f0 Segoe UI;}}\uc1\fs19\b ' +
        (ConvertTo-RtfUnicode "$ProductName — Disclaimer / Предупреждение") +
        '\b0\par\par ' +
        (ConvertTo-RtfUnicode $disclaimerRu) +
        '\par\par ' +
        (ConvertTo-RtfUnicode $disclaimerEn) +
        '\par\par\b ' +
        (ConvertTo-RtfUnicode "License / Лицензия (GNU GPL-3.0)") +
        '\b0\par\par ' +
        (ConvertTo-RtfUnicode $licenseRaw) + '}'
    Set-Content -LiteralPath $licenseRtf -Value $rtf -Encoding ascii
    New-Item -ItemType Directory -Path (Split-Path -Parent $BundleOutput) -Force | Out-Null

    Add-Type -AssemblyName System.Drawing
    $logoPng = Join-Path $staging 'logo-64.png'
    $srcPng = [System.Drawing.Image]::FromFile((Join-Path $root 'assets/branding/WinMim.png'))
    try {
        $bmp = New-Object System.Drawing.Bitmap 64, 64
        try {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try {
                $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $g.Clear([System.Drawing.Color]::Transparent)
                $g.DrawImage($srcPng, 0, 0, 64, 64)
            } finally { $g.Dispose() }
            $bmp.Save($logoPng, [System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $bmp.Dispose() }
    } finally { $srcPng.Dispose() }

    $iconPath = Join-Path $root 'assets/branding/WinMim.ico'
    & $Wix build installer/WinMim.wxs -arch x64 -ext $UiExtension -ext $NetFxExtension -d "Version=$Version" -d "Channel=$Channel" -d "ProductName=$ProductName" -d "SetupFileName=$SetupFileName" -d "Payload=$payload" -d "LicenseRtf=$licenseRtf" -d "IconPath=$iconPath" -pdbtype none -out $internalMsi
    if ($LASTEXITCODE -ne 0) { throw 'WiX embedded MSI build failed' }

    & $Wix build installer/WinMimBundle.wxs -arch x64 -ext $BalExtension -ext $NetFxExtension -d "Version=$Version" -d "ProductName=$ProductName" -d "MsiPath=$internalMsi" -d "LicenseRtf=$licenseRtf" -d "IconPath=$iconPath" -d "LogoPng=$logoPng" -pdbtype none -out $BundleOutput
    if ($LASTEXITCODE -ne 0) { throw 'WiX Setup.exe build failed' }
    Get-FileHash -LiteralPath $BundleOutput -Algorithm SHA256
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}
