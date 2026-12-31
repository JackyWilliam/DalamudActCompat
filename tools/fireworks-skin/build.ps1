# 重新生成「零点烟花」的贴图和坐标表：无头 Edge 画图，结果写进插件源码目录。
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\..\src\DalamudActCompat'
$profileDir = Join-Path $env:TEMP ('dact-fireworks-' + [guid]::NewGuid().ToString('N'))
$uri = ([uri](Join-Path $PSScriptRoot 'atlas.html')).AbsoluteUri
$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
try {
    $dom = & $edge --headless --disable-gpu --allow-file-access-from-files --virtual-time-budget=20000 "--user-data-dir=$profileDir" --dump-dom $uri 2>$null | Out-String
}
finally {
    Remove-Item -Recurse -Force $profileDir -ErrorAction SilentlyContinue
}

$json = [Net.WebUtility]::HtmlDecode([regex]::Match($dom, '(?s)<pre id="out">(.*?)</pre>').Groups[1].Value)
if (-not $json.StartsWith('{')) { throw "贴图没有画出来：$json" }
$atlas = $json | ConvertFrom-Json
[IO.File]::WriteAllBytes((Join-Path $source 'Assets\fireworks-skin.png'), [Convert]::FromBase64String($atlas.png.Split(',')[1]))

$invariant = [Globalization.CultureInfo]::InvariantCulture
$lines = @(
    '// 由 tools/fireworks-skin/build.ps1 生成，不要手改。'
    'namespace DalamudActCompat.UI.Fireworks;'
    ''
    'internal static partial class FireworksSprites'
    '{'
    "    internal const float AtlasWidth = $($atlas.width);"
    "    internal const float AtlasHeight = $($atlas.height);"
    ''
)
# 用属性而不是静态字段：分部类各文件的静态字段初始化顺序不定，别处的静态表会先取到空值。
foreach ($part in $atlas.parts) {
    $numbers = $part[1..6] | ForEach-Object { ([double]$_).ToString('0.###', $invariant) }
    $lines += "    internal static Sprite $($part[0]) => new($($numbers -join ', '));"
}
$lines += '}'
$folder = New-Item -ItemType Directory -Force (Join-Path $source 'UI\Fireworks')
[IO.File]::WriteAllText((Join-Path $folder 'FireworksSprites.g.cs'), (($lines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding $false))
'{0}x{1}, {2} parts' -f $atlas.width, $atlas.height, $atlas.parts.Count
