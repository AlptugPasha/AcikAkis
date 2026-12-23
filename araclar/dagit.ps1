# SPDX-License-Identifier: AGPL-3.0-only
# AçıkAkış'ı dagitim\AcikAkis klasörüne çıkarır (kendi .NET'iyle, win-x64). -Zip verilirse yayın dosyasını da üretir.
param([string]$Out = (Join-Path $PSScriptRoot '..\dagitim\AcikAkis'), [switch]$Zip)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Out = [IO.Path]::GetFullPath($Out)
if (-not (Test-Path (Join-Path $root 'windows\native\bin\couchsubs_native.dll'))) { throw 'Önce araclar/yerel-derle.sh ile couchsubs_native.dll üretin.' }
if (Get-Process AcikAkis -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Out, 'OrdinalIgnoreCase') }) { throw "AçıkAkış açık ($Out); kapatıp yeniden deneyin." }

dotnet publish (Join-Path $root 'windows\src\CouchSubs.App') -c Release -r win-x64 --self-contained -o $Out -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish başarısız ($LASTEXITCODE)" }

# Microsoft'un kapalı kaynaklı DirectML.dll'i AGPL paketine konmaz: Windows'un kendi kopyası (System32) kullanılır.
Get-ChildItem $Out -Recurse -File -Include 'DirectML*' | Remove-Item
Get-ChildItem $Out -Recurse -File -Include '*.pdb' | Remove-Item

$ct2 = New-Item -ItemType Directory -Force (Join-Path $Out 'ct2')
Copy-Item (Join-Path $root 'windows\ct2\worker.py'), (Join-Path $root 'windows\ct2\requirements.txt') $ct2 -Force
Copy-Item (Join-Path $PSScriptRoot 'ct2-kur.ps1') $Out -Force
"Dağıtım: $Out"
if ($Zip) {
    if (Test-Path (Join-Path $ct2 'python.exe')) { throw 'ct2 kurulu bir klasörden yayın zip üretilmez; boş bir -Out verin.' }
    $file = "$Out.zip"
    Compress-Archive -Path $Out -DestinationPath $file -Force
    "Zip: $file"
}
