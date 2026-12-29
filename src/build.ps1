# PurePic 一键构建脚本（无需安装 .NET SDK，仅使用 Windows 自带的 .NET Framework 4.8 C# 编译器）
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\src\build.ps1
#   可选：-OutDir "D:\some\dir" 指定 exe 输出目录（默认输出到项目根目录）
param(
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"

$srcDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Split-Path -Parent $srcDir
}
if (-not (Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}
$exePath = Join-Path $OutDir "PurePic.exe"

$fxDir = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fxDir "csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    throw "找不到 .NET Framework 4.x 编译器：$csc（请确认系统已启用 .NET Framework 4.8）"
}

$wpfDir = Join-Path $fxDir "WPF"
$refs = @(
    (Join-Path $wpfDir "PresentationCore.dll"),
    (Join-Path $wpfDir "PresentationFramework.dll"),
    (Join-Path $env:WINDIR "Microsoft.NET\assembly\GAC_MSIL\WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll"),
    (Join-Path $fxDir "System.Xaml.dll"),
    (Join-Path $fxDir "System.Drawing.dll"),
    (Join-Path $fxDir "System.Runtime.dll"),
    (Join-Path $fxDir "System.Runtime.Extensions.dll"),
    (Join-Path $fxDir "System.Threading.Tasks.dll"),
    (Join-Path $fxDir "System.ObjectModel.dll"),
    (Join-Path $fxDir "System.Collections.dll")
)
foreach ($r in $refs) {
    if (-not (Test-Path -LiteralPath $r)) { throw "缺少编译引用：$r" }
}

# Windows 自带 OCR（Windows.Media.Ocr）所需 WinRT 元数据引用；只使用系统自带文件，无需安装 SDK
$winMetaDir = Join-Path $env:WINDIR "System32\WinMetadata"
$winMdNames = @(
    "Windows.Foundation.winmd",
    "Windows.Media.winmd",
    "Windows.Graphics.winmd",
    "Windows.Globalization.winmd",
    "Windows.Storage.winmd",
    "Windows.Security.winmd"
)
foreach ($n in $winMdNames) {
    $p = Join-Path $winMetaDir $n
    if (-not (Test-Path -LiteralPath $p)) { throw "缺少系统 WinRT 元数据：$p（需要 Windows 10/11）" }
    $refs += $p
}

$sources = Get-ChildItem -LiteralPath $srcDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
if ($sources.Count -eq 0) { throw "在 $srcDir 中找不到 .cs 源文件" }

$argsList = New-Object System.Collections.Generic.List[string]
@(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/debug-",
    "/codepage:65001",
    "/warn:4"
) | ForEach-Object { $argsList.Add($_) }

foreach ($r in $refs) { $argsList.Add("/reference:" + $r) }
$argsList.Add("/resource:" + (Join-Path $srcDir "PrintDialog.xaml") + ",PreviewLite.PrintDialog.xaml")
$argsList.Add("/resource:" + (Join-Path $srcDir "MatrixDialog.xaml") + ",PreviewLite.MatrixDialog.xaml")
$argsList.Add("/win32icon:" + (Join-Path $srcDir "app.ico"))
$argsList.Add("/win32manifest:" + (Join-Path $srcDir "app.manifest"))
$argsList.Add("/out:" + $exePath)
foreach ($s in $sources) { $argsList.Add($s) }

Write-Host "正在编译 PurePic ..."
$output = & $csc @argsList 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) {
    Write-Host $output
    throw "编译失败（退出码 $LASTEXITCODE）"
}
if (-not [string]::IsNullOrWhiteSpace($output)) { Write-Host $output.Trim() }

$item = Get-Item -LiteralPath $exePath
Write-Host ("构建成功：{0}（{1:N0} 字节）" -f $item.FullName, $item.Length)