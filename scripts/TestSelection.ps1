# Engineering-only selective regression. Never emits full tested-files/test-result.
. (Join-Path $PSScriptRoot 'TestScheduler.ps1')
# Describe maintained suites, their product inputs and the checks each one actually produces.
function Get-HfTestCatalog {
    $main=@('src/HF1TW.Plugin/bin/Release/netstandard2.0','src/HF1TW.Core/bin/Release/netstandard2.0','src/HF1TW.Compatibility/bin/Release/netstandard2.0','src/HF1TW.Tools/bin/Release/net11.0','tests/HF1TW.Tests/bin/Release/net11.0')
    $font=@('tests/HF1TW.Font.SyntheticTests/bin/Release/net11.0')
    # Only the suites which have product behavior and independent inputs are selectable.
    $catalog=[ordered]@{
        SourceSnapshot=@{script='tests/SourceSnapshot.Tests.ps1';reports=@('source-snapshot-test-results.json');deps=@();binaries=@();source=@();assets=@();external=@()}
        RepositoryScanner=@{script='tests/RepositoryScanner.Tests.ps1';reports=@('repository-scanner-test-results.json');deps=@();binaries=@();source=@('scripts/Verify-Repository.ps1');assets=@();external=@()}
        FontProduction=@{script='';reports=@('font-production-synthetic/synthetic-results.json');deps=@();binaries=@($font);source=@();assets=@('font-production-synthetic');external=@()}
        Core=@{script='';reports=@('core-test-results.json');deps=@();binaries=@($main);source=@('src/*','data/workshop-text.json','data/workshop-defaults.json','data/compatibility-baseline.json','tests/HF1TW.Tests/*','tests/fixtures/*');assets=@('failure-trace-synthetic');external=@('Game','Loader')}
    }
    foreach($key in @($catalog.Keys)){$catalog[$key].name=$key}
    return $catalog
}

# Map each pre-package verification responsibility to its expected output. Multiple
# reports per suite are allowed. A shared path would make ownership ambiguous.
function Get-HfRequiredReport {
    $catalog = Get-HfTestCatalog
    $paths = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($name in $catalog.Keys) {
        foreach ($report in $catalog[$name].reports) { $paths.Add(('artifacts/' + $report), $name) }
    }
    $paths.Add('artifacts/repository.json', 'Source')
    $paths.Add('artifacts/translation-verification.json', 'TranslationData')
    return $paths
}

# Expand requests into a dependency-ordered plan and reject unknown names before creating output.
function Resolve-HfTestPlan {
    param([string[]]$Requested,[object]$Catalog=(Get-HfTestCatalog))
    $availableSuites=$Catalog
    $visited=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $result=[Collections.Generic.List[string]]::new()
    # Resolve producer dependencies before adding a consumer to the plan.
    function Visit([string]$Name){
        $key=@($availableSuites.Keys|Where-Object {$_ -ieq $Name})
        if($key.Count -ne 1){throw ('UnknownTestSet: '+$Name+'; valid='+($availableSuites.Keys -join ','))}
        if(-not $visited.Add($key[0])){return}
        foreach($dependency in $availableSuites[$key[0]].deps){Visit $dependency}
        $result.Add($key[0])
    }
    foreach($name in $Requested){Visit $name}
    return @($result.ToArray())
}

# Select the inputs consumed by this suite, including the shared dispatch and validation scripts.
function Get-HfTestSourcePath {
    param([object]$Suite,[string[]]$Candidates)
    # Shared PowerShell modules, fixed config/data and root project settings are
    # small, declared inputs. C# source trees are included only by their consumer.
    $shared=@('scripts/Common.ps1','scripts/FailureText.ps1','scripts/TestSelection.ps1','scripts/TestScheduler.ps1','scripts/TestSelection.Worker.ps1')
    $patterns=$shared+@('Directory.Build.props','Directory.Build.targets','src/HF1TW.Core/ModuleIdentity.cs','global.json','NuGet.Config')+@($Suite.source)+@($Suite.script)
    @($Candidates|Where-Object {$path=$_;$matched=$false;foreach($pattern in $patterns){if($pattern -and $path -like $pattern){$matched=$true;break}};$matched}|Sort-Object -Unique)
}

# Capture the running shell and, for compiled suites, the actual .NET runtime identities.
function Get-HfTestEnvironment {
    param([switch]$NeedsDotnet)
    $dotnet=$null;$runtimeList=$null
    if($NeedsDotnet){$dotnet=@(Get-Command dotnet -CommandType Application)[0].Source;$runtime=Invoke-HfNative -FilePath $dotnet -Arguments @('--list-runtimes');if($runtime.exitCode){throw 'SelectedRuntimeEnvironmentUnavailable'};$runtimeList=$runtime.stdout.Trim()}
    [pscustomobject]@{machine=[Environment]::MachineName;powerShell=$PSVersionTable.PSVersion.ToString();runtime=[Runtime.InteropServices.RuntimeInformation]::FrameworkDescription;os=[Runtime.InteropServices.RuntimeInformation]::OSDescription;architecture=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString();pwshSha256=(Get-Sha256 (Join-Path $PSHOME 'pwsh.exe'));culture=[Globalization.CultureInfo]::CurrentCulture.Name;dotnet=if($dotnet){[pscustomobject]@{path=$dotnet;sha256=(Get-Sha256 $dotnet);installedRuntimes=$runtimeList}}else{$null}}
}

# Identify the inputs for reusable binaries and their embedded resources, accepting paths or sealed inventory rows.
function Get-HfCompilationPath {
    param([string[]]$Directories,[object[]]$Inputs,[string]$SourceRoot=$script:ProjectRoot)
    $projectPaths=@($Directories | ForEach-Object { ($_ -split '/bin/')[0] })
    $fixed=@('Directory.Build.props','Directory.Build.targets','src/HF1TW.Core/ModuleIdentity.cs','global.json','NuGet.Config')
    if ($projectPaths.Count -eq 1 -and $projectPaths[0] -ceq 'tests/HF1TW.Font.SyntheticTests') {
        # This project explicitly disables default Compile discovery. Its linked source
        # files and embedded resources are its inputs; other plugin classes are not.
        $directory=Join-Path $SourceRoot $projectPaths[0]
        $project=Join-Path $directory 'HF1TW.Font.SyntheticTests.csproj'
        $definition=[xml][IO.File]::ReadAllText($project)
        $paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach($inputPath in $fixed){[void]$paths.Add($inputPath)}
        [void]$paths.Add([IO.Path]::GetRelativePath($SourceRoot,$project).Replace('\','/'))
        foreach ($item in $definition.SelectNodes('/Project/ItemGroup/Compile[@Include] | /Project/ItemGroup/EmbeddedResource[@Include]')) {
            $absolute=[IO.Path]::GetFullPath((Join-Path $directory $item.GetAttribute('Include')))
            [void]$paths.Add([IO.Path]::GetRelativePath($SourceRoot,$absolute).Replace('\','/'))
        }
        return @($Inputs | Where-Object {$paths.Contains($(if($_ -is [string]){$_}else{$_.path}))})
    }
    # The other product projects use SDK default Compile discovery and shared source.
    $projectPaths += 'src/Shared'
    $fixed += 'data/compatibility-baseline.json','data/workshop-text.json','data/workshop-defaults.json'
    @($Inputs | Where-Object {
        $path=if($_ -is [string]){$_}else{$_.path}
        $path -in $fixed -or @($projectPaths | Where-Object {$path.StartsWith($_+'/',[StringComparison]::Ordinal)}).Count -gt 0
    })
}

# Bind suite inputs, environment and the exact producer outputs used by dependencies.
function Get-HfTestFingerprint {
    param([string]$Name,[object[]]$Sources,[object[]]$Binaries,[object[]]$External,[object]$Environment,[object[]]$Dependencies)
    $value=[ordered]@{suite=$Name;sources=@($Sources|Sort-Object path);binaries=@($Binaries|Select-Object path,sha256);external=@($External);environment=$Environment;dependencies=@($Dependencies)}
    Get-ByteSha256 ([Text.UTF8Encoding]::new($false).GetBytes(($value|ConvertTo-Json -Depth 20 -Compress)))
}

# Check both the actual source and its new destination to reject drift before starting a worker.
function Copy-HfTestFile {
    param([string]$Source,[string]$Destination,[string]$ExpectedSha256)
    Assert-ArtifactPath $Source;Assert-ArtifactPath $Destination
    $bytes=[IO.File]::ReadAllBytes($Source)
    if((Get-ByteSha256 $bytes) -cne $ExpectedSha256){throw ('SelectiveInputDrift: '+$Source)}
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination))
    $stream=[IO.File]::Open($Destination,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
}

# Read back the owned reports from this suite and return their relative identities.
function Get-HfTestOutputRow {
    param([string]$Workspace,[object]$Suite)
    $paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($relative in @($Suite.reports)+@($Suite.assets)){
        $path=Join-Path $Workspace ('artifacts/'+$relative)
        if(-not (Test-Path -LiteralPath $path)){throw ('SelectedOutputMissing: '+$relative)}
        if(Test-Path -LiteralPath $path -PathType Leaf){[void]$paths.Add('artifacts/'+$relative)}
        else{foreach($file in Get-ChildItem -LiteralPath $path -Recurse -File){[void]$paths.Add([IO.Path]::GetRelativePath($Workspace,$file.FullName).Replace('\','/'))}}
    }
    @($paths|Sort-Object|ForEach-Object {[pscustomobject]@{path=$_;sha256=(Get-Sha256 (Join-Path $Workspace $_))}})
}

# Collect the command, exit code and original streams for a real suite invocation.
function Invoke-HfTestCommand {
    param([string]$File,[string[]]$Arguments,[string]$EvidenceDirectory,[object]$Commands)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $native=Invoke-HfNative -FilePath $File -Arguments $Arguments -EvidenceDirectory $EvidenceDirectory
    $Commands.Add([pscustomobject]@{executable=$File;arguments=$Arguments;exitCode=$native.exitCode;elapsedMs=$watch.Elapsed.TotalMilliseconds;evidenceDirectory=$EvidenceDirectory})
    if($native.exitCode -ne 0){$failureException=[InvalidOperationException]::new('SelectedTestCommandFailed: exit='+$native.exitCode);$failureException.Data['exitCode']=$native.exitCode;$failureException.Data['stdout']=$native.stdout;$failureException.Data['stderr']=$native.stderr;$failureException.Data['stdoutBase64']=$native.stdoutBase64;$failureException.Data['stderrBase64']=$native.stderrBase64;throw $failureException}
}

# Forward the captured worker failure to the controlling process while retaining original streams.
function Publish-HfWorkerFailure {
    param([object]$Native)
    # Deliver the original worker error once; wrappers retain paths rather than
    # recursively duplicating its entire diagnostic and reversible byte payload.
    try {$decoded=Convert-HfNativeText ([IO.File]::ReadAllBytes($Native.stderr));[Console]::Error.Write($decoded.text)}
    catch {Write-HfFailure $_ 'Scheduler.PrimaryErrorDelivery'}
}

# Execute only the designated source or compiled suite in its own prepared workspace.
function Invoke-HfSelectedSuite {
    param([object]$Suite,[string]$Workspace,[string]$RunRoot,[string]$GameRoot,[object]$Commands)
    $pwsh=Join-Path $PSHOME 'pwsh.exe';$evidence=Join-Path $RunRoot 'commands';[void][IO.Directory]::CreateDirectory($evidence)
    $scriptArguments=@('-NoProfile','-NonInteractive','-File',(Join-Path $Workspace $Suite.script))
    switch($Suite.name){
        SourceSnapshot {Invoke-HfTestCommand $pwsh ($scriptArguments+@('-Root',$Workspace,'-OutputRoot',(Join-Path $RunRoot 'source-snapshot-tests'))) $evidence $Commands;[IO.File]::Copy((Join-Path $RunRoot 'source-snapshot-tests/results.json'),(Join-Path $Workspace 'artifacts/source-snapshot-test-results.json'),$false)}
        RepositoryScanner {Invoke-HfTestCommand $pwsh ($scriptArguments+@('-Root',$Workspace,'-OutputRoot',(Join-Path $RunRoot 'scanner'))) $evidence $Commands;[IO.File]::Copy((Join-Path $RunRoot 'scanner/results.json'),(Join-Path $Workspace 'artifacts/repository-scanner-test-results.json'),$false)}
        FontProduction {Invoke-HfTestCommand 'dotnet' @((Join-Path $Workspace 'tests/HF1TW.Font.SyntheticTests/bin/Release/net11.0/HF1TW.Font.SyntheticTests.dll'),(Join-Path $Workspace '.cache/synthetic-fonts'),(Join-Path $Workspace 'artifacts/font-production-synthetic')) $evidence $Commands}
        Core {Invoke-HfTestCommand 'dotnet' @((Join-Path $Workspace 'tests/HF1TW.Tests/bin/Release/net11.0/HF1TW.Tests.dll'),$Workspace,$GameRoot) $evidence $Commands}

    }
}

# Resolve, validate, schedule and record a selection independently of full product qualification.
function Invoke-HfSelectedTest {
    param([string]$SourceRoot,[string]$ArtifactRoot,[string[]]$Requested,[string]$ReuseFrom,[switch]$ReusePassed,[string]$GameRoot,[string]$DependencyRoot,[ValidateRange(1,8)][int]$MaxWorkers=3,[ValidateRange(1,14400)][int]$WorkerTimeoutSeconds=1800)
    $allowReuse=$ReusePassed.IsPresent
    $catalog=Get-HfTestCatalog;$plan=@(Resolve-HfTestPlan $Requested $catalog)
    $root=[IO.Path]::GetFullPath($ArtifactRoot);$source=[IO.Path]::GetFullPath($SourceRoot)
    $sourceMarker=Join-Path ([IO.Path]::GetDirectoryName($source)) 'isolation.json'
    if(Test-Path -LiteralPath $sourceMarker){$sourceContext=[IO.File]::ReadAllText($sourceMarker)|ConvertFrom-Json;if($sourceContext.schema -ceq 'HF1TW.ArtifactWorkspace/2' -and $sourceContext.workspace -ieq $source){$source=[IO.Path]::GetFullPath($sourceContext.sourceRoot)}}
    Assert-ArtifactPath $root
    if($root -ieq $source -or $root.StartsWith($source.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase) -or $source.StartsWith($root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'SelectedArtifactRootMustBeOutsideSource'}
    if($GameRoot){$game=[IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/');if($root -ieq $game -or $root.StartsWith($game+'\',[StringComparison]::OrdinalIgnoreCase) -or $game.StartsWith($root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'SelectedArtifactRootOverlapsGame'}}
    # Validate caller-supplied or reused dependency locations before opening the index
    # or creating output. Read-only inputs must stay independent on failure as well.
    if ($ReuseFrom -and -not $DependencyRoot) {
        $priorContext=Get-Content -Raw -LiteralPath (Join-Path $ReuseFrom 'isolation.json') | ConvertFrom-Json
        $DependencyRoot=$priorContext.dependencyRoot
    }
    if ($DependencyRoot) {
        $dependencyPath=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($DependencyRoot))
        if ($root -ieq $dependencyPath -or $root.StartsWith($dependencyPath+'\',[StringComparison]::OrdinalIgnoreCase) -or
            $dependencyPath.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {
            throw "SelectedArtifactRootOverlapsDependencies: $root and $dependencyPath"
        }
    }
    [void][IO.Directory]::CreateDirectory($root)
    $indexLock=[IO.File]::Open((Join-Path $root 'selected-index.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try {
    $run=Join-Path $root ('selected-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8));[void][IO.Directory]::CreateDirectory($run)
    $environment=Get-HfTestEnvironment -NeedsDotnet:([bool]@($plan|Where-Object {$catalog[$_].binaries.Count}).Count);$candidates=@(Get-HfSourceFile $source)
    $indexPath=Join-Path $root 'selected-index.json'
    $prior=if(Test-Path -LiteralPath $indexPath){[IO.File]::ReadAllText($indexPath)|ConvertFrom-Json -Depth 30}else{$null}
    if($prior -and ($prior.schema -cne 'HF1TW.SelectedIndex/1' -or $prior.sourceRoot -ine $source)){throw 'SelectedIndexIdentityMismatch'}
    $parent=$null;$parentWorkspace=$null;$parentBuild=$null
    if($ReuseFrom){$parent=[IO.Path]::GetFullPath($ReuseFrom);Assert-ArtifactPath $parent;$parentContext=[IO.File]::ReadAllText((Join-Path $parent 'isolation.json'))|ConvertFrom-Json;$parentWorkspace=$parentContext.workspace;$parentBuild=[IO.File]::ReadAllText((Join-Path $parentWorkspace 'artifacts/built-files.json'))|ConvertFrom-Json;if($parentContext.schema -cne 'HF1TW.ArtifactWorkspace/2' -or $parentBuild.schema -cne 'HF1TW.BuildFiles/2' -or $parentWorkspace -ine (Join-Path $parent 'workspace')){throw 'SelectedParentBuildIdentity'};if(-not $DependencyRoot){$DependencyRoot=$parentContext.dependencyRoot}}
    $testBinaries=@()
    if ($parent -and @($plan | Where-Object { $catalog[$_].binaries.Count }).Count) {
        $file=Join-Path $parentWorkspace 'artifacts/test-binaries.json'
        if (-not (Test-Path -LiteralPath $file)) { throw "Test assemblies have not been built for this snapshot: $file" }
        $testBinaries=[IO.File]::ReadAllText($file) | ConvertFrom-Json
    }
    $allRows=[ordered]@{};foreach($name in $catalog.Keys){$allRows[$name]=[pscustomobject]@{name=$name;status='not_run';evidenceStatus='not_checked';reason='Not selected; prior evidence not audited';requested=($name -iin $Requested);dependencyOf=@();fingerprint=$null;reportFiles=@();workspace=$null;elapsedMs=0;validationElapsedMs=0;evidenceAcquiredUtc=$null;avoidedExecutionMs=0;commands=@();diagnostic=$null;workerDiagnostic=$null;workerStreams=$null}}
    $execution=@{index=[Collections.Generic.List[object]]::new();prepared=@{}};$failed=$null;$watch=[Diagnostics.Stopwatch]::StartNew();$savedEnvironment=@{}
    foreach($key in @('HF1TW_DEPENDENCY_ROOT','HF1TW_ARTIFACT_ROOT','HF1TW_BUILD_WORKSPACE')){$savedEnvironment[$key]=[Environment]::GetEnvironmentVariable($key)}
    try{
        $nodes=@(foreach($name in $plan){[pscustomobject]@{name=$name;deps=@($catalog[$name].deps);resources=@();serializationReason='Each worker owns its outputs'}})
        Invoke-HfTestSchedule -Nodes $nodes -MaxWorkers $MaxWorkers -TimeoutSeconds $WorkerTimeoutSeconds -ReportPath (Join-Path $run 'schedule.json') -Launch {
            param($name)
            $validationWatch=[Diagnostics.Stopwatch]::StartNew()
            $suite=$catalog[$name];$row=$allRows[$name];$row.dependencyOf=@($plan|Where-Object {$name -in $catalog[$_].deps})
            $sourcePaths=@(Get-HfTestSourcePath $suite $candidates)
            $sources=@($sourcePaths|ForEach-Object {[pscustomobject]@{path=$_;sha256=(Get-Sha256 (Join-Path $source $_))}})
            $binaryRows=@();$compilation=@()
            if($suite.binaries.Count){
                if($null -eq $parentBuild){throw ('SelectedBuildRequired: '+$name+'; specify -ReuseFrom with a verified same-source build')}
                $compilation=@(Get-HfCompilationPath $suite.binaries $parentBuild.inputs $parentWorkspace)
                # Compare both sets before checking the old bytes: a new input can change an assembly.
                $now = @(Get-HfCompilationPath $suite.binaries $candidates $source)
                $difference = @(Compare-Object @($compilation.path) $now -CaseSensitive)
                if ($difference.Count) { throw ('SelectedCompilationSetChanged: '+$name+' '+($difference | ConvertTo-Json -Compress)) }
                Assert-FileSnapshot $source $compilation
                $binaryRows=@(@($parentBuild.binaries)+@($testBinaries)|Where-Object {$p=$_.path;@($suite.binaries|Where-Object {$p.StartsWith($_+'/',[StringComparison]::Ordinal)}).Count -gt 0})
                if(-not $binaryRows.Count){throw ('SelectedBinarySetMissing: '+$name)}
                Assert-FileSnapshot $parentWorkspace $binaryRows
            }
            $external=@()
            foreach($kind in $suite.external){
                switch($kind){
                    Loader {if(-not $DependencyRoot){throw ('SelectedDependencyRootRequired: '+$name)};$path=Join-Path $DependencyRoot 'BepInEx_win_x64_5.4.23.6.zip';$external+=[pscustomobject]@{kind='Loader';path=[IO.Path]::GetFullPath($path);sha256=(Get-Sha256 $path)}}
                    Game {if(-not $GameRoot){throw ('SelectedGameRootRequired: '+$name)};if($null -eq $parent){throw 'SelectedGameReferenceEvidenceRequired'};$refs=[IO.File]::ReadAllText((Join-Path $parentWorkspace 'artifacts/dependency-inputs.json'))|ConvertFrom-Json;foreach($ref in $refs|Where-Object kind -ceq 'ReadOnlyGameReference'){$path=Join-Path $GameRoot ('HouseFlipper_Data/Managed/'+[IO.Path]::GetFileName($ref.path));if((Get-Sha256 $path) -cne $ref.sha256){throw 'SelectedGameReferenceDrift'};$external+=[pscustomobject]@{kind='Game';path=$path;sha256=$ref.sha256}}}
                }
            }
            $deps=@($suite.deps|ForEach-Object {[pscustomobject]@{name=$_;fingerprint=$allRows[$_].fingerprint;outputs=@($allRows[$_].reportFiles|Select-Object path,sha256)}})
            $suiteEnvironment=if($suite.binaries.Count){$environment}else{$environment|Select-Object machine,powerShell,runtime,os,architecture,pwshSha256,culture}
            $fingerprint=Get-HfTestFingerprint $name $sources $binaryRows $external $suiteEnvironment $deps;$row.fingerprint=$fingerprint
            $cached=if($prior){@($prior.entries|Where-Object {$_.name -ceq $name -and $_.fingerprint -ceq $fingerprint})|Select-Object -Last 1}else{$null}
            if($allowReuse -and $cached){
                $valid=[IO.Path]::GetFullPath($cached.workspace).StartsWith($root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)
                if('sourceInputs' -notin $cached.PSObject.Properties.Name -or 'binaryInputs' -notin $cached.PSObject.Properties.Name){$valid=$false}
                elseif($valid){foreach($file in @($cached.sourceInputs)+@($cached.binaryInputs)){$p=[IO.Path]::GetFullPath((Join-Path $cached.workspace $file.path));if(-not $p.StartsWith($cached.workspace.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($p) -or (Get-Sha256 $p) -cne $file.sha256){$valid=$false;break}}}
                foreach($file in $cached.outputs){$p=[IO.Path]::GetFullPath((Join-Path $cached.workspace $file.path));if(-not $p.StartsWith($cached.workspace.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $p) -or (Get-Sha256 $p) -cne $file.sha256){$valid=$false;break}}
                if($valid){foreach($report in $suite.reports){$p=Join-Path $cached.workspace ('artifacts/'+$report);if('artifacts/'+$report -cnotin @($cached.outputs.path)){$valid=$false;break};$check=[IO.File]::ReadAllText($p)|ConvertFrom-Json;if($check.failed -ne 0 -or $check.total -le 0 -or $check.total -ne $check.passed){$valid=$false;break}}}
                if($valid){$row.status='reused';$row.evidenceStatus='valid';$row.reason='Exact selected source/binary/input/environment/dependency fingerprint and output SHA match';$row.workspace=$cached.workspace;$row.reportFiles=$cached.outputs;$row.evidenceAcquiredUtc=$cached.observedUtc;$row.avoidedExecutionMs=$cached.elapsedMs;$row.validationElapsedMs=$validationWatch.Elapsed.TotalMilliseconds;$execution.index.Add($cached);return [pscustomobject]@{completed=$true}}
                $row.evidenceStatus='invalidated'
                $row.reason='Prior output missing or changed; execute selected suite'
            }elseif($prior -and @($prior.entries|Where-Object name -ceq $name).Count){$row.evidenceStatus='invalidated';$row.reason='Prior selected evidence invalidated by applicable input identity'}else{$row.evidenceStatus='missing';$row.reason='No applicable selected evidence'}
            $suiteRoot=Join-Path $run $name
            $workspace=Join-Path $suiteRoot 'workspace'
            [void][IO.Directory]::CreateDirectory((Join-Path $workspace 'artifacts'))
            foreach($file in $sources){Copy-HfTestFile (Join-Path $source $file.path) (Join-Path $workspace $file.path) $file.sha256}
            foreach($file in $binaryRows){Copy-HfTestFile (Join-Path $parentWorkspace $file.path) (Join-Path $workspace $file.path) $file.sha256}
            foreach($dependency in $suite.deps){foreach($file in $allRows[$dependency].reportFiles){Copy-HfTestFile (Join-Path $allRows[$dependency].workspace $file.path) (Join-Path $workspace $file.path) $file.sha256}}
            Write-NewJson (Join-Path $suiteRoot 'isolation.json') ([pscustomobject]@{schema='HF1TW.ArtifactWorkspace/2';purpose='SELECTIVE_TEST_ONLY';root=$suiteRoot;workspace=$workspace;originalRoot=$source;sourceRoot=$source;dependencyRoot=$DependencyRoot;inputs=$sources;observedUtc=[DateTime]::UtcNow.ToString('o')})
            Write-NewJson (Join-Path $suiteRoot 'partial-test.json') ([pscustomobject]@{schema='HF1TW.PartialTest/1';suite=$name;workspace=$workspace;sources=$sources;binaries=$binaryRows;parentBuild=$parent;parentBuildSha256=if($parent){Get-Sha256 (Join-Path $parentWorkspace 'artifacts/built-files.json')}else{$null};compilationInputs=$compilation})
            if($binaryRows.Count){Write-NewJson (Join-Path $workspace 'artifacts/built-files.json') ([pscustomobject]@{schema='HF1TW.PartialBuild/1';boundary='SELECTIVE INPUT ONLY; NOT DELIVERY QUALIFICATION';inputs=$sources;binaries=$binaryRows})}
            $row.validationElapsedMs=$validationWatch.Elapsed.TotalMilliseconds
            if($parentWorkspace -and $name -in @('Core')){
                foreach($directory in @('.cache/references','.cache/loader')){foreach($file in Get-ChildItem -LiteralPath (Join-Path $parentWorkspace $directory) -Recurse -File){$relative=[IO.Path]::GetRelativePath($parentWorkspace,$file.FullName).Replace('\','/');Copy-HfTestFile $file.FullName (Join-Path $workspace $relative) (Get-Sha256 $file.FullName)}}
            }
            $row.workspace=$workspace
            $evidence=Join-Path $suiteRoot ('worker-'+$name);[void][IO.Directory]::CreateDirectory($evidence)
            $configuration=Join-Path $evidence 'configuration.json'
            Write-NewJson $configuration ([pscustomobject]@{suite=$name;workspace=$workspace;runRoot=$suiteRoot;gameRoot=$GameRoot;dependencyRoot=$DependencyRoot;evidenceDirectory=$evidence;binaryRows=$binaryRows})
            $execution.prepared[$name]=[pscustomobject]@{evidence=$evidence;suite=$suite;sources=$sources;binaries=$binaryRows;external=$external;environment=$suiteEnvironment;dependencies=$deps}
            return Open-HfTestWorker (Join-Path $workspace 'scripts/TestSelection.Worker.ps1') $configuration $evidence
        } -Collect {
            param($name,$native)
            $row=$allRows[$name];$prepared=$execution.prepared[$name]
            $workerResultPath=Join-Path $prepared.evidence 'worker-result.json'
            if(-not [IO.File]::Exists($workerResultPath)){Publish-HfWorkerFailure $native;$failureException=[IO.IOException]::new('SelectedWorkerResultMissing: '+$name);$failureException.Data['exitCode']=$native.exitCode;$failureException.Data['stdout']=$native.stdout;$failureException.Data['stderr']=$native.stderr;$failureException.Data['expectedResult']=$workerResultPath;throw $failureException}
            $worker=[IO.File]::ReadAllText($workerResultPath)|ConvertFrom-Json -Depth 30
            $row.commands=@($worker.commands);$row.elapsedMs=$native.elapsedMs;$row.diagnostic=$worker.diagnostic;$row.workerDiagnostic=$worker.diagnostic;$row.workerStreams=$native
            if($native.exitCode -ne 0 -or $worker.status -cne 'executed'){$row.status='failed';Publish-HfWorkerFailure $native;$failureException=[InvalidOperationException]::new('SelectedWorkerFailed: '+$name);$failureException.Data['workerDiagnosticPath']=Join-Path $prepared.evidence 'failure-details.log';$failureException.Data['exitCode']=$native.exitCode;$failureException.Data['stdout']=$native.stdout;$failureException.Data['stderr']=$native.stderr;throw $failureException}
            $row.status='executed';$row.reportFiles=@(Get-HfTestOutputRow $row.workspace $prepared.suite);$row.evidenceAcquiredUtc=[DateTime]::UtcNow.ToString('o')
            $execution.index.Add([pscustomobject]@{name=$name;fingerprint=$row.fingerprint;workspace=$row.workspace;outputs=$row.reportFiles;observedUtc=$row.evidenceAcquiredUtc;elapsedMs=$row.elapsedMs;commands=$row.commands;sourceInputs=$prepared.sources;binaryInputs=$prepared.binaries;externalInputs=$prepared.external;environment=$prepared.environment;dependencies=$prepared.dependencies})
            Write-Information -InformationAction Continue ('TEST done '+$name+' elapsedMs='+[Math]::Round($row.elapsedMs))
        }
        $entries=@($execution.index.ToArray()|Sort-Object name)
        if($prior){Copy-HfTestFile $indexPath (Join-Path $run 'prior-index.json') (Get-Sha256 $indexPath);$entries+=@($prior.entries|Where-Object {$_.name -cnotin $plan})}
        $temporary=Join-Path $root ('selected-index.'+[Guid]::NewGuid().ToString('N')+'.tmp')
        Write-NewJson $temporary ([pscustomobject]@{schema='HF1TW.SelectedIndex/1';sourceRoot=$source;entries=$entries})
        $readback=[IO.File]::ReadAllText($temporary)|ConvertFrom-Json -Depth 30
        if(@($readback.entries).Count -ne $entries.Count){throw 'SelectedIndexReadbackFailed'}
        if(Test-Path -LiteralPath $indexPath){[IO.File]::Replace($temporary,$indexPath,[NullString]::Value)}else{[IO.File]::Move($temporary,$indexPath)}
    }catch{$failed=$_;if(Test-Path -LiteralPath (Join-Path $run 'schedule.json')){$schedule=[IO.File]::ReadAllText((Join-Path $run 'schedule.json'))|ConvertFrom-Json -Depth 30;foreach($node in $schedule.nodes|Where-Object status -in @('failed','cancelled')){$allRows[$node.name].status='failed';$allRows[$node.name].diagnostic=$node.diagnostic}};Write-HfFailure $_ 'SelectedRegression' (Join-Path $run 'failure-details.log')}
    finally{
        foreach($key in $savedEnvironment.Keys){[Environment]::SetEnvironmentVariable($key,$savedEnvironment[$key])}
        $result=[pscustomobject]@{schema='HF1TW.SelectedTests/1';mode='SELECTIVE_NOT_DELIVERY';status=if($failed){'FAILED'}else{'COMPLETE'};sourceRoot=$source;dispatcherSha256=(Get-Sha256 (Join-Path $source 'Test.ps1'));schedulerSha256=(Get-Sha256 (Join-Path $source 'scripts/TestSelection.ps1'));requested=$Requested;expanded=$plan;elapsedMs=$watch.Elapsed.TotalMilliseconds;environment=$environment;sets=@($allRows.Values);failure=if($failed){Format-HfFailure $failed 'SelectedRegression'}else{$null};fullQualification=$false;legacySuccessFilesWritten=$false;runRoot=$run}
        Write-NewJson (Join-Path $run 'selected-test-result.json') $result
        Write-Output ('SELECTIVE_NOT_DELIVERY '+$result.status+'; result='+(Join-Path $run 'selected-test-result.json'))
    }
    if($failed){throw $failed}
    } finally {$indexLock.Dispose()}
}
