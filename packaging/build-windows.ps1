# Gera o LenoShot para Windows (x64) em dist/: pasta, .zip e, com -Installer, o instalador .exe.
# Uso: powershell -ExecutionPolicy Bypass -File packaging/build-windows.ps1 [-NoAot] [-Installer]
#
# Por padrão compila com Native AOT, que requer as ferramentas de C++ do Visual Studio (carga de
# trabalho "Desenvolvimento para desktop com C++") para ligar o executável. Sem elas, use -NoAot:
# gera um executável único autocontido (maior e inicia um pouco mais devagar, mas não precisa de C++).
#
# -Installer gera também o instalador com o Inno Setup 6 (winget install JRSoftware.InnoSetup).
#
# O ffmpeg (usado na gravação de tela) vai junto do LenoShot.exe: o script baixa o build
# "essentials" do Gyan (uma vez só, guardado em dist/cache) e confere o SHA256. -NoFfmpeg deixa de
# fora; aí o usuário precisa instalar o ffmpeg por conta própria.
#
# O Tesseract (OCR de "Extrair texto") também vai junto, na pasta tesseract\: o script baixa o
# instalador do UB-Mannheim e os dados de idioma (português e inglês), confere o SHA256 de cada um e
# extrai só o necessário (precisa do 7-Zip, que já vem no GitHub Actions). -NoTesseract deixa de fora;
# aí o "Extrair texto" pede ao usuário que instale o Tesseract.
param([switch]$NoAot, [switch]$Installer, [switch]$NoFfmpeg, [switch]$NoTesseract)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # a barra de progresso deixa o download muito lento no PowerShell 5

# Versão do ffmpeg embutido. Ao trocar, atualize o hash (campo "digest" do arquivo na página da versão:
# https://github.com/GyanD/codexffmpeg/releases)
$ffmpegVersion = '9.0.2'
$ffmpegSha256 = '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba'

# Versão do Tesseract embutido (instalador do UB-Mannheim, extraído com o 7-Zip) e dados de idioma
# "fast" (tessdata_fast). Ao trocar, atualize os hashes (Get-FileHash -Algorithm SHA256 no arquivo baixado).
$tesseractVersion = '5.4.0.20240606'
$tesseractUrl = "https://github.com/UB-Mannheim/tesseract/releases/download/v5.4.0.20240606/tesseract-ocr-w64-setup-$tesseractVersion.exe"
$tesseractSha256 = 'c885fff6998e0608ba4bb8ab51436e1c6775c2bafc2559a19b423e18678b60c9'
$tesseractLicenseUrl = 'https://raw.githubusercontent.com/tesseract-ocr/tesseract/5.4.0/LICENSE'
$tesseractLicenseSha256 = 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30'
$tesseractLanguages = @(
    @{ Name = 'eng'; Sha256 = '7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2' },
    @{ Name = 'por'; Sha256 = 'c4932b937207a9514b7514d518b931a99938c02a28a5a5a553f8599ed58b7deb' }
)

# Baixa um arquivo para o cache (uma vez só) e confere o SHA256
function Get-Download($url, $path, $sha256) {
    if (-not (Test-Path $path) -or (Get-FileHash $path -Algorithm SHA256).Hash -ne $sha256) {
        Write-Host "==> Baixando $url"
        Invoke-WebRequest -Uri $url -OutFile "$path.part" -UseBasicParsing
        if ((Get-FileHash "$path.part" -Algorithm SHA256).Hash -ne $sha256) {
            Remove-Item "$path.part"
            throw "O arquivo baixado não confere com o SHA256 esperado ($url)"
        }
        Move-Item -Force "$path.part" $path
    }
}

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'LenoShot/LenoShot.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$name = "LenoShot_${version}_win-x64"
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish-win'
$out = Join-Path $dist $name
$zip = Join-Path $dist "$name.zip"
$setup = Join-Path $dist "$name-setup.exe"

# Procura o compilador do Inno Setup antes de compilar, para falhar logo se ele não existir
$iscc = $null
if ($Installer) {
    $iscc = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install JRSoftware.InnoSetup' }
}

Write-Host "==> LenoShot $version"
Remove-Item -Recurse -Force $publish, $out, $zip, $setup -ErrorAction SilentlyContinue

if ($NoAot) {
    Write-Host '==> Compilando (autocontido, sem Native AOT)'
    dotnet publish $project -c Release -r win-x64 -o $publish --nologo -v quiet --self-contained `
        -p:PublishAot=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
} else {
    Write-Host '==> Compilando (Native AOT)'
    dotnet publish $project -c Release -r win-x64 -o $publish --nologo -v quiet
}
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }

# Executável e bibliotecas nativas (sem os símbolos de depuração .pdb)
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $publish 'LenoShot.exe') $out
Get-ChildItem $publish -Filter '*.dll' | Copy-Item -Destination $out
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt')

if (-not $NoFfmpeg) {
    $ffmpegName = "ffmpeg-$ffmpegVersion-essentials_build"
    $cache = Join-Path $dist 'cache'
    $ffmpegZip = Join-Path $cache "$ffmpegName.zip"
    New-Item -ItemType Directory -Force $cache | Out-Null

    if (-not (Test-Path $ffmpegZip) -or (Get-FileHash $ffmpegZip -Algorithm SHA256).Hash -ne $ffmpegSha256) {
        Write-Host "==> Baixando o ffmpeg $ffmpegVersion"
        $url = "https://github.com/GyanD/codexffmpeg/releases/download/$ffmpegVersion/$ffmpegName.zip"
        Invoke-WebRequest -Uri $url -OutFile "$ffmpegZip.part" -UseBasicParsing
        if ((Get-FileHash "$ffmpegZip.part" -Algorithm SHA256).Hash -ne $ffmpegSha256) {
            Remove-Item "$ffmpegZip.part"
            throw "O ffmpeg baixado não confere com o SHA256 esperado ($url)"
        }
        Move-Item -Force "$ffmpegZip.part" $ffmpegZip
    }

    # Só o executável e a licença (o ffmpeg é GPL: a licença tem de ir junto)
    Write-Host '==> Incluindo o ffmpeg'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($ffmpegZip)
    try {
        $wanted = @{ "$ffmpegName/bin/ffmpeg.exe" = 'ffmpeg.exe'; "$ffmpegName/LICENSE" = 'ffmpeg-LICENSE.txt' }
        foreach ($entry in $archive.Entries) {
            if ($wanted.ContainsKey($entry.FullName)) {
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $out $wanted[$entry.FullName]), $true)
            }
        }
    } finally {
        $archive.Dispose()
    }
    if (-not (Test-Path (Join-Path $out 'ffmpeg.exe'))) { throw "ffmpeg.exe não encontrado em $ffmpegZip" }
}

if (-not $NoTesseract) {
    $cache = Join-Path $dist 'cache'
    New-Item -ItemType Directory -Force $cache | Out-Null
    $sevenZip = @(
        (Get-Command 7z.exe -ErrorAction SilentlyContinue).Source,
        "$env:ProgramFiles\7-Zip\7z.exe",
        "${env:ProgramFiles(x86)}\7-Zip\7z.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $sevenZip) { throw '7-Zip não encontrado (necessário para extrair o Tesseract). Instale com: winget install 7zip.7zip (ou use -NoTesseract)' }

    $tesseractSetup = Join-Path $cache "tesseract-ocr-w64-setup-$tesseractVersion.exe"
    Get-Download $tesseractUrl $tesseractSetup $tesseractSha256

    Write-Host '==> Incluindo o Tesseract (OCR)'
    $extract = Join-Path $dist 'tesseract-extract'
    Remove-Item -Recurse -Force $extract -ErrorAction SilentlyContinue
    & $sevenZip x -y "-o$extract" $tesseractSetup '-x!$PLUGINSDIR' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível extrair o instalador do Tesseract' }

    # Só o necessário para reconhecer texto: o executável, as bibliotecas e as configurações
    # (sem as ferramentas de treinamento, a documentação e o desinstalador)
    $tess = Join-Path $out 'tesseract'
    $tessdata = Join-Path $tess 'tessdata'
    New-Item -ItemType Directory -Force $tessdata | Out-Null
    Copy-Item (Join-Path $extract 'tesseract.exe') $tess
    Get-ChildItem $extract -Filter '*.dll' | Copy-Item -Destination $tess
    foreach ($sub in 'configs', 'tessconfigs') {
        $dir = Join-Path $extract "tessdata\$sub"
        if (Test-Path $dir) { Copy-Item $dir $tessdata -Recurse }
    }
    $ttf = Join-Path $extract 'tessdata\pdf.ttf'
    if (Test-Path $ttf) { Copy-Item $ttf $tessdata }

    foreach ($lang in $tesseractLanguages) {
        $file = Join-Path $cache "tessdata_fast-4.1.0-$($lang.Name).traineddata"
        Get-Download "https://github.com/tesseract-ocr/tessdata_fast/raw/4.1.0/$($lang.Name).traineddata" $file $lang.Sha256
        Copy-Item $file (Join-Path $tessdata "$($lang.Name).traineddata")
    }

    # O Tesseract é Apache 2.0: a licença tem de ir junto
    $licenseFile = Join-Path $cache 'tesseract-5.4.0-LICENSE'
    Get-Download $tesseractLicenseUrl $licenseFile $tesseractLicenseSha256
    Copy-Item $licenseFile (Join-Path $tess 'tesseract-LICENSE.txt')
    Remove-Item -Recurse -Force $extract

    # Teste de fumaça: se faltar alguma biblioteca ou idioma, o build falha aqui e não no usuário
    $langs = & (Join-Path $tess 'tesseract.exe') --tessdata-dir $tessdata --list-langs 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $langs -notmatch '(?m)^por\s*$' -or $langs -notmatch '(?m)^eng\s*$') {
        throw "O Tesseract embutido não funcionou:`n$langs"
    }
}

Write-Host '==> Empacotando (.zip)'
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
Write-Host ('    {0} ({1:N1} MB)' -f $zip, ((Get-Item $zip).Length / 1MB))

if ($Installer) {
    Write-Host '==> Gerando o instalador (Inno Setup)'
    & $iscc /Q "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$dist" (Join-Path $PSScriptRoot 'LenoShot.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup falhou' }
    Write-Host ('    {0} ({1:N1} MB)' -f $setup, ((Get-Item $setup).Length / 1MB))
}

Write-Host '==> Pronto'
