param([switch]$Cuda,[switch]$Source,[switch]$Evidence,[string]$ApplicationPath='artifacts/ImageQuickAI')
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
Add-Type -AssemblyName System.IO.Compression
function Archive($path,$root,$files,[string]$prefix){
    $root=(Resolve-Path -LiteralPath $root).Path.TrimEnd('\')+'\'
    $absolute=Join-Path $pwd $path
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
    Archive 'artifacts/ImageQuickAI-validation.zip' '.' $files ''
    return
}
if($Source){
    $files=@(Get-Item README.md,README.zh-CN.md,'.gitignore')
    $files+=Get-ChildItem -Recurse -File src,scripts,docs,samples,notices | Where-Object FullName -notmatch '\\(obj|bin|__pycache__)\\'
    Archive 'artifacts/ImageQuickAI-source.zip' '.' $files 'ImageQuickAI-source/'
    return
}
$out=$ApplicationPath
$files=Get-ChildItem -Recurse -File $out | Where-Object { $_.FullName -notmatch '\\(providers|licenses)\\cuda\\' -and $_.Name -notlike 'onnxruntime_profile__*.json' }
foreach($required in @('models/inpainting/lama.onnx','models/segmentation/u2netp.onnx','providers/cpu/onnxruntime.dll','providers/directml/DirectML.dll','libwebp.dll','libsharpyuv.dll','ImageQuickAI.exe','coreclr.dll')){
    if(!(Test-Path "$out/$required")){throw "Missing $required"}
}
Archive 'artifacts/ImageQuickAI-win-x64.zip' $out $files 'ImageQuickAI/'
if($Cuda){
    Copy-Item 'notices/cuda/*' 'assets/cuda/licenses' -Force
    $files=Get-ChildItem -Recurse -File 'assets/cuda'
    Archive 'artifacts/ImageQuickAI-CUDA12-win-x64.zip' 'assets/cuda' $files ''
}

