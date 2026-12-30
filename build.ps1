# SatControl 一键打包脚本（本地包 + GitHub 脱敏包）
# 用法：
#   .\build.ps1                 # 用 csproj 里现有版本号打包
#   .\build.ps1 -Version 0.0.7  # 同时把 Form1.cs 的 AppVersion 与 csproj 的三处版本号改成 0.0.7
#   .\build.ps1 -Version 0.0.7 -Release  # 打包后再按 GitHub 规则建 Release 并上传资产（需 -Token 或 $env:GITHUB_TOKEN）
# 产出：
#   dist\SatControl_V<版本>_win-x86_local\   本地包（含真实 peizhi.ini，自用）
#   dist\SatControl_V<版本>_win-x86.zip      GitHub 脱敏包（地址/用户/密码清空，配置用 peizhi.example.ini）
# 说明：不清 bin/obj 也不动源码逻辑，只做版本号替换 → publish → 脱敏 → 压缩 → 可选发布。

param(
    [string]$Version = '',
    [switch]$Release,
    [string]$Token = $env:GITHUB_TOKEN,
    [string]$BuildDate = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root 'SatControl.csproj'
$form = Join-Path $root 'Form1.cs'
$dist = Join-Path $root 'dist'

function Write-Step([string]$s) { Write-Host ("==> " + $s) -ForegroundColor Cyan }

# ---------- 1. 版本号 ----------
$cur = (Select-String -Path $proj -Pattern '<Version>([\d\.]+)</Version>').Matches[0].Groups[1].Value
if ($Version) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "版本号格式应为 x.y.z：$Version" }
    $cur = $Version
}
$ver4 = "$cur.0"
Write-Step "版本 V$cur（程序集 $ver4）"

if ($Version) {
    $txt = Get-Content -LiteralPath $proj -Raw -Encoding UTF8
    $txt = [regex]::Replace($txt, '<Version>[\d\.]+</Version>', "<Version>$cur</Version>")
    $txt = [regex]::Replace($txt, '<AssemblyVersion>[\d\.]+</AssemblyVersion>', "<AssemblyVersion>$ver4</AssemblyVersion>")
    $txt = [regex]::Replace($txt, '<FileVersion>[\d\.]+</FileVersion>', "<FileVersion>$ver4</FileVersion>")
    Set-Content -LiteralPath $proj -Value $txt -Encoding UTF8 -NoNewline
    (Get-Content -LiteralPath $form -Raw -Encoding UTF8) `
        -replace 'AppVersion\s*=\s*"V[\d\.]+"', "AppVersion = `"V$cur`"" |
        Set-Content -LiteralPath $form -Encoding UTF8 -NoNewline
    Write-Step "已写入版本号（Form1.cs AppVersion / csproj Version）"
}

# ---------- 2. publish ----------
$outDir = Join-Path $dist "SatControl_V${cur}_win-x86_local"
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
Write-Step "dotnet publish → $outDir"
& dotnet publish $proj -c Release -r win-x86 --self-contained true -o $outDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败' }

$exe = Join-Path $outDir 'BH8QYZ的业余卫星追踪软件.exe'
if (-not (Test-Path $exe)) { throw "找不到主程序：$exe" }
$fv = (Get-Item $exe).VersionInfo.FileVersion
Write-Step "主程序 FileVersion=$fv"

# ---------- 3. 本地包：保持真实配置，仅补版本说明 ----------
$files = (Get-ChildItem -LiteralPath $outDir -Recurse -File).Count
$sizeMb = [math]::Round(((Get-ChildItem -LiteralPath $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Step "本地包：$files 个文件 / $sizeMb MB"

# ---------- 4. GitHub 脱敏包 ----------
$zip = Join-Path $dist "SatControl_V${cur}_win-x86.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
$stage = Join-Path $dist "_stage_v${cur}"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item -Path $outDir -Destination $stage -Recurse
Write-Step "脱敏：清空视频地址/用户/密码，配置改为 peizhi.example.ini"

$ini = Join-Path $stage 'peizhi.ini'
$ex = Join-Path $stage 'peizhi.example.ini'
$exRepo = Join-Path $root 'peizhi.example.ini'
if (Test-Path $exRepo) {
    # 用仓库里的干净模板（坐标/端口/型号均为占位）覆盖，避免只有“清账号密码”时把本机坐标、串口、型号带进公开包
    Copy-Item -LiteralPath $exRepo -Destination $ini -Force
}
elseif (Test-Path $ex) { Copy-Item -LiteralPath $ex -Destination $ini -Force }
# 最后统一清扫一遍：账号、密码、地址、坐标、电台型号与端口一律置空/占位
if (Test-Path $ini) {
    (Get-Content -LiteralPath $ini -Raw -Encoding UTF8) `
        -replace '(?m)^地址=.*$', '地址=:554/live/ch00_0' `
        -replace '(?m)^用户=.*$', '用户=' `
        -replace '(?m)^密码=.*$', '密码=' `
        -replace '(?m)^纬度=.*$', '纬度=0' `
        -replace '(?m)^经度=.*$', '经度=0' `
        -replace '(?m)^型号=.*$', '型号=' `
        -replace '(?m)^端口=.*$', '端口=' `
        -replace '(?m)^协议=.*$', '协议=' `
        -replace '(?m)^Rig编号=.*$', 'Rig编号=' |
        Set-Content -LiteralPath $ini -Encoding UTF8
}
# 运行期产物一律不进 zip：解码图、抓拍、日志、临时段
foreach ($p in @('video', 'sstv\incoming\*.png', 'logs')) {
    $t = Join-Path $stage $p
    if (Test-Path $t) { Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue }
}
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force
$zipSize = (Get-Item $zip).Length
Write-Step ("脱敏包：{0} ({1:N0} B)" -f $zip, $zipSize)

# ---------- 5. 可选：GitHub Release ----------
if ($Release) {
    if (-not $Token) { throw '缺少 GitHub PAT：用 -Token 或 $env:GITHUB_TOKEN（classic PAT 需勾 repo）' }
    $owner = 'bh8qyz'; $repo = 'bh8qyz-satcontrol'; $tag = "v$cur"
    $notesPath = Join-Path $root "release_notes_v$cur.md"
    $notes = if (Test-Path $notesPath) { Get-Content -LiteralPath $notesPath -Raw -Encoding UTF8 }
             else { "SatControl V$cur（$BuildDate）" }
    $headers = @{ 'Authorization' = "token $Token"; 'Accept' = 'application/vnd.github+json'; 'User-Agent' = 'satcontrol-build' }

    Write-Step "创建 Release $tag"
    $body = @{ tag_name = $tag; target_commitish = 'main'; name = "SatControl V$cur"; body = $notes; prerelease = $false; draft = $false } | ConvertTo-Json -Depth 5
    $rel = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$owner/$repo/releases" -Headers $headers -ContentType 'application/json' -Body $body -TimeoutSec 30
    Write-Step ("release id=" + $rel.id + " " + $rel.html_url)

    $assetName = Split-Path $zip -Leaf
    $upload = "https://uploads.github.com/repos/$owner/$repo/releases/$($rel.id)/assets?name=$assetName"
    $bytes = [System.IO.File]::ReadAllBytes($zip)
    $asset = Invoke-RestMethod -Method Post -Uri $upload -Headers ($headers + @{ 'Content-Type' = 'application/zip' }) -Body $bytes -TimeoutSec 900
    Write-Step ("asset=" + $asset.name + " " + $asset.size + " B " + $asset.browser_download_url)
}

Write-Step "完成：V$cur"
