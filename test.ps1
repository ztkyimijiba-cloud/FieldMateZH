[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ProgramR3)

$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $ProgramR3).ProviderPath
$source=Join-Path $PSScriptRoot 'src'
$target="$PSScriptRoot\work\test-"+[guid]::NewGuid().ToString('N')
$plug="$target\FieldMateZH"
$program="$target\ProgramR3"
[void][IO.Directory]::CreateDirectory($plug)
[void][IO.Directory]::CreateDirectory("$program\zh_FMPatchBackup")
Copy-Item -LiteralPath "$PSScriptRoot\dist\FieldMateZH\FieldMate中文插件.exe" -Destination $plug
foreach($file in 'FMFieldMate.exe','FM.Resource.dll','Yokogawa.IA.Function.LoopTest.Res.dll','Yokogawa.IA.Function.ZeroAdjust.Resources.dll','zh_FMPatchBackup\FM.Resource.resources.dll'){
 Copy-Item -LiteralPath "$root\$file" -Destination "$program\$file"
}
& "$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x86 /codepage:65001 "/out:$plug\Test.exe" "$source\Test.cs"
if($LASTEXITCODE){throw 'Cannot compile probe'}
$p=Start-Process -FilePath "$plug\Test.exe" -WorkingDirectory $plug -PassThru -WindowStyle Hidden -Wait
$plug
Get-Content -LiteralPath "$plug\result.txt" -Encoding UTF8
if($p.ExitCode -ne 0){throw "Tests failed $($p.ExitCode)"}
