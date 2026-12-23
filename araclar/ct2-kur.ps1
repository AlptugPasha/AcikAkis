# SPDX-License-Identifier: AGPL-3.0-only
# Ücretsiz çevrimdışı çeviri motorunu (gömülü Python 3.12 + CTranslate2) AcikAkis.exe'nin yanındaki ct2 klasörüne kurar.
# Dosyalar python.org ve PyPI'den değiştirilmeden iner; her birinin SHA-256 özeti denetlenir. Yönetici izni gerekmez.
param([string]$Hedef = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$ct2 = Join-Path ([IO.Path]::GetFullPath($Hedef)) 'ct2'
$worker = Join-Path $ct2 'worker.py'
$requirements = Join-Path $ct2 'requirements.txt'
if (-not (Test-Path $worker) -or -not (Test-Path $requirements)) { throw "ct2\worker.py bulunamadı: betiği AcikAkis.exe'nin yanından çalıştırın." }
$temp = Join-Path ([IO.Path]::GetTempPath()) ('acikakis-ct2-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $temp | Out-Null
function Get-Verified([string]$Url, [string]$Sha256, [string]$Name) {
    $file = Join-Path $temp $Name
    Invoke-WebRequest $Url -OutFile $file -UseBasicParsing
    if ((Get-FileHash -Algorithm SHA256 $file).Hash -ne $Sha256) { throw "$Name dosyasının özeti tutmuyor; kurulum durdu." }
    $file
}
try {
    'Python indiriliyor…'
    $zip = Get-Verified 'https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip' '4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3' 'python.zip'
    Expand-Archive -LiteralPath $zip -DestinationPath $ct2 -Force
    Set-Content -LiteralPath (Join-Path $ct2 'python312._pth') -Value @('python312.zip', '.', 'Lib\site-packages', 'import site') -Encoding ascii
    $pip = Get-Verified 'https://files.pythonhosted.org/packages/81/58/267b69da183283de67d6f1567dca30b7725f556a5a96451a096e426097e4/pip-26.3.1-py3-none-any.whl' '5a08f47025d7d2502ca1434017098ba9ad26ab253cbfde8065aa4accc0d22afb' 'pip-26.3.1-py3-none-any.whl'
    'CTranslate2 indiriliyor…'
    $python = Join-Path $ct2 'python.exe'
    & $python "$pip/pip" install --disable-pip-version-check --no-cache-dir --no-warn-script-location --no-deps --require-hashes --only-binary=:all: --upgrade --target (Join-Path $ct2 'Lib\site-packages') -r $requirements
    if ($LASTEXITCODE -ne 0) { throw 'CTranslate2 kurulamadı.' }
    $version = & $python -c 'import ctranslate2; print(ctranslate2.__version__)'
    if ($LASTEXITCODE -ne 0) { throw 'CTranslate2 açılamadı. Visual C++ Redistributable x64 kurulu olmalı: https://aka.ms/vs/17/release/vc_redist.x64.exe' }
    "Tamam: ücretsiz çeviri motoru hazır (CTranslate2 $version)."
}
finally { Remove-Item -LiteralPath $temp -Recurse -Force }
