# 開発用の試作。指定した試験ウィンドウだけを一時的に埋め込み、終了時に元へ戻す。
param([Parameter(Mandatory=$true)][long]$WindowHandle, [switch]$BuildOnly)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$source = @'
using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text;
public sealed class TabPrototype : Form {
    static void Trace(string step) { System.IO.File.AppendAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"prototype-stages.txt"),step+Environment.NewLine); }
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    readonly IntPtr child;
    readonly IntPtr oldParent;
    readonly int style;
    readonly Panel content = new Panel();
    public TabPrototype(long handle) {
        Trace("constructor");
        child=new IntPtr(handle); if(!IsWindow(child)) throw new Exception("試験ウィンドウがありません");
        uint pid; GetWindowThreadProcessId(child,out pid);
        string path=Process.GetProcessById((int)pid).MainModule.FileName;
        if(!String.Equals(path,Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)+@"\Microsoft\Edge\Application\msedge.exe",StringComparison.OrdinalIgnoreCase)) throw new Exception("試験Edgeのパスが一致しません");
        var title=new StringBuilder(256); GetWindowText(child,title,256);
        if(!title.ToString().StartsWith("Asana-WA タブ試験")) throw new Exception("業務ページは試作対象にできません");
        Text="Asana-WA 専用タブUI試作"; Size=new Size(1050,750); ShowInTaskbar=true;
        var header=new Label(); header.Dock=DockStyle.Top; header.Height=36; header.Text="Asana WebApp / 埋め込み方式の開発用試作";
        content.Dock=DockStyle.Fill; Controls.Add(content); Controls.Add(header);
        Trace("controls-created");
        if(!AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(child),GetWindowDpiAwarenessContext(content.Handle))) throw new Exception("DPIが異なるため埋め込みを中止します");
        style=GetWindowLong(child,-16);
        oldParent=IntPtr.Zero;
        Shown+=delegate {
            Trace("shown");
            ShowWindow(Handle,5);
            SetWindowLong(child,-16,(style & ~unchecked((int)0x80C40000)) | 0x40000000);
            Trace("style-updated");
            SetParent(child,content.Handle);
            Trace("parent-updated");
        };
        content.Resize+=delegate { Trace("resize"); SetWindowPos(child,IntPtr.Zero,0,0,content.Width,content.Height,0x4014); Trace("resized"); };
        Shown+=delegate { SetWindowPos(child,IntPtr.Zero,0,0,content.Width,content.Height,0x4014); Trace("layout-posted"); };
        FormClosing+=delegate { if(IsWindow(child)) { SetParent(child,oldParent); SetWindowLong(child,-16,style); SetWindowPos(child,IntPtr.Zero,100,100,1000,700,0x4034); } };
    }
    public static void Run(long h) {
        Trace("start");
        IntPtr old=SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(new IntPtr(h)));
        try { Application.EnableVisualStyles(); var form=new TabPrototype(h); Trace("run"); Application.Run(form); }
        finally { SetThreadDpiAwarenessContext(old); }
    }
    [STAThread] public static void Main(string[] args) {
        try { Run(long.Parse(args[0])); }
        catch(Exception e) { MessageBox.Show(e.Message,"Asana-WA 試作エラー"); }
    }
}
'@
$target=Join-Path $PSScriptRoot ('../build/TabPrototype-'+[guid]::NewGuid().ToString('N')+'.exe')
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition $source -OutputAssembly $target -OutputType WindowsApplication
Write-Output $target
if(-not $BuildOnly) { Start-Process -FilePath $target -ArgumentList $WindowHandle -WindowStyle Hidden -Wait }
