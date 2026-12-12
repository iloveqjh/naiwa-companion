param(
    [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$BuildDirectory = (Join-Path $PSScriptRoot '..\dist'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist\release'),
    [switch]$UpdateManifest
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$build = [IO.Path]::GetFullPath($BuildDirectory)
$output = [IO.Path]::GetFullPath($OutputDirectory)
$exe = Join-Path $build 'NaiwaCompanion.exe'
if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -ne $Version) {
    throw '可执行文件版本与打包版本不一致。'
}

# 只从明确的清单读取文件，避免拾取安装目录里的本机数据或角色素材。
$files = [ordered]@{
    'NaiwaCompanion.exe' = $exe
    '使用说明.txt' = (Join-Path $root 'docs\使用说明.txt')
    'README.md' = (Join-Path $root 'README.md')
    'AI_GUIDE.md' = (Join-Path $root 'AI_GUIDE.md')
    'CHANGELOG.md' = (Join-Path $root 'CHANGELOG.md')
    'LICENSE' = (Join-Path $root 'LICENSE')
    'NOTICE.md' = (Join-Path $root 'NOTICE.md')
    'assets-source.json' = (Join-Path $root 'assets-source.json')
    'scripts/Get-OriginalAssets.ps1' = (Join-Path $PSScriptRoot 'Get-OriginalAssets.ps1')
    'scripts/Restore-PersonalBackup.ps1' = (Join-Path $PSScriptRoot 'Restore-PersonalBackup.ps1')
}
foreach ($doc in @('使用指南', '文件口袋', '桌面小待办', '说话收藏与转换', '专注计时', '转换工具配置',
                  '格式支持与验证', '主题与动作', '主题修订记录', '素材来源', '个人迁移与主题恢复',
                  '开发指南', '验证记录', '1.8.0 开发日志', 'releases/v1.8.0', "$Version 开发日志")) {
    $files["docs/$doc.md"] = (Join-Path $root "docs\$doc.md")
}
$releaseNotes = "docs/releases/v$Version.md"
$files[$releaseNotes] = (Join-Path $root $releaseNotes)
foreach ($example in @('storage.example.json', 'reference-theme-revision.json', 'personal-theme-reference.json')) {
    $files["examples/$example"] = (Join-Path $root "examples\$example")
}
foreach ($image in @("v$Version-converter.png", "v$Version-focus.png", "v$Version-todo.png", "v$Version-pocket.png",
                     "v$Version-settings.png", "v$Version-snippets.png", "v$Version-presets.png", 'v1.8.0-presets.png', 'v1.7.1-switch.png')) {
    $files["docs/images/$image"] = (Join-Path $root "docs\images\$image")
}

foreach ($file in $files.Values) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "缺少打包文件：$file" }
}
New-Item -ItemType Directory -Path $output -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$name = "NaiwaCompanion-Windows-v$Version.zip"
$target = Join-Path $output $name
$temporary = $target + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $files.Keys) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $files[$path], $path, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $archive.Dispose() }
    if (Test-Path -LiteralPath $target) { [IO.File]::Replace($temporary, $target, [NullString]::Value) }
    else { [IO.File]::Move($temporary, $target) }
}
finally {
    if (Test-Path -LiteralPath $temporary) { [IO.File]::Delete($temporary) }
}
$hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
$sum = Join-Path $output 'SHA256SUMS.txt'
[IO.File]::WriteAllText($sum, "$hash  $name`n", [Text.UTF8Encoding]::new($false))
$exeHash = (Get-FileHash -LiteralPath $exe).Hash
if ($UpdateManifest) {
    $manifestPath = Join-Path $root 'release.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Encoding UTF8 -Raw | ConvertFrom-Json
    $manifest.version = $Version
    $manifest.downloadUrl = "https://github.com/iloveqjh/naiwa-companion/releases/download/v$Version/$name"
    $manifest.sha256 = $hash
    $manifest.executableSha256 = $exeHash
    [IO.File]::WriteAllText($manifestPath, (($manifest | ConvertTo-Json) + [char]10), [Text.UTF8Encoding]::new($false))
    [IO.File]::Copy($sum, (Join-Path $root 'SHA256SUMS.txt'), $true)
}
[pscustomobject]@{ Package = $target; SHA256 = $hash; ExecutableSHA256 = $exeHash; FileCount = $files.Count }
