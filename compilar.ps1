# Compila el complemento y deja salida\QuickLook.Plugin.OfficeFluido.qlplugin
# Necesita Rust (en D:\Rust) y QuickLook instalado. El C# lo compila el csc.exe
# que trae Windows (C# 5): no hace falta Visual Studio ni el SDK de .NET.
param([string]$QuickLook = "$env:LOCALAPPDATA\Programs\QuickLook")
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot

if (Test-Path D:\Rust\cargo\bin) {
    $env:RUSTUP_HOME = 'D:\Rust\rustup'
    $env:CARGO_HOME = 'D:\Rust\cargo'
    $env:PATH = "D:\Rust\cargo\bin;$env:PATH"
}
$p = Start-Process cargo -ArgumentList 'build', '--release', '--quiet' -WorkingDirectory "$raiz\nativo" -NoNewWindow -Wait -PassThru
if ($p.ExitCode -ne 0) { throw 'No se ha podido compilar el motor' }

$salida = "$raiz\salida"
$carpeta = "$salida\QuickLook.Plugin.OfficeFluido"
if (Test-Path $carpeta) { Remove-Item $carpeta -Recurse -Force }
New-Item -ItemType Directory -Force $carpeta | Out-Null

$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = "$net\WPF\PresentationCore.dll", "$net\WPF\PresentationFramework.dll", "$net\WPF\WindowsBase.dll", "$net\System.Xaml.dll", "$net\System.IO.Compression.dll", "$net\System.Drawing.dll", "$net\System.Xml.dll", "$net\System.Xml.Linq.dll","$QuickLook\QuickLook.Common.dll" |
    ForEach-Object { "/r:$_" }
& "$net\csc.exe" /nologo /target:library /platform:x64 /optimize+ /codepage:65001 "/out:$carpeta\QuickLook.Plugin.OfficeFluido.dll" $refs "$raiz\complemento\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'No se ha podido compilar el complemento' }

Copy-Item "$raiz\nativo\target\release\office_quicklook.dll", "$raiz\complemento\QuickLook.Plugin.Metadata.config", "$raiz\LICENSE", "$raiz\LICENSE-CotaPDF.txt", "$raiz\THIRD-PARTY.txt" $carpeta

# Un .qlplugin es un zip con los ficheros en la raíz.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$paquete = "$salida\QuickLook.Plugin.OfficeFluido.qlplugin"
if (Test-Path $paquete) { Remove-Item $paquete }
[IO.Compression.ZipFile]::CreateFromDirectory($carpeta, $paquete)
Get-Item $paquete | Select-Object FullName, Length
