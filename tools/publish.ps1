# 一键发布：编译 → 测试 → 备份用户配置 → 发布单文件 exe → 恢复配置
# 用法（在仓库根目录）：powershell -ExecutionPolicy Bypass -File tools/publish.ps1
#    -SkipTests  跳过测试（仅改动文档时）
#    -Configuration  默认 Release
[CmdletBinding()]
param(
    [switch] $SkipTests,
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$sln = Join-Path $root 'ApkInstaller.sln'
$project = Join-Path $root 'src\ApkInstaller\ApkInstaller.csproj'
$publishDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\publish'))
$configPath = Join-Path $publishDir 'appsettings.json'
$template = Join-Path $root 'src\ApkInstaller\appsettings.json'

function Step([string] $message) {
    Write-Host "`n=== $message ===" -ForegroundColor Cyan
}

Step '编译解决方案'
& dotnet build $sln -c $Configuration --nologo -v q
if ($LASTEXITCODE -ne 0) { throw '编译失败，已停止发布' }

if (-not $SkipTests) {
    Step '运行测试'
    & dotnet test $sln --no-build -c $Configuration --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw '测试未通过，已停止发布' }
}

# 单文件 exe 被正在运行的程序占用时发布会失败，先关掉
Get-Process ApkInstaller -ErrorAction SilentlyContinue | Stop-Process -Force

# 备份用户配置（publish/appsettings.json 里是用户自己的 APK 目录等设置）
$backup = $null
if (Test-Path $configPath) {
    $backup = [IO.Path]::GetTempFileName()
    Copy-Item $configPath $backup -Force
    Write-Host "已备份用户配置：$configPath"
}

Step '发布单文件程序'
try {
    & dotnet publish $project -c $Configuration -o $publishDir --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw '发布失败' }
}
finally {
    # 无论发布成功与否都恢复配置，避免一次失败把用户配置弄丢
    if ($backup) {
        Copy-Item $backup $configPath -Force
        Remove-Item $backup -Force
        Write-Host '已恢复用户配置'
    }
    elseif (-not (Test-Path $configPath)) {
        Copy-Item $template $configPath
        Write-Host 'publish 目录原先没有配置，已写入模板 appsettings.json'
    }
}

$exe = Join-Path $publishDir 'ApkInstaller.exe'
$sizeMB = [math]::Round((Get-Item $exe).Length / 1MB, 1)
$version = (Get-Item $exe).VersionInfo.ProductVersion
Write-Host "`n完成：$exe" -ForegroundColor Green
Write-Host "版本 $version，大小 $sizeMB MB；用户配置保持不变。"
