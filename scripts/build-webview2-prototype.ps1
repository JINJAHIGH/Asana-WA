param([string]$OutputDirectory = '', [string]$Python = 'python', [switch]$TransferTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$configPath = Join-Path $root 'build-config.json'
$config = Get-Content -LiteralPath $configPath -Encoding UTF8 -Raw | ConvertFrom-Json
foreach ($setting in @('sharedTemplates','userDataRoot')) {
    $path = $config.$setting
    if ($path -isnot [string] -or [string]::IsNullOrWhiteSpace($path) -or $path -ne $path.Trim() -or
        $path -match '(^|[\\/])\.\.([\\/]|$)|[<>"|?*\x00-\x1f]|^([a-z]:($|[^\\/])|[\\/](?![\\/]))|^(?![a-z]:).*:|^[a-z]:.*:') {
        throw "build-config.json の $setting に有効なフォルダーを指定してください。"
    }
}
if ($config.userDataRoot -notmatch '^([a-z]:[\\/]|[\\/]{2}[^\\/]+[\\/][^\\/]+)') {
    throw 'userDataRoot はドライブ名を含む絶対パスまたは UNC パスで指定してください。'
}
& $Python (Join-Path $PSScriptRoot 'prepare_webview2.py')
if ($LASTEXITCODE -ne 0) { throw 'WebView2 SDKの準備に失敗しました' }
$sdk = Join-Path $root 'build/webview2-sdk'
$output = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } elseif ($TransferTests) { Join-Path $root 'build/transfer-tests' } else { Join-Path $root 'build/webview2-prototype' }
New-Item -ItemType Directory -Path $output -Force | Out-Null
$notificationPng = Join-Path $output 'app.notification-color.png'
& (Join-Path $PSScriptRoot 'build-icons.ps1') -NotificationPng $notificationPng
$exe = Join-Path $output 'Asana-WebApp.exe'
if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
$refs = @('System.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Core.dll','System.Web.Extensions.dll',
    'System.Runtime.dll','System.Runtime.InteropServices.WindowsRuntime.dll','System.Runtime.WindowsRuntime.dll',
    (Join-Path $env:windir 'System32/WinMetadata/Windows.Foundation.winmd'),
    (Join-Path $env:windir 'System32/WinMetadata/Windows.UI.winmd'),
    (Join-Path $env:windir 'System32/WinMetadata/Windows.Data.winmd'),
    (Join-Path $sdk 'Microsoft.Web.WebView2.Core.dll'), (Join-Path $sdk 'Microsoft.Web.WebView2.WinForms.dll'))
$options = @('/platform:x64', '/optimize+')
$options += ('/win32icon:"{0}"' -f (Join-Path $root 'assets/asana.ico'))
$options += ('/resource:"{0}",app.ico' -f (Join-Path $root 'assets/asana.ico'))
$options += ('/resource:"{0}",app.notification-color.png' -f $notificationPng)
$options += ('/resource:"{0}",build-config.json' -f $configPath)
$options += ('/resource:"{0}",fontawesome-icons.json' -f (Join-Path $root 'assets/fontawesome-icons.json'))
foreach ($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll')) {
    $options += ('/resource:"{0}",{1}' -f (Join-Path $sdk $name), $name)
}
$options += ('/resource:"{0}",tabs.html' -f (Join-Path $root 'tests/tabs.html'))
$options += ('/resource:"{0}",inbox.js' -f (Join-Path $root 'asana_webapp/native/inbox.js'))
foreach ($name in @('hub.html', 'features.js')) {
    $options += ('/resource:"{0}",{1}' -f (Join-Path $root "asana_webapp/native/$name"), $name)
}
foreach ($file in (Get-ChildItem -LiteralPath (Join-Path $root 'templates') -File -Filter '*.md')) {
    $options += ('/resource:"{0}",templates.{1}' -f $file.FullName, $file.Name)
}
$parameters = New-Object System.CodeDom.Compiler.CompilerParameters
$parameters.CompilerOptions = ($options -join ' ') + ' /target:winexe'
$parameters.GenerateExecutable = $true
$parameters.GenerateInMemory = $false
$parameters.OutputAssembly = $exe
$parameters.ReferencedAssemblies.AddRange([string[]]$refs)
$sources = @((Join-Path $root 'asana_webapp/native/WebApp.cs'), (Join-Path $root 'asana_webapp/native/NotificationBridge.cs'), (Join-Path $root 'asana_webapp/native/AppSession.cs'), (Join-Path $root 'asana_webapp/native/TabHeader.cs'))
$sources += (Join-Path $root 'asana_webapp/native/WindowsToasts.cs')
$sources += (Join-Path $root 'asana_webapp/native/InboxReader.cs')
$sources += (Join-Path $root 'asana_webapp/native/InboxDelta.cs')
foreach ($name in @('TabLayout.cs','ModernMenu.cs','FontIcons.cs','StoragePaths.cs','LocalData.cs','Features.cs','Hub.cs')) {
    $sources += (Join-Path $root "asana_webapp/native/$name")
}
if ($TransferTests) {
    foreach ($name in @('TabLayoutTests.cs','LocalDataTests.cs','FeatureTests.cs')) {
        $sources += (Join-Path $root "tests/$name")
    }
    $sources += (Join-Path $root 'tests/TransferTests.cs')
    $sources += (Join-Path $root 'tests/InboxDeltaTests.cs')
    $parameters.CompilerOptions += ' /main:TransferTests /define:TRANSFER_TESTS'
    foreach ($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll')) {
        Copy-Item -LiteralPath (Join-Path $sdk $name) -Destination (Join-Path $output $name)
    }
    Copy-Item -LiteralPath (Join-Path $root 'tests/tabs.html') -Destination (Join-Path $output 'tabs.html')
}
[void][Reflection.Assembly]::LoadFrom((Join-Path $sdk 'Microsoft.Web.WebView2.Core.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $sdk 'Microsoft.Web.WebView2.WinForms.dll'))
Add-Type -Path $sources -CompilerParameters $parameters
Copy-Item -LiteralPath (Join-Path $sdk 'LICENSE.txt') -Destination (Join-Path $output 'WebView2-LICENSE.txt')
Write-Host "WebView2試作EXEを生成しました: $exe"
