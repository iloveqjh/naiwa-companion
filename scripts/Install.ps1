param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\NaiwaCompanion'),
    [switch]$OriginalAssets,
    [switch]$CreateShortcut,
    [switch]$Launch
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$manifest = Invoke-RestMethod -Uri 'https://raw.githubusercontent.com/iloveqjh/naiwa-companion/main/release.json'
$version = $manifest.version
$expectedUrl = "https://github.com/iloveqjh/naiwa-companion/releases/download/v$version/NaiwaCompanion-Windows-v$version.zip"
if ($manifest.schemaVersion -ne 1 -or $version -notmatch '^\d+\.\d+\.\d+$' -or
    $manifest.downloadUrl -cne $expectedUrl -or $manifest.entrypoint -cne 'NaiwaCompanion.exe' -or
    $manifest.sha256 -notmatch '^[a-f0-9]{64}$' -or $manifest.executableSha256 -notmatch '^[a-f0-9]{64}$') {
    throw '下载清单格式不正确，停止安装。'
}
$target = [IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $target -Force | Out-Null
$exe = Join-Path $target 'NaiwaCompanion.exe'
$id = [Guid]::NewGuid().ToString('N')
$zip = Join-Path $target "download-$id.zip"
$staged = Join-Path $target "program-$id.tmp"
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    Invoke-WebRequest -UseBasicParsing -Uri $expectedUrl -OutFile $zip
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $manifest.sha256) {
        throw '程序包 SHA-256 校验失败，未安装。'
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $entrypoint = $archive.GetEntry('NaiwaCompanion.exe')
        if ($null -eq $entrypoint) { throw '程序包缺少主程序。' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entrypoint, $staged)
        if ((Get-FileHash -LiteralPath $staged).Hash -ne $manifest.executableSha256 -or
            (Get-Item -LiteralPath $staged).VersionInfo.ProductVersion -ne $version) {
            throw '程序版本或可执行文件校验失败，未替换原程序。'
        }
        $paths = @{}
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if ($name -notmatch '^(NaiwaCompanion\.exe|使用说明\.txt|README\.md|AI_GUIDE\.md|CHANGELOG\.md|LICENSE|NOTICE\.md|assets-source\.json|docs/(images/[^/]+\.png|(?:releases/)?[^/]+\.md)|scripts/[^/]+\.ps1|examples/[^/]+\.json)$' -or
                $name -match '[:\\]' -or $paths.ContainsKey($name)) {
                throw "程序包包含不支持的文件名或重复条目：$name"
            }
            $paths[$name] = [IO.Path]::GetFullPath((Join-Path $target $name))
            if (!$paths[$name].StartsWith($target.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
                throw '压缩包中存在越界路径，停止安装。'
            }
        }
        if ([IO.File]::Exists($exe)) {
            try { [IO.File]::Replace($staged, $exe, [NullString]::Value) }
            catch { throw "无法更新主程序，请退出奶蛙并检查目录写入权限。$($_.Exception.Message)" }
        }
        else { [IO.File]::Move($staged, $exe) }
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -eq 'NaiwaCompanion.exe') { continue }
            $path = $paths[$entry.FullName]
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $path, $true)
        }
    }
    finally { $archive.Dispose() }
}
finally {
    if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
    if ([IO.File]::Exists($zip)) { [IO.File]::Delete($zip) }
}
if ($OriginalAssets) {
    $download = Start-Process -FilePath $exe -ArgumentList @('--download-assets', ('"' + $target.TrimEnd('\') + '\\"')) -WindowStyle Hidden -Wait -PassThru
    if ($download.ExitCode -ne 0) { throw '原版素材下载失败，请查看安装目录内的 download-error.txt。' }
}
if ($CreateShortcut) {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) '奶蛙陪伴.lnk'))
    $link.TargetPath = $exe; $link.WorkingDirectory = $target; $link.Description = '奶蛙陪伴：身外跟随，身上回正'; $link.Save()
}
Write-Output ('安装完成：' + $exe)
if ($Launch) { Start-Process -FilePath $exe -WorkingDirectory $target }
