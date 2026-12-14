# Use a fresh PowerShell 7.6+ process for each build (WPF on .NET 10).
param([Parameter(Mandatory)][string]$ApplicationPath,[int]$Size=2048,[int]$Runs=5)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $ApplicationPath 'ImageQuickAI.dll')).Path)
function Get-StaticMethod($type,$name) {
    $assembly.GetType("ImageQuick.$type",$true).GetMethod($name,[Reflection.BindingFlags]'NonPublic,Static')
}
$source=(Get-StaticMethod Verification Pattern).Invoke($null,@($Size,$Size,$false))
$maskType=$assembly.GetType("ImageQuick.Mask")
$mask=[Activator]::CreateInstance($maskType,[object[]]@($Size,$Size))
$binding=[Reflection.BindingFlags]'NonPublic,Instance'
$maskType.GetMethod('Line',$binding).Invoke($mask,@([Windows.Point]::new(200,200),[Windows.Point]::new(300,300),41.0,$false))
$tests=[ordered]@{
    bounds=@($maskType.GetMethod('Bounds',$binding),$mask,@())
    equal=@((Get-StaticMethod Codec EqualPixels),$null,@($source,$source))
    background=@((Get-StaticMethod Effects Blur),$null,@($source,$mask,65,16,3,$false,$true,[Threading.CancellationToken]::None))
}
foreach($name in $tests.Keys){
    $method,$instance,$parameters=$tests[$name]
    $result=$method.Invoke($instance,$parameters)
    if($name -eq 'background'){
        $bytes=$result.GetType().GetProperty('Data').GetValue($result)
        Write-Output "patch SHA256 $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))"
    }
    $result=$null
    $times=@(); $allocations=@()
    foreach($n in 1..$Runs) {
        $watch=[Diagnostics.Stopwatch]::new()
        $start=[GC]::GetTotalAllocatedBytes($true)
        $watch.Start()
        $null=$method.Invoke($instance,$parameters)
        $watch.Stop()
        $allocations+=([GC]::GetTotalAllocatedBytes($true)-$start)
        $times+=$watch.Elapsed.TotalMilliseconds
    }
    $i=[int][Math]::Floor($Runs/2)
    Write-Output ("{0} {1}x{1} median {2:N3} ms, {3:N3} MiB managed allocated ({4} runs)" -f $name,$Size,($times|Sort-Object)[$i],(($allocations|Sort-Object)[$i]/1MB),$Runs)
}
