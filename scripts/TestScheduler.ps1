# Bounded process scheduler. Workers own their workspaces, streams and temp state.
# Start the selected PowerShell test worker with closed stdin and asynchronous output capture.
function Open-HfTestWorker {
    param([string]$WorkerScript,[string]$Configuration,[string]$Directory)
    [void][IO.Directory]::CreateDirectory($Directory)
    $info=[Diagnostics.ProcessStartInfo]::new()
    $info.FileName=Join-Path $PSHOME 'pwsh.exe';$info.UseShellExecute=$false;$info.CreateNoWindow=$true
    $info.WorkingDirectory=$Directory;$info.RedirectStandardInput=$true;$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
    foreach($arg in @('-NoProfile','-NonInteractive','-File',$WorkerScript,'-Configuration',$Configuration)){[void]$info.ArgumentList.Add($arg)}
    $process=[Diagnostics.Process]::new();$process.StartInfo=$info
    $outPath=Join-Path $Directory 'worker.stdout.original.bin';$errPath=Join-Path $Directory 'worker.stderr.original.bin'
    $out=[IO.File]::Open($outPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    $err=[IO.File]::Open($errPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    try {
        if(-not $process.Start()){throw 'TestWorkerNotStarted'}
        $process.StandardInput.Close()
        $outCopy=$process.StandardOutput.BaseStream.CopyToAsync($out);$errCopy=$process.StandardError.BaseStream.CopyToAsync($err)
        return [pscustomobject]@{completed=$false;process=$process;processId=$process.Id;startUtc=$process.StartTime.ToUniversalTime().ToString('o');watch=[Diagnostics.Stopwatch]::StartNew();outCopy=$outCopy;errCopy=$errCopy;out=$out;err=$err;stdout=$outPath;stderr=$errPath;directory=$Directory;interrupted=$false}
    } catch {$out.Dispose();$err.Dispose();$process.Dispose();throw}
}

# Stop verified tool processes owned by this test and preserve unknown descendants with their diagnostics.
function Invoke-HfWorkerCancellation {
    param([object]$Worker)
    if($Worker.completed -or $Worker.process.HasExited){return}
    $Worker.interrupted=$true
    # Never use Kill(entireProcessTree). Only these exact test-owned tool processes
    # may be stopped. Steam/game/unknown descendants are preserved and reported.
    $enumerationFailure=$null
    try {$snapshot=@(Get-CimInstance Win32_Process -OperationTimeoutSec 5 -ErrorAction Stop)}
    catch {$enumerationFailure=$_;$snapshot=@();Write-HfFailure $_ 'Scheduler.DescendantObservation' (Join-Path $Worker.directory 'secondary-failures.log')}
    $descendants=[Collections.Generic.List[object]]::new();$parents=@([uint32]$Worker.processId)
    while($parents.Count){$children=@($snapshot|Where-Object {$_.ParentProcessId -in $parents -and $_.CreationDate.ToUniversalTime() -ge [DateTime]::Parse($Worker.startUtc).ToUniversalTime()});$parents=@($children|ForEach-Object ProcessId);foreach($child in $children){$descendants.Add($child)}}
    $stopFailure=$enumerationFailure;$stopped=[Collections.Generic.List[object]]::new();$consoleHosts=[Collections.Generic.List[object]]::new()
    foreach($child in @($descendants.ToArray())|Sort-Object CreationDate -Descending){
        if($child.Name -ieq 'conhost.exe' -and $child.ExecutablePath -ieq (Join-Path ([Environment]::SystemDirectory) 'conhost.exe')){$consoleHosts.Add($child);continue}
        if($child.Name -cnotin @('pwsh.exe','dotnet.exe')){$unknown=[InvalidOperationException]::new('UnknownWorkerDescendantPreserved: '+$child.Name+' pid='+$child.ProcessId);Write-HfFailure $unknown 'Scheduler.Stop' (Join-Path $Worker.directory 'secondary-failures.log');if(-not $stopFailure){$stopFailure=$unknown};continue}
        try {
            $owned=[Diagnostics.Process]::GetProcessById([int]$child.ProcessId)
            try {if([Math]::Abs(($owned.StartTime.ToUniversalTime()-$child.CreationDate.ToUniversalTime()).TotalMilliseconds) -lt 0.001 -and $owned.MainModule.FileName -ieq $child.ExecutablePath){$owned.Kill();if(-not $owned.WaitForExit(5000)){throw 'TestChildStopTimeout'};$stopped.Add([pscustomobject]@{processId=$child.ProcessId;parentId=$child.ParentProcessId;createdUtc=$child.CreationDate.ToUniversalTime().ToString('o');path=$child.ExecutablePath;outcome='Exact owned tool process exited'})}else{throw ('TestChildIdentityChanged: '+$child.ProcessId)}}finally{$owned.Dispose()}
        }catch{Write-HfFailure $_ 'Scheduler.StopChild' (Join-Path $Worker.directory 'secondary-failures.log');if(-not $stopFailure){$stopFailure=$_}}
    }
    if(-not $Worker.process.HasExited -and $Worker.process.StartTime.ToUniversalTime().ToString('o') -ceq $Worker.startUtc){$Worker.process.Kill()}
    if(-not $Worker.process.WaitForExit(5000)){throw 'TestWorkerStopTimeout'}
    foreach($hostProcess in $consoleHosts){
        $handle=$null
        try{$handle=[Diagnostics.Process]::GetProcessById([int]$hostProcess.ProcessId)}catch [ArgumentException]{continue}
        try{
            if([Math]::Abs(($handle.StartTime.ToUniversalTime()-$hostProcess.CreationDate.ToUniversalTime()).TotalMilliseconds) -ge 0.001){continue}
            if(-not $handle.WaitForExit(5000)){$failure=[TimeoutException]::new('TestConsoleHostDidNotExit: '+$hostProcess.ProcessId);if(-not $stopFailure){$stopFailure=$failure}}
            else{$stopped.Add([pscustomobject]@{processId=$hostProcess.ProcessId;parentId=$hostProcess.ParentProcessId;createdUtc=$hostProcess.CreationDate.ToUniversalTime().ToString('o');path=$hostProcess.ExecutablePath;outcome='Owned Windows console host exited naturally; no termination requested'})}
        }finally{$handle.Dispose()}
    }
    Write-NewJson (Join-Path $Worker.directory 'stopped-children.json') ([pscustomobject]@{workerId=$Worker.processId;workerStartUtc=$Worker.startUtc;children=@($stopped.ToArray());observation='Point-in-time CIM parent/start/path plus live process handle; unknown executables preserved'})
    if($stopFailure){throw $stopFailure}
}

# Join both output streams before collecting exit status and disposing worker handles.
function Complete-HfTestWorker {
    param([object]$Worker)
    $primary=$null
    try {
        if(-not $Worker.process.HasExited){throw 'TestWorkerStillRunning'}
        foreach($copy in @($Worker.outCopy,$Worker.errCopy)){
            if(-not $copy.Wait(5000)){throw 'TestWorkerStreamDrainTimeout'}
            [void]$copy.GetAwaiter().GetResult()
        }
        $Worker.out.Flush($true);$Worker.err.Flush($true)
        [pscustomobject]@{processId=$Worker.processId;processStartUtc=$Worker.startUtc;processEndUtc=$Worker.process.ExitTime.ToUniversalTime().ToString('o');exitCode=$Worker.process.ExitCode;elapsedMs=($Worker.process.ExitTime.ToUniversalTime()-[DateTime]::Parse($Worker.startUtc).ToUniversalTime()).TotalMilliseconds;collectionMs=$Worker.watch.Elapsed.TotalMilliseconds;stdout=$Worker.stdout;stderr=$Worker.stderr;interrupted=$Worker.interrupted}
    }catch{$primary=$_;Write-HfFailure $_ 'Scheduler.WorkerReadback' (Join-Path $Worker.directory 'failure-details.log');throw}
    finally {
        $disposeFailure=$null
        foreach($value in @($Worker.out,$Worker.err,$Worker.process)){try{$value.Dispose()}catch{Write-HfFailure $_ 'Scheduler.WorkerDispose' (Join-Path $Worker.directory 'secondary-failures.log');if(-not $disposeFailure){$disposeFailure=$_}}}
        if(-not $primary -and $disposeFailure){throw $disposeFailure}
        if($primary){Write-HfFailure $primary 'Scheduler.WorkerFinalState' (Join-Path $Worker.directory 'secondary-failures.log')}
    }
}

# Dispatch nodes subject to exclusive resources and concurrency limits; retain first and secondary failures.
function Invoke-HfTestSchedule {
    param([object[]]$Nodes,[ValidateRange(1,8)][int]$MaxWorkers=3,[ValidateRange(1,14400)][int]$TimeoutSeconds=1800,[scriptblock]$Launch,[scriptblock]$Collect,[string]$ReportPath)
    $states=[ordered]@{};$running=@{};$failure=$null;$secondary=[Collections.Generic.List[string]]::new();$watch=[Diagnostics.Stopwatch]::StartNew();$cancelPath=[IO.Path]::ChangeExtension($ReportPath,'.cancel')
    foreach($node in $Nodes){
        if($states.Contains($node.name)){throw ('DuplicateTestNode:'+ $node.name)}
        $states[$node.name]=[pscustomobject]@{name=$node.name;dependencies=@($node.deps);resources=@($node.resources);serializationReason=$node.serializationReason;status='queued';queuedUtc=[DateTime]::UtcNow.ToString('o');startedUtc=$null;endedUtc=$null;queueMs=0;elapsedMs=0;worker=$null;diagnostic=$null}
    }
    foreach($node in $Nodes){foreach($dep in $node.deps){if(-not $states.Contains($dep)){throw ('MissingTestDependency:'+ $node.name+'->'+$dep)}}}
    try {
        while(@($states.Values|Where-Object status -in @('queued','running')).Count){
            if([IO.File]::Exists($cancelPath)){$failureException=[OperationCanceledException]::new('TestScheduleCancelled');$failureException.Data['cancelRequest']=$cancelPath;throw $failureException}
            foreach($name in @($running.Keys)|Sort-Object){
                $worker=$running[$name];$state=$states[$name]
                if($worker.watch.Elapsed.TotalSeconds -gt $TimeoutSeconds){$failureException=[TimeoutException]::new('TestWorkerTimeout: '+$name);$failureException.Data['processId']=$worker.processId;$failureException.Data['timeoutSeconds']=$TimeoutSeconds;$failureException.Data['stdout']=$worker.stdout;$failureException.Data['stderr']=$worker.stderr;throw $failureException}
                if(-not $worker.process.HasExited){continue}
                try {$result=Complete-HfTestWorker $worker;$state.worker=$result;$state.elapsedMs=$result.elapsedMs;& $Collect $name $result;$state.status='passed'}
                catch {$state.status='failed';$state.diagnostic=Format-HfFailure $_ ('Scheduler/'+$name);throw}
                finally {$state.endedUtc=[DateTime]::UtcNow.ToString('o');$running.Remove($name)}
            }
            foreach($node in $Nodes){
                if($running.Count -ge $MaxWorkers){break}
                $state=$states[$node.name]
                if($state.status -cne 'queued' -or @($node.deps|Where-Object {$states[$_].status -cnotin @('passed','reused')}).Count){continue}
                $held=@($running.Keys|ForEach-Object {$states[$_].resources})
                if(@($node.resources|Where-Object {$_ -in $held}).Count){continue}
                $state.startedUtc=[DateTime]::UtcNow.ToString('o');$state.queueMs=$watch.Elapsed.TotalMilliseconds
                try {
                    $worker=& $Launch $node.name
                    if($worker.completed){$state.status='reused';$state.endedUtc=[DateTime]::UtcNow.ToString('o')}
                    else{$state.status='running';$running[$node.name]=$worker;Write-Information -InformationAction Continue ('TEST start '+$node.name+' pid='+$worker.processId+' workers='+$running.Count+'/'+$MaxWorkers)}
                }catch{$state.status='failed';$state.diagnostic=Format-HfFailure $_ ('Scheduler/Launch/'+$node.name);throw}
            }
            if(-not $running.Count -and @($states.Values|Where-Object status -ceq 'queued').Count){throw 'TestDependencyCycleOrUnresolvedDependency'}
            if($running.Count){Start-Sleep -Milliseconds 50}
        }
    }catch{$failure=$_;Write-HfFailure $_ 'TestScheduler' ([IO.Path]::ChangeExtension($ReportPath,'.failure.log'))}
    finally {
        foreach($name in @($running.Keys)|Sort-Object){
            try{Invoke-HfWorkerCancellation $running[$name]}
            catch{$secondary.Add((Format-HfFailure $_ ('Scheduler/Cancel/'+$name)));Write-HfFailure $_ ('Scheduler/Cancel/'+$name) ([IO.Path]::ChangeExtension($ReportPath,'.secondary.log'))}
            try{$states[$name].worker=Complete-HfTestWorker $running[$name]}
            catch{$secondary.Add((Format-HfFailure $_ ('Scheduler/FinalReadback/'+$name)));Write-HfFailure $_ ('Scheduler/FinalReadback/'+$name) ([IO.Path]::ChangeExtension($ReportPath,'.secondary.log'))}
            $states[$name].status='cancelled';$states[$name].endedUtc=[DateTime]::UtcNow.ToString('o')
        }
        foreach($state in $states.Values|Where-Object status -ceq 'queued'){$state.status='not_run';$state.diagnostic='Dispatch stopped after failure; no result is inferred'}
        Write-NewJson $ReportPath ([pscustomobject]@{schema='HF1TW.TestSchedule/1';status=if($failure){'FAILED'}else{'PASS'};maxWorkers=$MaxWorkers;workerTimeoutSeconds=$TimeoutSeconds;cancelRequestPath=$cancelPath;logicalProcessors=[Environment]::ProcessorCount;gcAvailableMemoryBytes=[GC]::GetGCMemoryInfo().TotalAvailableMemoryBytes;elapsedMs=$watch.Elapsed.TotalMilliseconds;nodes=@($states.Values);failure=if($failure){Format-HfFailure $failure 'TestScheduler'}else{$null};secondaryFailures=@($secondary.ToArray());mergeOrder=@($Nodes.name)})
    }
    if($failure){throw $failure}
}
