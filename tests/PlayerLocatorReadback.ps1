# Windows PowerShell test driver. Stop at the actual published locator's independent
# readback to introduce filesystem contention or another writer in this fixture only.
# The real installer still validates the complete bundle, chooses its branch and rolls back.
param([Parameter(Mandatory)][string]$Entry,[Parameter(Mandatory)][string]$Evidence,
    [ValidateSet('Locked','ForeignContent','ForeignDeletion','ForeignIdentity','Original','CompletionLog','AfterSharedMove','BeforeSharedMove','SharedOccupied','SharedDeleteAccess','BeforeSharedCompletion')][string]$Mode)
$ErrorActionPreference='Stop'
$engine=Join-Path (Split-Path -Parent $Entry) 'PlayerEngine.ps1'
$fixture=Split-Path -Parent $env:LOCALAPPDATA
if(-not [IO.File]::Exists((Join-Path $fixture 'fixture.json'))){throw 'Locator observation requires an isolated fixture'}
if($Mode -in @('AfterSharedMove','BeforeSharedMove','SharedOccupied','SharedDeleteAccess','BeforeSharedCompletion')){
    # Stop only this synthetic tool or occupy its fixed fixture destination immediately
    # before the move. The retry examines the original staging file and real journal.
    $pattern=switch($Mode){
        'AfterSharedMove' {'$held=Open-PlayerGuard $target'}
        'BeforeSharedCompletion' {'operation=$State.operation;completedBy=$Context.operation;bundleId=$Context.bundleId'}
        default {'$publication.Publish()'}
    }
    $line=@(Select-String -SimpleMatch $pattern -LiteralPath $engine)
    if($line.Count -ne 1){throw 'Cannot identify the shared loader publication boundary'}
    $signal=Join-Path $Evidence 'shared-boundary.txt'
    $observe={
        if($Mode -ceq 'SharedDeleteAccess'){
            # Observe the first fixture marker after validation. Ask Windows for the
            # access required to rename it without changing any bytes or directory entry.
            if([IO.File]::Exists($signal)){return}
            try{
                $pending=@([IO.Directory]::GetFiles($env:HF1TW_GAME_ROOT,'.doorstop_version.hf1tw-*.tmp'))
                if($pending.Count -ne 1){throw 'Expected one pending fixture marker'}
                $rights=[Security.AccessControl.FileSystemRights]'ReadData, Delete'
                $sharing=[IO.FileShare]'ReadWrite, Delete'
                $disposition='GRANTED'
                try{
                    $probe=[IO.FileStream]::new($pending[0],[IO.FileMode]::Open,$rights,$sharing,4096,[IO.FileOptions]::None)
                    $probe.Dispose()
                }catch{
                    $cause=$_.Exception.GetBaseException()
                    if($cause.HResult -ne -2147024864){throw}
                    $disposition='ERROR_SHARING_VIOLATION'
                }
                $record=@{stage=$pending[0];disposition=$disposition;rights=$rights.ToString()}
                [IO.File]::WriteAllText($signal,($record|ConvertTo-Json))
            }catch{
                [IO.File]::WriteAllText((Join-Path $Evidence 'observer.failure.log'),($_.Exception.ToString()+[Environment]::NewLine+$_.ScriptStackTrace))
                throw
            }
            return
        }
        [IO.File]::WriteAllText($signal,$Mode)
        if($Mode -ceq 'SharedOccupied'){
            $external=Join-Path $env:HF1TW_GAME_ROOT '.doorstop_version'
            [IO.File]::WriteAllText($external,'SYNTHETIC EXTERNAL FILE')
        }else{[Environment]::Exit(86)}
    }.GetNewClosure()
    $watch=Set-PSBreakpoint -Script $engine -Line $line[0].LineNumber -Action $observe
    try{& $Entry -Action Install -NonInteractive;$code=$LASTEXITCODE}
    finally{$watch|Remove-PSBreakpoint}
    exit $code
}
$line=@(Select-String -SimpleMatch '$verifiedLocator=Get-PlayerHash $path' -LiteralPath $engine)
if($line.Count -ne 1){throw 'Cannot identify the published locator readback in the tested entry'}
$probe=[pscustomobject]@{seen=$false;lock=$null;mode=$Mode;fixture=$fixture;evidence=$Evidence}
$observe={
    if(-not $probe.seen){
        $probe.seen=$true
        try{
            $paths=@(Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'HF1TW/Player/instances') -Filter active.json -Recurse -File)
            if($paths.Count -ne 1){throw 'Expected one newly published fixture locator'}
            $locator=$paths[0].FullName
            [IO.File]::Copy($locator,(Join-Path $probe.evidence 'published-locator.json'),$false)
            switch($probe.mode){
                'Locked' {$probe.lock=[IO.File]::Open($locator,'Open','Read','None')}
                'CompletionLog' {
                    $run=Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'HF1TW/Player/logs') -Directory|Sort-Object Name -Descending|Select-Object -First 1
                    $probe.lock=[IO.File]::Open((Join-Path $run.FullName 'operation.jsonl'),'Open','Read','Read')
                }
                'ForeignContent' {[IO.File]::WriteAllText($locator,'SYNTHETIC EXTERNAL LOCATOR')}
                'ForeignIdentity' {
                    $copy=$locator+'.fixture-copy'
                    [IO.File]::Copy($locator,$copy,$false)
                    [IO.File]::Replace($copy,$locator,[System.Management.Automation.Language.NullString]::Value)
                }
                'ForeignDeletion' {[IO.File]::Delete($locator)}
                'Original' {
                    [IO.File]::Copy((Join-Path $probe.fixture 'locator-before.json'),$locator,$true)
                    [IO.File]::SetLastWriteTimeUtc($locator,[datetime]'2001-02-03T04:05:06Z')
                }
            }
        }catch{
            [IO.File]::WriteAllText((Join-Path $probe.evidence 'observer.failure.log'),($_.Exception.ToString()+[Environment]::NewLine+$_.ScriptStackTrace))
            throw
        }
    }
}.GetNewClosure()
# Release only the test's share denial once the readback has already failed. The
# production reversal must rediscover the on-disk bytes and authorize its own write.
$release={if($null -ne $probe.lock){$probe.lock.Dispose();$probe.lock=$null}}.GetNewClosure()
$observations=@(Set-PSBreakpoint -Script $engine -Line $line[0].LineNumber -Action $observe
    Set-PSBreakpoint -Command Write-HfFailure -Action $release)
try{& $Entry -Action Install -NonInteractive;$code=$LASTEXITCODE}
finally{
    if($null -ne $probe.lock){$probe.lock.Dispose()}
    $observations|Remove-PSBreakpoint
}
exit $code
