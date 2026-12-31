[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ProgramR3)

$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $ProgramR3).ProviderPath
$source=Join-Path $PSScriptRoot 'src'
$compiler="$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe"
$main='FM.Resource'
$loop='Yokogawa.IA.Function.LoopTest.Res'
$zero='Yokogawa.IA.Function.ZeroAdjust.Resources'
$official='zh_FMPatchBackup\FM.Resource.resources.dll'
$files=[ordered]@{
 'FMFieldMate.exe'='8C3888F7675787B64EC65435701AB4163AC7645F31288AE7F598D6F5B31CBD9D'
 'FM.Resource.dll'='EEB6962C1682A969703C29AC919A621F25C26C1C5397ABB46A41DA9AC586362C'
 'Yokogawa.IA.Function.LoopTest.Res.dll'='82079EF7A22745F6C7E0377C10B735D526070C79FE38069F23CDD71AC0081EF5'
 'Yokogawa.IA.Function.ZeroAdjust.Resources.dll'='3D6ACD3F87E3F5AD0832921E25EF01E66650686CCE2D24F455D8B22C49BEB6AA'
 $official='B0B5A28E9EB9EB28835566CF9F087D3E5B4AC4B72BF40D038F1FE2CB4A91BA52'
}
foreach($f in $files.Keys){
 if((Get-FileHash -LiteralPath "$root\$f").Hash -ne $files[$f]){ throw "Unsupported file $f" }
}
function Read-Strings($path,$name) {
 $bytes=[IO.File]::ReadAllBytes("$root\$path")
 $hash=[Security.Cryptography.SHA256]::Create()
 try {
  if([BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-','') -ne $files[$path]){throw "Unexpected file $path"}
 }finally{$hash.Dispose()}
 $a=[Reflection.Assembly]::Load($bytes)
 $rr=[Resources.ResourceReader]::new($a.GetManifestResourceStream($name))
 $h=@{}; $i=$rr.GetEnumerator()
 try {
  while($i.MoveNext()){
   $t=$null;$b=$null;$rr.GetResourceData($i.Key,[ref]$t,[ref]$b)
   if($t -ne 'ResourceTypeCode.String'){continue}
   $h[$i.Key]=[IO.BinaryReader]::new([IO.MemoryStream]::new($b)).ReadString()
  }
 }finally{$rr.Dispose()}
 return $h
}
function Set-Translations($out,$original,$file){
 $seen=@{}
 foreach($line in Get-Content -LiteralPath $file -Encoding UTF8){
  $key,$value=$line -split '=',2
  if(($original.Keys -cnotcontains $key) -or !$value -or $seen.ContainsKey($key)){throw "Invalid or duplicate $key"}
  $out[$key]=$value.Replace('\n',"`r`n")
  $seen[$key]=1
 }
 "Reviewed/additional rows in $file = $($seen.Count)"
}
function Get-FormatTokens([string]$s){
 ([regex]::Matches($s,'\{[^}]*\}').Value | Sort-Object) -join ','
}
$outDir="$PSScriptRoot\build"
[void][IO.Directory]::CreateDirectory($outDir)
$base=@{}; $local=@{}
foreach($name in $main,$loop,$zero){
 $base[$name]=Read-Strings "$name.dll" "$name.Properties.Resources.resources"
 $local[$name]=@{}
}
$old=Read-Strings $official 'FM.Resource.Properties.Resources.zh.resources'
foreach($key in $old.Keys){
 if($old[$key] -match '[\u4e00-\u9fff]' -and $key -notmatch '^HIST_|^Msg_ZeroAdjLog|AuditTrailMessage'){$local[$main][$key]=$old[$key]}
}
Set-Translations $local[$main] $base[$main] "$source\main.txt"
Set-Translations $local[$zero] $base[$zero] "$source\zero.txt"
foreach($key in $base[$loop].Keys){
 if($key -in 'LoopTestConfiguration','PercentageSymbol','PercentageFormat','LRV','URV'){continue}
 $ref="InputLoopCheck$key"
 if($key -eq 'InputLoopCheck'){$ref='Common_InputLoopCheck'}
 if(!$local[$main].ContainsKey($ref)){throw "Missing $key"}
 $local[$loop][$key]=$local[$main][$ref]
}
$local[$loop]['ReservedNameError']='此名称由系统保留。请输入其他名称。'
$local[$loop]['Minute']='分钟'
$code=@('internal static class Package {','internal static readonly string[,] Originals = {')
foreach($f in $files.Keys){$code+=' {@"'+$f+'","'+$files[$f]+'"},'}
$code+='}; internal static readonly string[,] Payload = {'
$options=@()
foreach($name in $main,$loop,$zero){
 $dst=$local[$name]; $src=$base[$name]
 $rn="$name.Properties.Resources.zh.resources"
 $writer=[Resources.ResourceWriter]::new("$outDir\$rn")
 try {
  foreach($k in ($dst.Keys | Sort-Object)){
   if($src.Keys -cnotcontains $k -or [string]::IsNullOrWhiteSpace($dst[$k])){throw "Unknown or empty $k"}
   if((Get-FormatTokens $src[$k]) -cne (Get-FormatTokens $dst[$k])){throw "Placeholder mismatch $k"}
   if($src[$k] -match '_([A-Za-z])' -and $dst[$k] -notmatch ('_'+$Matches[1])){throw "Hotkey mismatch $k"}
   if($dst[$k] -match '[{}]'){[void][string]::Format($dst[$k],[object[]]@(1,2,3,4,5,6))}
   $writer.AddResource($k,[string]$dst[$k])
  }
 }finally{$writer.Close()}
 $sat="$name.resources.dll"
 $metadata='[assembly:System.Reflection.AssemblyVersion("1.0.0.0")][assembly:System.Reflection.AssemblyCulture("zh")]'
 Set-Content "$outDir\satellite.cs" $metadata -Encoding ASCII
 & $compiler /nologo /target:library /optimize+ "/out:$outDir\$sat" "/resource:$outDir\$rn,$rn" "$outDir\satellite.cs"
 if($LASTEXITCODE){throw 'Build satellite failed'}
 $code+=' {"'+$sat+'","'+(Get-FileHash "$outDir\$sat").Hash+'","'+$dst.Count+'"},'
 $options+="/resource:$outDir\$sat,$sat"
 "$name translated $($dst.Count) / $($src.Count)"
}
$code+='}; }'
$code | Set-Content "$outDir\Package.cs" -Encoding ASCII
$dist=Join-Path $PSScriptRoot 'dist\FieldMateZH'
[void][IO.Directory]::CreateDirectory($dist)
$manager=Join-Path $dist 'FieldMate中文插件.exe'
& $compiler /nologo /platform:x86 /target:winexe /optimize+ /codepage:65001 "/out:$manager" @options "$outDir\Package.cs" "$source\Manager.cs"
if($LASTEXITCODE){throw 'Build manager failed'}
Get-FileHash -LiteralPath $manager
