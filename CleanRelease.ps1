param([Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'

# Only process the fixed project output tree. Never follow junctions or symlinks.
function Test-LocalEntry($Entry) {
    return ($Entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0
}

$publish = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'publish')
if (!(Test-LocalEntry $publish)) { return }
$exe = Get-Item -LiteralPath (Join-Path $publish.FullName 'WALLPAPERmanager.exe')
if (!(Test-LocalEntry $exe) -or $exe.VersionInfo.FileVersion -ne "$Version.0") {
    throw 'Release version mismatch. Skipping cleanup.'
}

# Leave source files, screenshots, debug builds and NuGet restore metadata alone.
$output = '^(WALLPAPERmanager\.(exe|pdb|dll|deps\.json|runtimeconfig\.json)|(SharpGen\.Runtime(\.COM)?|Vortice\.(D3DCompiler|Direct2D1|Direct3D11|DirectX|DXGI|Mathematics|MediaFoundation)|System\.(IO\.Pipelines|Text\.Encodings\.Web|Text\.Json))\.dll)$'
$intermediate = '^(WALLPAPERmanager\.(dll|pdb|deps\.json|sourcelink\.json|AssemblyInfo\.cs|GlobalUsings\.g\.cs|GeneratedMSBuildEditorConfig\.editorconfig|csproj\.FileListAbsolute\.txt|[\w.]+\.cache)|apphost\.exe|PublishOutputs\.[0-9a-f]+\.txt|WALLPAPE\.[0-9a-f]+\.Up2Date|\.NETCoreApp,Version=v8\.0\.AssemblyAttributes\.cs)$'

function Clear-GeneratedFiles($Folder, [string]$Pattern) {
    foreach ($entry in Get-ChildItem -LiteralPath $Folder.FullName -Force) {
        if (!(Test-LocalEntry $entry)) { continue }
        if ($entry.PSIsContainer) {
            if ($entry.Name -in 'net8.0-windows','win-x64','ref','refint') {
                Clear-GeneratedFiles $entry $Pattern
            }
        } elseif ($entry.Name -match $Pattern) {
            Remove-Item -LiteralPath $entry.FullName -ErrorAction Continue
        }
    }
    # Non-recursive: even if another file appears, it cannot be removed here.
    if (!(Get-ChildItem -LiteralPath $Folder.FullName -Force)) {
        [IO.Directory]::Delete($Folder.FullName, $false)
    }
}

foreach ($name in 'bin','bin-test','obj') {
    $path = Join-Path $PSScriptRoot $name
    if (!(Test-Path -LiteralPath $path -PathType Container)) { continue }
    $root = Get-Item -LiteralPath $path
    if (!(Test-LocalEntry $root)) { continue }
    foreach ($dir in Get-ChildItem -LiteralPath $path -Directory) {
        if (!(Test-LocalEntry $dir)) { continue }
        if ($name -eq 'obj') {
            if ($dir.Name -eq 'Release') { Clear-GeneratedFiles $dir $intermediate }
        } elseif ($dir.Name -match '^(Release|1\.0\.\d{3}|(release|verify-?|new)\d{3})$') {
            Clear-GeneratedFiles $dir $output
        }
    }
}
Write-Output 'Release cleanup complete.'
