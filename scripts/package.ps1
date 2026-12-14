param([switch]$Cuda,[switch]$Source,[switch]$Evidence,[string]$ApplicationPath='artifacts/ImageQuickAI',[string[]]$UpdateFrom,[string]$OutputDirectory='artifacts')
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
Add-Type -AssemblyName System.IO.Compression
$null=New-Item -ItemType Directory -Force -Path $OutputDirectory
$OutputDirectory=(Resolve-Path -LiteralPath $OutputDirectory).Path
function Archive($path,$root,$files,[string]$prefix){
    $root=(Resolve-Path -LiteralPath $root).Path.TrimEnd('\')+'\'
    $absolute=Join-Path $OutputDirectory $path
    $tmp="$absolute.partial"
    $stream=[IO.File]::Open($tmp,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{
        $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
        try{foreach($file in $files){
            if(!$file.FullName.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){throw "Unexpected archive path $file"}
            $rel=$file.FullName.Substring($root.Length).Replace('\','/')
            $entry=$zip.CreateEntry($prefix+$rel,[IO.Compression.CompressionLevel]::Optimal)
            $target=$entry.Open()
            try{$inputFile=[IO.File]::OpenRead($file.FullName);try{$inputFile.CopyTo($target)}finally{$inputFile.Dispose()}}
            finally{$target.Dispose()}
        }}finally{$zip.Dispose()}
        $stream.Flush($true)
    }finally{$stream.Dispose()}
    Move-Item -LiteralPath $tmp -Destination $absolute -Force
}
if($Evidence){
    $files=@(Get-Item '验收报告.md')
    $files+=Get-ChildItem 'evidence/交付验证' -Recurse -File
    Archive 'ImageQuickAI-validation.zip' '.' $files ''
    return
}
if($Source){
    $files=@(Get-Item README.md,README.zh-CN.md,AGENTS.md,ARCHITECTURE.md,'.gitignore')
    $files+=Get-ChildItem -Recurse -File src,scripts,docs,samples,notices | Where-Object FullName -notmatch '\\(obj|bin|__pycache__)\\'
    Archive 'ImageQuickAI-source.zip' '.' $files 'ImageQuickAI-source/'
    return
}
$out=(Resolve-Path -LiteralPath $ApplicationPath).Path
if($OutputDirectory -eq $out -or $OutputDirectory.StartsWith($out+'\',[StringComparison]::OrdinalIgnoreCase)){
    throw 'Choose an output directory outside the application directory.'
}
$files=Get-ChildItem -Recurse -File -LiteralPath $out | Where-Object {
    $relative=$_.FullName.Substring($out.Length+1)
    $relative -notmatch '^\.imagequick-update[.-]' -and
        $relative -notmatch '^((providers|licenses)\\cuda|hardware-checks)\\' -and
        $_.Name -notmatch '^(onnxruntime_profile__.*\.json|settings\.json)$|\.(bak|tmp|partial)$'
}
foreach($required in @('models/inpainting/lama.onnx','models/segmentation/u2netp.onnx','providers/cpu/onnxruntime.dll','providers/directml/DirectML.dll','providers/directml/onnxruntime.dll','ImageQuickAI.dll','ImageQuickAI.deps.json','ImageQuickAI.runtimeconfig.json','libwebp.dll','libsharpyuv.dll','ImageQuickAI.exe','coreclr.dll')){
    if(!(Test-Path "$out/$required")){throw "Missing $required"}
}
if($UpdateFrom){
    # Each baseline is the ImageQuickAI directory extracted from a released portable ZIP.
    function AppVersion($directory){ ((Get-Item -LiteralPath (Join-Path $directory 'ImageQuickAI.exe')).VersionInfo.ProductVersion -split '\+')[0] }
    $target=(Resolve-Path -LiteralPath $out).Path
    $roots=@($UpdateFrom | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
    $changed=foreach($file in $files){
        $name=$file.FullName.Substring($target.Length+1)
        $digest=(Get-FileHash -LiteralPath $file.FullName).Hash
        foreach($root in $roots){
            $old=Join-Path $root $name
            if(!(Test-Path -LiteralPath $old -PathType Leaf) -or (Get-FileHash -LiteralPath $old).Hash -ne $digest){
                $file
                break
            }
        }
    }
    foreach($root in $roots){
        foreach($old in Get-ChildItem -LiteralPath $root -Recurse -File){
            $name=$old.FullName.Substring($root.Length+1)
            if(!(Test-Path -LiteralPath (Join-Path $target $name))){throw "Overlay cannot remove obsolete file: $name"}
        }
    }
    $from=($roots | ForEach-Object { 'v'+(AppVersion $_) }) -join '-'
    $path="ImageQuickAI-update-${from}-to-v$(AppVersion $target)-win-x64.zip"
    Archive $path $target $changed ''
    Get-Item -LiteralPath (Join-Path $OutputDirectory $path)
    return
}
Archive 'ImageQuickAI-win-x64.zip' $out $files 'ImageQuickAI/'
if($Cuda){
    Copy-Item 'notices/cuda/*' 'assets/cuda/licenses' -Force
    $files=Get-ChildItem -Recurse -File 'assets/cuda'
    Archive 'ImageQuickAI-CUDA12-win-x64.zip' 'assets/cuda' $files ''
}

