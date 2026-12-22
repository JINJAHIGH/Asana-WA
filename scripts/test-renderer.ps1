# 生成画像の確認。OS設定やEdgeには触れない。
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing,System.Core -TypeDefinition ([IO.File]::ReadAllText((Join-Path $root 'asana_webapp/native/Launcher.cs')))
$folder=Join-Path $root 'build/renderer'
[IO.Directory]::CreateDirectory($folder) | Out-Null
$first=[Launcher]::Ocean(0)
$second=[Launcher]::Ocean(3)
if($first.Length -ne 138240 -or $second.Length -ne $first.Length) {throw '描画寸法が一致しません'}
if([Convert]::ToBase64String($first) -eq [Convert]::ToBase64String($second)) {throw '描画時刻が反映されていません'}
$repeat=[Launcher]::Ocean(3)
if([Convert]::ToBase64String($repeat) -ne [Convert]::ToBase64String($second)) {throw '同じ時刻の描画が一致しません'}
$renderer=[Launcher+Renderer]::new()
$logo=$null
$logoPath=Join-Path $root 'build/brand/asana-official.png'
if(Test-Path -LiteralPath $logoPath) {$logo=[Drawing.Image]::FromFile($logoPath)}
try {
    foreach($scale in @(1.0,1.25,1.5)) {
        $bitmap=[Drawing.Bitmap]::new([int](800*$scale),[int](480*$scale))
        $graphics=[Drawing.Graphics]::FromImage($bitmap)
        try {
            $renderer.Draw($graphics,$bitmap.Size,3,$logo)
            $bitmap.Save((Join-Path $folder ('scale-'+$scale+'.png')),[Drawing.Imaging.ImageFormat]::Png)
        } finally {$graphics.Dispose();$bitmap.Dispose()}
    }
} finally {$renderer.Dispose();if($logo){$logo.Dispose()}}
Write-Output '描画の模擬試験: 成功（100/125/150%相当の画像。実機DPI試験ではありません）'
