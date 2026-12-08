param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$recipe=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'lama-layout.json') | ConvertFrom-Json
if((Get-FileHash -LiteralPath $Source).Hash -ne $recipe.source){throw 'LaMa source digest mismatch'}
if((Test-Path $Destination) -and (Get-FileHash $Destination).Hash -eq $recipe.sha256){return}
$null=New-Item (Split-Path $Destination) -ItemType Directory -Force
$dest=[IO.File]::Create("$Destination.partial")
function Inflate([string]$value){
    $b=[Convert]::FromBase64String($value)
    $m=[IO.MemoryStream]::new($b,2,$b.Length-6)
    $z=[IO.Compression.DeflateStream]::new($m,[IO.Compression.CompressionMode]::Decompress)
    try{$z.CopyTo($dest)}finally{$z.Dispose();$m.Dispose()}
}
try{
    $inputFile=[IO.File]::OpenRead($Source)
    try{
        $buf=[byte[]]::new(1MB)
        foreach($op in $recipe.ops){
            if($op -is [string]){Inflate $op;continue}
            $inputFile.Position=$op[0]
            $left=$op[1]
            while($left -gt 0){$n=$inputFile.Read($buf,0,[Math]::Min($left,$buf.Length));if(!$n){throw 'Unexpected EOF'};$dest.Write($buf,0,$n);$left-=$n}
        }
    }finally{$inputFile.Dispose()}
}finally{$dest.Dispose()}
if((Get-FileHash -LiteralPath "$Destination.partial").Hash -ne $recipe.sha256){throw 'Adapted model digest mismatch'}
Move-Item -Force -LiteralPath "$Destination.partial" -Destination $Destination

