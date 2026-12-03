# Prepare persistent design-time inputs outside this checkout. Only the small
# ignored pointer is written here. The game and dependency roots are read-only.
param([string]$GameRoot,[string]$DependencyRoot,[string]$IdeRoot)
. (Join-Path $PSScriptRoot 'Common.ps1')

function Copy-IdeReference {
    # Reuse identical inputs; replace a changed copy via a same-directory rename.
    param([string]$Source,[string]$Destination,[string]$ExpectedHash)
    Assert-ArtifactPath $Destination
    $actual = Get-Sha256 $Source
    if ($ExpectedHash -and $actual -cne $ExpectedHash) {
        throw "Reference identity mismatch: $Source expected $ExpectedHash observed $actual"
    }
    if ([IO.File]::Exists($Destination) -and (Get-Sha256 $Destination) -ceq $actual) { return }
    $temporary = $Destination + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    [IO.File]::Copy($Source,$temporary,$false)
    if ((Get-Sha256 $temporary) -cne $actual) { throw "IDE reference copy changed: $Source -> $temporary" }
    [IO.File]::Move($temporary,$Destination,$true)
}

try {
    if (-not $GameRoot -or -not $DependencyRoot -or -not $IdeRoot) {
        throw 'Prepare-Ide.ps1 requires -GameRoot, -DependencyRoot and an external -IdeRoot.'
    }
    $source = $script:ProjectRoot
    $areas = @($source,$GameRoot,$DependencyRoot,$IdeRoot) | ForEach-Object {
        [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($_))
    }
    $source,$game,$dependency,$area = $areas
    if ($area -eq [IO.Path]::GetPathRoot($area)) { throw "IDE output cannot be a drive root: $area" }
    foreach ($protected in @($source,$game,$dependency)) {
        if ($area -eq $protected -or $area.StartsWith($protected+'\',[StringComparison]::OrdinalIgnoreCase) -or
            $protected.StartsWith($area+'\',[StringComparison]::OrdinalIgnoreCase)) {
            throw "IDE output overlaps a protected input: $area and $protected"
        }
    }
    # Different checkouts can share an IDE parent without sharing build outputs.
    $identity = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($source.ToUpperInvariant()))).ToLowerInvariant()
    $root = Join-Path $area $identity
    $owner = Join-Path $root 'workspace.txt'
    $binding = $source + [IO.Path]::DirectorySeparatorChar
    Assert-ArtifactPath $root
    # Never nest IDE caches inside a formal Build.ps1 transaction.
    $ancestor = $root
    while ($ancestor) {
        if ([IO.File]::Exists((Join-Path $ancestor 'isolation.json'))) {
            throw "IDE output overlaps the formal artifact workspace: $ancestor"
        }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
    Assert-ArtifactPath $owner
    if ([IO.Directory]::Exists($root) -and
        (-not [IO.File]::Exists($owner) -or [IO.File]::ReadAllText($owner) -ine $binding)) {
        throw "IDE output already exists without this checkout's ownership: $root"
    }
    $pointer = Join-Path $source 'hf1tw.ide.user'
    Assert-ArtifactPath $pointer
    if ([IO.File]::Exists($pointer) -and [IO.File]::ReadAllText($pointer) -ine $root) {
        throw "Another IDE binding exists at $pointer. Its current root is $([IO.File]::ReadAllText($pointer)). To rebind a moved checkout, rename that local pointer to hf1tw.previous.user and rerun Prepare-Ide.ps1 with the new paths."
    }
    $inputs = @(Get-HfSourceFile $source | Where-Object { $_.EndsWith('.csproj',[StringComparison]::Ordinal) })
    $gameFiles = [Collections.Generic.HashSet[string]]::new()
    $loaderFiles = [Collections.Generic.HashSet[string]]::new()
    foreach ($project in $inputs) {
        $xml = [xml][IO.File]::ReadAllText((Join-Path $source $project))
        foreach ($hint in $xml.SelectNodes('//Reference/HintPath')) {
            if ($hint.InnerText -cmatch '^\$\((GameReferences|LoaderReferences)\)/([A-Za-z0-9.]+\.dll)$') {
                if ($Matches[1] -ceq 'GameReferences') { [void]$gameFiles.Add($Matches[2]) }
                else { [void]$loaderFiles.Add($Matches[2]) }
            }
        }
    }
    $archivePath = Join-Path $dependency ([IO.Path]::GetFileName($script:LoaderZip))
    $archiveHash = (Get-Content -LiteralPath (Join-Path $source 'data/player/third-party.json') -Raw|ConvertFrom-Json).loaderArchiveSha256
    $actualHash = Get-Sha256 $archivePath
    if ($actualHash -cne $archiveHash) { throw "Loader archive mismatch: $archivePath expected $archiveHash observed $actualHash" }
    foreach ($sub in @('references/game','references/loader','feed','packages','projects')) {
        $dir = Join-Path $root $sub
        Assert-ArtifactPath $dir
        [void][IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::WriteAllText($owner,$binding)
    $managed = Join-Path $game 'HouseFlipper_Data/Managed'
    foreach ($name in $gameFiles) {
        Copy-IdeReference (Join-Path $managed $name) (Join-Path $root "references/game/$name")
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        # The package hash protects the archive. Its separately recorded build
        # reference hashes let a repeated preparation leave live IDE DLLs alone.
        foreach ($name in $loaderFiles) {
            $entry = $archive.GetEntry("BepInEx/core/$name")
            if (-not $entry) { throw "Missing BepInEx/core/$name in $archivePath" }
            $path = Join-Path $root "references/loader/$name"
            Assert-ArtifactPath $path
            $inputStream = $entry.Open()
            try { $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)).ToLowerInvariant() }
            finally { $inputStream.Dispose() }
            if ([IO.File]::Exists($path) -and (Get-Sha256 $path) -ceq $expected) { continue }
            $temporary = $path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$temporary,$false)
            if ((Get-Sha256 $temporary) -cne $expected) { throw "Unexpected reference bytes for $name from $archivePath in $temporary" }
            [IO.File]::Move($temporary,$path,$true)
        }
    } finally { $archive.Dispose() }
    foreach ($package in Get-HfReferencePackage) {
        Copy-IdeReference (Join-Path $dependency ('NuGetCache/'+$package.path)) (Join-Path $root ('feed/'+[IO.Path]::GetFileName($package.path))) $package.sha256
    }
    [IO.File]::WriteAllText($pointer,$root)
    # Seed project.assets.json through ordinary SDK restore. Subsequent IDE
    # restores use the same checkout-specific paths without shell variables.
    # Preserve inherited values, including absence, if any restore or directory change fails.
    $restoreEnvironment = @{
        DOTNET_CLI_HOME = (Join-Path $root 'dotnet-home')
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
        DOTNET_CLI_USE_MSBUILD_SERVER = '0'
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
        NUGET_HTTP_CACHE_PATH = (Join-Path $root 'nuget-http')
        NUGET_SCRATCH = (Join-Path $root 'nuget-scratch')
        NUGET_PLUGINS_CACHE_PATH = (Join-Path $root 'nuget-plugins')
    }
    $original = [Environment]::GetEnvironmentVariables('Process')
    Push-Location $source
    try {
        foreach ($name in $restoreEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name,$restoreEnvironment[$name],'Process')
        }
        foreach ($project in $inputs) {
            & dotnet restore $project --disable-parallel --nologo -nr:false
            if ($LASTEXITCODE -ne 0) { throw "IDE restore failed ($LASTEXITCODE): $project in $root" }
        }
    } finally {
        foreach ($name in $restoreEnvironment.Keys) {
            if ($original.ContainsKey($name)) {
                [Environment]::SetEnvironmentVariable($name,$original[$name],'Process')
            } else {
                [Environment]::SetEnvironmentVariable($name,[NullString]::Value,'Process')
            }
        }
        Pop-Location
    }
    Write-Output "Prepared IDE inputs for $source in $root"
} catch { Write-HfFailure $_ 'Prepare-Ide'; throw }
