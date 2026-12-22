# 本体とEdgeを起動しない、名前付きイベントの実プロセス模擬試験。
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing,System.Core -TypeDefinition ([IO.File]::ReadAllText((Join-Path $root 'asana_webapp/native/Launcher.cs')))
$folder=Join-Path $root ('build/launcher-test-'+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($folder) | Out-Null
$target=Join-Path $folder 'ReadyFixture.exe'
Add-Type -TypeDefinition @'
using System;
using System.Threading;
public static class ReadyFixture {
    public static void Main() {
        string name=Environment.GetEnvironmentVariable("ASANA_WA_READY_EVENT");
        if(Environment.GetEnvironmentVariable("ASANA_WA_TEST_FAILURE")=="1") name+="-Failed";
        using(var ready=EventWaitHandle.OpenExisting(name)) { ready.Set(); }
    }
}
'@ -OutputAssembly $target -OutputType WindowsApplication
# プレビューが残っている場合、排他による即時returnを成功と誤認しない。
$existing=$null
if([Threading.Mutex]::TryOpenExisting('Local\AsanaWA-Launching',[ref]$existing)) {
    $existing.Dispose(); throw 'プレビューを閉じてから試験してください'
}
foreach($failure in @('0','1')) {
    $env:ASANA_WA_TEST_FAILURE=$failure
    $clock=[Diagnostics.Stopwatch]::StartNew()
    [Launcher]::Launch($target,[byte[]]@(),$false)
    if($clock.Elapsed.TotalSeconds -gt 10) {throw '完了通知で演出が終了しませんでした'}
}
Remove-Item Env:ASANA_WA_TEST_FAILURE
Write-Output '起動通知・失敗通知での演出終了: 成功（模擬EXE。Edge未使用）'
