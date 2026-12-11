param([switch]$Fetch,[switch]$Cuda,[switch]$Pack,[string]$Destination='artifacts/ImageQuickAI')
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
if($Fetch){& ./scripts/fetch.ps1;if($Cuda){& ./scripts/fetch.ps1 -Cuda}}
$env:DOTNET_CLI_HOME="$pwd/.build/home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_NOLOGO='1'
$sdk="$pwd/.build/sdk/dotnet.exe"
if(!(Test-Path $sdk)){throw 'Run build.ps1 -Fetch first.'}
$out=$Destination
if($Pack -and $Destination -ne 'artifacts/ImageQuickAI'){throw 'Pack uses the standard release destination'}
if(!(Test-Path 'src/obj/project.assets.json') -or $Fetch -or
   (Get-Item 'src/ImageQuickAI.csproj').LastWriteTimeUtc -gt (Get-Item 'src/obj/project.assets.json').LastWriteTimeUtc){
    & $sdk restore src/ImageQuickAI.csproj --packages .build/nuget -p:SelfContained=true
    if($LASTEXITCODE){throw 'Restore failed'}
}
& $sdk publish src/ImageQuickAI.csproj -c Release -r win-x64 --self-contained true --no-restore -o $out
if($LASTEXITCODE){throw 'Compilation failed'}
Copy-Item 'assets/base/*' $out -Recurse -Force
Copy-Item '.build/sdk/LICENSE.txt' "$out/licenses/dotnet-LICENSE.txt" -Force
Copy-Item '.build/sdk/ThirdPartyNotices.txt' "$out/licenses/dotnet-ThirdPartyNotices.txt" -Force
Copy-Item 'notices/base/*' "$out/licenses" -Force
# Use the exact runtime and managed packages restored for this publish.
$deps=Get-Content -Raw "$out/ImageQuickAI.deps.json" | ConvertFrom-Json
foreach($entry in $deps.libraries.PSObject.Properties){
    if($entry.Value.type -notin @('package','runtimepack')){continue}
    $packagePath=$entry.Name.ToLowerInvariant() -replace '^runtimepack\.',''
    $packageDir=Join-Path '.build/nuget' $packagePath
    if(!(Test-Path -LiteralPath $packageDir)){throw "Missing restored notices for $packagePath"}
    $notices=Get-ChildItem -LiteralPath $packageDir -File | Where-Object Name -match '^(license|third[-]?party[-]?notices|privacy)(\..*)?$'
    if($packagePath -eq 'microsoft.windows.sdk.net.ref/10.0.19041.57'){
        # This targeting pack declares its license by URL in the NuGet manifest.
        $notices=Get-Item 'notices/windows-sdk/License.rtf'
    }
    if(!$notices){throw "No license or notices found in $packagePath"}
    $target=New-Item -Path "$out/licenses/$packagePath" -ItemType Directory -Force
    $notices | Copy-Item -Destination $target.FullName -Force
}
if($Cuda){
    if(!(Test-Path 'assets/cuda/providers/cuda/onnxruntime_providers_cuda.dll')){throw 'Fetch the CUDA extension first'}
    $null=New-Item "$out/providers/cuda","$out/licenses/CUDA" -ItemType Directory -Force
    robocopy assets/cuda/providers/cuda "$out/providers/cuda" /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if($LASTEXITCODE -ge 8){throw 'CUDA copy failed'}
    Copy-Item 'notices/cuda/*' 'assets/cuda/licenses' -Force
    Copy-Item 'assets/cuda/licenses/*' "$out/licenses/CUDA" -Force
}
if(Test-Path 'docs/*'){Copy-Item 'docs/*' $out -Recurse -Force}
if($Pack){ & "$PSScriptRoot/package.ps1" -Cuda:$Cuda }
