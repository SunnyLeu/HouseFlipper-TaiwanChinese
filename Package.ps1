# The source, build result, tested assemblies and suite reports must agree before
# staging. The final status is issued only after both independent Windows tests
# run against the reopened archive. A candidate left on failure is still inspectable.
# Freeze the module manifest from tested binaries, then assemble and verify the player distribution.
param([string]$ArtifactRoot,[string]$ThirdPartyRoot,[string]$OutputRoot)
. (Join-Path $PSScriptRoot 'scripts/Deployment.ps1')
try {
    if (-not $ArtifactRoot) { throw 'Package.ps1 requires -ArtifactRoot from a successful build and product test.' }
    Write-Information -InformationAction Continue 'Checking the source, build and test records before assembling the player ZIP.'
    $packageTimer=[Diagnostics.Stopwatch]::StartNew()
    $context = Resolve-ArtifactWorkspace -ArtifactRoot $ArtifactRoot
    $workspace = $context.workspace
    $identity = Get-HfModuleIdentity $workspace
    Assert-TestedBuild $workspace
    $proof = Get-Content -Raw -LiteralPath (Join-Path $workspace 'artifacts/built-files.json') | ConvertFrom-Json
    # Each attempt has a separate staging directory. A failed check cannot poison
    # a retry with a new output location or overwrite an earlier failure record.
    $module = Join-Path $context.root ('module-' + [guid]::NewGuid().ToString('N'))
    Assert-ArtifactPath $module
    if (Test-Path -LiteralPath $module) { throw "Package already exists: $module" }
    [void][IO.Directory]::CreateDirectory((Join-Path $module 'module'))
    $snapshot = 'data/translations/zh-TW.json'
    # Package data by product role; use the same artifact identities the tests verified.
    $inputs = @($proof.binaries) + @($proof.inputs | Where-Object path -CEQ $snapshot)
    $payload = foreach ($inputFile in $inputs) {
        $name = [IO.Path]::GetFileName($inputFile.path)
        $target = Join-Path $module ('module/'+$name)
        [IO.File]::Copy((Join-Path $workspace $inputFile.path),$target,$false)
        $actual = Get-Sha256 $target
        if ($actual -cne $inputFile.sha256) { throw "Packaged input differs from its tested bytes: $target" }
        [ordered]@{source=('module/'+$name);destination=('BepInEx/plugins/HF1TW/'+$name);sha256=$actual}
    }
    $archivePath = Join-Path $context.dependencyRoot 'BepInEx_win_x64_5.4.23.6.zip'
    $release = Read-HfStrictJson (Join-Path $workspace 'data/player/third-party.json')
    if ((Get-Sha256 $archivePath) -cne $release.loaderArchiveSha256) { throw "Unexpected dependency archive: $archivePath" }
    # Obtain loader hashes from the verified upstream archive without executing it.
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $loader = foreach ($entry in $archive.Entries) {
            if ($entry.FullName -cnotmatch '^(BepInEx/core/[A-Za-z0-9.]+\.dll|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$') { continue }
            $stream = $entry.Open()
            try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant() }
            finally { $stream.Dispose() }
            [ordered]@{archiveEntry=$entry.FullName;destination=$entry.FullName;sha256=$hash}
        }
    } finally { $archive.Dispose() }
    $manifest = [ordered]@{schema='HF1TW.Package/3';owner=$identity.id;name=$identity.name;version=$identity.version;
        moduleFiles=@($payload);sharedLoaderFiles=@($loader);loaderArchiveSha256=$release.loaderArchiveSha256}
    Write-NewJson (Join-Path $module 'manifest.json') $manifest
    if (-not $ThirdPartyRoot) { $ThirdPartyRoot = Join-Path $context.dependencyRoot 'third-party' }
    if (-not $OutputRoot) { $OutputRoot = Join-Path $context.root 'player' }
    . (Join-Path $workspace 'scripts/Player.Package.ps1')
    $candidate=Write-PlayerBundle $context $module $proof $ThirdPartyRoot $OutputRoot
    # The independent transaction tests consume the actual reopened ZIP.
    Write-Information -InformationAction Continue "Player ZIP assembled and reopened in $($packageTimer.Elapsed.TotalSeconds.ToString('F1')) seconds: $($candidate.archive)"
    $archiveHash=Get-Sha256 $candidate.archive
    if ($archiveHash -cne $candidate.archiveSha256) { throw "Archive changed before validation: $($candidate.archive)" }
    $isolated=Join-Path $OutputRoot 'verification'
    Assert-ArtifactPath $isolated
    [void](New-Item -ItemType Directory -Path $isolated -ErrorAction Stop)
    $extracted=Join-Path $isolated 'extracted'
    [IO.Compression.ZipFile]::ExtractToDirectory($candidate.archive,$extracted)
    $shell=Join-Path $PSHOME 'pwsh.exe'
    $evidence=Join-Path $isolated 'commands'
    [void][IO.Directory]::CreateDirectory($evidence)
    $prefix=@('-NoProfile','-NonInteractive','-File')
    $playerReport=Join-Path $isolated 'player/player-test-results.json'
    $result=Invoke-HfNative $shell ($prefix+@((Join-Path $workspace 'tests/PlayerInstaller.Tests.ps1'),'-OutputRoot',(Split-Path -Parent $playerReport),'-CandidateRoot',$extracted,'-SourceRoot',$workspace)) $evidence -Activity 'Windows player installation and rollback tests'
    if ($result.exitCode -ne 0) { throw "Player lifecycle failed ($($result.exitCode)); see $evidence" }
    $player=Read-HfStrictJson $playerReport 40 -ReportNumbers
    if ($player.mode -cne 'FULL' -or $player.failed -ne 0 -or $player.total -le 0 -or $player.total -ne $player.passed -or
        $player.entrySha256 -cne (Get-Sha256 (Join-Path $extracted 'tools/Player.ps1')) -or
        $player.candidateManifestSha256 -cne $candidate.bundleManifestSha256) { throw "Incomplete lifecycle report: $playerReport" }
    $engineeringRoot=Join-Path $isolated 'engineering'
    $result=Invoke-HfNative $shell ($prefix+@((Join-Path $workspace 'tests/Acceptance.Tests.ps1'),'-OutputRoot',$engineeringRoot,'-CandidateRoot',$extracted,'-DependencyRoot',$context.dependencyRoot)) $evidence -Activity 'Isolated engineering entry and recovery tests'
    if ($result.exitCode -ne 0) { throw "Engineering entry validation failed ($($result.exitCode)); see $evidence" }
    $engineering=Join-Path $engineeringRoot 'acceptance-tests.json'
    if ((Read-HfStrictJson $engineering 40 -ReportNumbers).status -cne 'PASS') { throw "Engineering entry did not pass: $engineering" }
    if ((Get-Sha256 $candidate.archive) -cne $archiveHash) { throw "Archive changed during validation: $($candidate.archive)" }
    Write-NewJson (Join-Path $OutputRoot 'verified.json') ([ordered]@{schema='HF1TW.PlayerVerification/1';archive=$candidate.archive;
        archiveSha256=$archiveHash;offline='PASS';playerTransactions=(Get-Sha256 $playerReport);engineeringEntry=(Get-Sha256 $engineering);
        sourceManifest=(Get-Sha256 (Join-Path $context.root 'isolation.json'));build=(Get-Sha256 (Join-Path $workspace 'artifacts/built-files.json'));
        tests=(Get-Sha256 (Join-Path $workspace 'artifacts/test-result.json'));elapsedMilliseconds=$packageTimer.ElapsedMilliseconds;game='NOT_EXECUTED'})
    Write-Information -InformationAction Continue "Verified player ZIP: $($candidate.archive) (elapsed=$($packageTimer.Elapsed.TotalSeconds.ToString('F1')) seconds)." 
} catch { Write-HfFailure $_ 'Package'; exit 1 }
