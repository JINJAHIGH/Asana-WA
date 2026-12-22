$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $PSScriptRoot 'build-webview2-prototype.ps1') -TransferTests
$folder = Join-Path $root 'build/transfer-tests'
$result = Join-Path $folder 'result.txt'
if (Test-Path -LiteralPath $result) { Remove-Item -LiteralPath $result }
$hostProcess = Start-Process -FilePath (Join-Path $folder 'Asana-WebApp.exe') -WindowStyle Hidden -PassThru
if (!$hostProcess.WaitForExit(45000)) {
    throw '統合試験がタイムアウトしました。試験ウィンドウのメニューから終了してください。'
}
if (!(Test-Path -LiteralPath $result)) { throw '統合試験の結果がありません。' }
$message = Get-Content -LiteralPath $result -Raw -Encoding UTF8
Write-Host $message
if ($hostProcess.ExitCode -ne 0 -or !$message.StartsWith('PASS:')) { throw 'タブ移動の統合試験に失敗しました。' }
Write-Host '統合試験に成功しました（タブ移動処理の直接呼び出し）。'
