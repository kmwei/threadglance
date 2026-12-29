param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    if (!(Test-Path -LiteralPath $compiler)) { throw 'Windows x64 with .NET Framework 4.8 is required.' }
    New-Item -ItemType Directory -Force -Path dist | Out-Null
    $flags = @('/nologo','/platform:x64','/codepage:65001','/optimize+','/warn:4',
        "/lib:$framework\WPF",'/r:System.Core.dll','/r:System.Web.Extensions.dll',
        '/r:System.Runtime.Serialization.dll','/r:System.Xaml.dll','/r:System.Windows.Forms.dll',
        '/r:System.Drawing.dll','/r:WindowsBase.dll','/r:PresentationFramework.dll','/r:PresentationCore.dll')
    New-Item -ItemType Directory -Force -Path .runs | Out-Null
    & $compiler /nologo /t:exe /out:.runs\Brand.exe /r:System.Drawing.dll Brand.cs
    if ($LASTEXITCODE) { throw 'Icon compiler failed.' }
    & .\.runs\Brand.exe .runs\ThreadGlance.ico
    if ($LASTEXITCODE) { throw 'Icon generator failed.' }
    & $compiler @flags /win32icon:.runs\ThreadGlance.ico /t:winexe /out:dist\ThreadGlance.exe /win32manifest:app.manifest Window.cs Platform.cs Monitor.cs
    if ($LASTEXITCODE) { throw 'ThreadGlance build failed.' }
    if ($Test) {
        New-Item -ItemType Directory -Force -Path .runs | Out-Null
        foreach ($name in @('Platform','Monitor')) {
            $output = ".runs\$($name)Tests.exe"
            & $compiler @flags /t:exe "/out:$output" "$name.cs" "tests\$($name)Tests.cs"
            if ($LASTEXITCODE) { throw "$name tests failed." }
            & ".\$output"
            if ($LASTEXITCODE) { throw "$name tests failed." }
        }
    }
    Get-Item dist\ThreadGlance.exe | Select-Object Name, Length
} finally {
    Pop-Location
}
