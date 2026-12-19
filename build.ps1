param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler=Join-Path $fx 'csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'The x64 .NET Framework compiler is missing.' }
    $refs=@('/r:System.Core.dll','/r:System.dll','/r:System.Drawing.dll','/r:System.Management.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll")
    $common=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/utf8output','/warn:4')+$refs
    New-Item -ItemType Directory -Path 'obj','dist' -Force | Out-Null
    function Invoke-OraeCompiler {
        & $compiler @common @args
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)." }
    }
    function Invoke-OraeCheck {
        & $args[0] @($args | Select-Object -Skip 1)
        if ($LASTEXITCODE -ne 0) { throw "Process failed ($LASTEXITCODE)." }
    }
    Invoke-OraeCompiler /target:exe /out:obj\Artwork.exe tests\Artwork.cs
    Invoke-OraeCheck .\obj\Artwork.exe obj\Orae.ico
    $assets=@('/resource:src\Main.xaml,Orae.Main.xaml','/win32icon:obj\Orae.ico','/win32manifest:src\Orae.manifest')
    if ($Test) {
        Invoke-OraeCompiler /target:exe /out:obj\ModeTests.exe src\WindowsDevice.cs src\Mode.cs src\Recovery.cs tests\ModeTests.cs
        Invoke-OraeCheck .\obj\ModeTests.exe
        Invoke-OraeCompiler /target:exe /out:obj\ChargeTests.exe src\ChargeControl.cs src\ChargeLink.cs tests\ChargeTests.cs
        Invoke-OraeCheck .\obj\ChargeTests.exe
        Invoke-OraeCompiler /target:exe /out:obj\Preview.exe /main:Orae.Preview @assets src\*.cs tests\ModeTests.cs tests\Preview.cs
        Invoke-OraeCheck .\obj\Preview.exe
        Invoke-OraeCompiler /target:exe /out:obj\StartupTests.exe /main:Orae.StartupTests @assets src\*.cs tests\ModeTests.cs tests\StartupTests.cs
        Invoke-OraeCheck .\obj\StartupTests.exe ac
        Invoke-OraeCheck .\obj\StartupTests.exe dc
        Invoke-OraeCompiler /target:exe /out:obj\Inspect.exe src\WindowsDevice.cs tests\Inspect.cs
        Invoke-OraeCheck .\obj\Inspect.exe
    }
    Invoke-OraeCompiler /target:winexe /out:dist\Orae.exe @assets src\*.cs
    if ($Test) {
        Invoke-OraeCompiler /target:exe /out:obj\Smoke.exe tests\Smoke.cs
        Invoke-OraeCheck .\obj\Smoke.exe .\dist\Orae.exe
    }
    Get-Item -LiteralPath .\dist\Orae.exe | Select-Object FullName,Length,LastWriteTime
}
finally { Pop-Location }

