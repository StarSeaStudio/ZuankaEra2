# Downloads the local story model for ZuankaEraWinter into this folder:
#   bin\        llama.cpp (Windows CPU build) - runs the model
#   model.gguf  Qwen3-1.7B, 4-bit (about 1.1 GB) - writes the Chinese scenes
# Run:  powershell -ExecutionPolicy Bypass -File LLM\setup.ps1
# Safe to run again: it skips what is already there and resumes a broken model download.

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$here  = $PSScriptRoot
$bin   = Join-Path $here 'bin'
$model = Join-Path $here 'model.gguf'

# ---------- llama.cpp ----------
$server = Get-ChildItem -Path $bin -Filter 'llama-server.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $server) {
    Write-Host 'Looking for the newest llama.cpp Windows CPU build...'
    $releases = Invoke-RestMethod 'https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10' -Headers @{ 'User-Agent' = 'zuanka-setup' }
    $asset = $null
    foreach ($r in $releases) {
        $asset = $r.assets | Where-Object { $_.name -match '^llama-b\d+-bin-win-cpu-x64\.zip$' } | Select-Object -First 1
        if ($asset) { break }
    }
    if (-not $asset) { throw 'Could not find llama-bXXXX-bin-win-cpu-x64.zip. Download it by hand from https://github.com/ggml-org/llama.cpp/releases and unzip it into LLM\bin' }

    $zip = Join-Path $here $asset.name
    Write-Host "Downloading $($asset.name)..."
    curl.exe -L --fail -o $zip $asset.browser_download_url
    if ($LASTEXITCODE -ne 0) { throw 'llama.cpp download failed' }
    Expand-Archive -Path $zip -DestinationPath $bin -Force
    Remove-Item $zip
    Write-Host 'llama.cpp ready.'
} else {
    Write-Host "llama.cpp already here: $($server.FullName)"
}

# ---------- model ----------
if (-not (Test-Path $model)) {
    $part = "$model.part"
    $urls = @(
        'https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf',
        'https://hf-mirror.com/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf'
    )
    $ok = $false
    foreach ($u in $urls) {
        Write-Host "Downloading model (1.1 GB) from $u ..."
        curl.exe -L --fail -C - -o $part $u
        if ($LASTEXITCODE -eq 0) { $ok = $true; break }
        Write-Host 'That source failed, trying the next one...'
    }
    if (-not $ok) { throw 'Model download failed from every source. Run this script again to resume.' }
    Move-Item $part $model
    Write-Host 'Model ready.'
} else {
    Write-Host 'Model already here.'
}

Write-Host 'Done. Press F9 in a race (with RaceStoryRecorder on the car) to generate a scene.'
