param([switch]$Cuda)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
$cache='.build/downloads'
New-Item $cache -ItemType Directory -Force | Out-Null
function Fetch($url,$path,$hash=''){
    $null=New-Item (Split-Path $path) -ItemType Directory -Force
    if(!(Test-Path $path)){
        curl.exe --fail --silent --show-error --location --retry 3 --connect-timeout 20 $url -o "$path.part"
        if($LASTEXITCODE){throw "Download failed $url"}
        Move-Item -LiteralPath "$path.part" -Destination $path -Force
    }
    if($hash){
        $alg=if($hash.Length -eq 128){'SHA512'}else{'SHA256'}
        if((Get-FileHash $path -Algorithm $alg).Hash -ne $hash){throw "Digest mismatch $path"}
    }
}
function Unpack($zip,$dir){
    $null=New-Item $dir -ItemType Directory -Force
    tar.exe -xmf $zip -C $dir
    if($LASTEXITCODE){throw "Extract failed $zip"}
}
function Nuget($id,$v){
    $zip="$cache/$id.$v.nupkg"
    $hashes=Get-Content -Raw "$PSScriptRoot/package-hashes.json" | ConvertFrom-Json
    $hash=$hashes.PSObject.Properties["$id.$v.nupkg"].Value
    if(!$hash){throw "Unpinned package $id $v"}
    Fetch "https://api.nuget.org/v3-flatcontainer/$id/$v/$id.$v.nupkg" $zip $hash
    $dir=".build/packages/$id"
    Unpack $zip $dir
    return $dir
}
$ort='1.24.4'
$payload='assets'
if($Cuda){
    $provider=Nuget 'microsoft.ml.onnxruntime.gpu.windows' $ort
    $dst="$payload/cuda/providers/cuda"
    $null=New-Item $dst -ItemType Directory -Force
    Get-ChildItem "$provider/runtimes/win-x64/native/*.dll" | Where-Object Name -notmatch 'tensorrt' | Copy-Item -Destination $dst
    $lic="$payload/cuda/licenses"
    $null=New-Item $lic -ItemType Directory -Force
    Copy-Item "$provider/LICENSE*" $lic
    Copy-Item "$provider/ThirdPartyNotices.txt" "$lic/onnxruntime-ThirdPartyNotices.txt" -Force
    $packages=@{'nvidia-cuda-runtime-cu12'='12.8.90';'nvidia-cublas-cu12'='12.8.4.1';'nvidia-cufft-cu12'='11.3.3.83';'nvidia-cudnn-cu12'='9.10.2.21';'nvidia-cuda-nvrtc-cu12'='12.8.93'}
    foreach($id in $packages.Keys){
        $v=$packages[$id]
        Fetch "https://pypi.org/pypi/$id/$v/json" "$cache/$id.json"
        $whl=(Get-Content -Raw "$cache/$id.json" | ConvertFrom-Json).urls | Where-Object filename -like '*win_amd64.whl' | Select-Object -First 1
        if(!$whl){throw "Missing x64 wheel $id"}
        Fetch $whl.url "$cache/$($whl.filename)" $whl.digests.sha256
        $dir=".build/packages/$id"
        Unpack "$cache/$($whl.filename)" $dir
        Get-ChildItem $dir -Filter '*.dll' -Recurse | Copy-Item -Destination $dst
        Get-ChildItem $dir -Filter 'License*' -Recurse -File | Select-Object -First 1 | Copy-Item -Destination "$lic/$id.txt"
    }
    return
}
$zip="$cache/sdk.zip"
Fetch 'https://dotnetcli.blob.core.windows.net/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip' $zip '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
if(!(Test-Path '.build/sdk/.imagequick-complete')){
    Unpack $zip '.build/sdk'
    Set-Content '.build/sdk/.imagequick-complete' '10.0.404' -Encoding Ascii
}
$base="$payload/base"
Fetch 'https://huggingface.co/Carve/LaMa-ONNX/resolve/c3c0c9e468934d62e79c329e35d82dd09ff8c444/lama_fp32.onnx?download=true' "$cache/lama-original.onnx" '1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6'
& "$PSScriptRoot/apply-layout.ps1" -Source "$cache/lama-original.onnx" -Destination "$base/models/inpainting/lama.onnx"
Fetch 'https://huggingface.co/tomjackson2023/rembg/resolve/cd3a3d6767a7859efea31ef0f2f373582cf06d82/u2netp.onnx' "$base/models/segmentation/u2netp.onnx" '309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8'
$cpu=Nuget 'microsoft.ml.onnxruntime' $ort
$null=New-Item "$base/providers/cpu" -ItemType Directory -Force
Copy-Item "$cpu/runtimes/win-x64/native/onnxruntime.dll" "$base/providers/cpu" -Force
$dml=Nuget 'microsoft.ml.onnxruntime.directml' $ort
$directVersion=([xml](Get-Content -Raw (Get-ChildItem $dml -Filter '*.nuspec')[0].FullName)).package.metadata.dependencies.group.dependency | Where-Object id -eq 'Microsoft.AI.DirectML' | Select-Object -First 1 -ExpandProperty version
if(!$directVersion){$directVersion='1.15.4'}
$directVersion=$directVersion.Trim('[',']')
$dm=Nuget 'microsoft.ai.directml' $directVersion
$dst="$base/providers/directml"
$null=New-Item $dst -ItemType Directory -Force
Copy-Item "$dml/runtimes/win-x64/native/onnxruntime.dll" $dst
$native=Get-ChildItem $dm -Recurse -Filter DirectML.dll | Where-Object FullName -match '[\\/](x64|win-x64)-?(win)?[\\/]' | Select-Object -First 1
if(!$native){throw 'DirectML.dll missing'}
Copy-Item $native.FullName $dst
$webp=Nuget 'imazen.webp.nativeruntime.win-x64' '1.6.1'
Get-ChildItem $webp -Recurse -Include 'libwebp.dll','libsharpyuv.dll' | Copy-Item -Destination $base
Fetch 'https://aka.ms/Microsoft.VCLibs.x64.14.00.Desktop.appx' "$cache/vclibs.appx" 'b56a9101f706f9d95f815f5b7fa6efbac972e86573d378b96a07cff5540c5961'
Unpack "$cache/vclibs.appx" '.build/packages/vclibs'
Get-ChildItem '.build/packages/vclibs' -Include '*.dll' -Recurse | Where-Object Name -match '^(msvcp140|vcruntime140|concrt140)' | Copy-Item -Destination $base
$lic="$base/licenses"
$null=New-Item $lic -ItemType Directory -Force
foreach($item in @($cpu,$dm,$dml,$webp)){
    $sub="$lic/$(Split-Path $item -Leaf)"
    $null=New-Item $sub -ItemType Directory -Force
    Get-ChildItem $item -Recurse -File | Where-Object Name -match 'LICENSE|^NOTICE|ThirdParty' | Copy-Item -Destination $sub -Force
}
Fetch 'https://raw.githubusercontent.com/advimman/lama/main/LICENSE' "$lic/LaMa.txt"
Fetch 'https://raw.githubusercontent.com/xuebinqin/U-2-Net/master/LICENSE' "$lic/U2Net.txt"
Fetch 'https://visualstudio.microsoft.com/wp-content/uploads/2021/09/Visual-C-Runtime-2015-2022-License-1.docx' "$lic/Visual-C-Runtime-2015-2022.docx"
Fetch 'https://raw.githubusercontent.com/danielgatis/rembg/main/LICENSE.txt' "$lic/rembg.txt"
Copy-Item "$webp/*.nuspec" "$lic/imazen.webp.nativeruntime.win-x64/"
Fetch 'https://raw.githubusercontent.com/webmproject/libwebp/main/COPYING' "$lic/libwebp.txt"
Fetch 'https://huggingface.co/Carve/LaMa-ONNX/raw/c3c0c9e468934d62e79c329e35d82dd09ff8c444/README.md' "$lic/LaMa-ONNX.md"

