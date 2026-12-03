# Format a PowerShell ErrorRecord or a managed exception for the existing local
# diagnostics channel. The stage identifies the operation; nested failures,
# invocation position and native data remain available for the final export.
function Format-HfFailure {
    param([Parameter(Mandatory)][object]$Record,[string]$Stage='unknown')
    $taskText=[Text.StringBuilder]::new()
    [void]$taskText.AppendLine("[HF1TW.PowerShell.Failure] stage=$Stage")
    $taskException=if($Record -is [Management.Automation.ErrorRecord]){$Record.Exception}elseif($Record -is [Exception]){$Record}else{$null}
    if($Record -is [Management.Automation.ErrorRecord]){
        foreach($taskName in @('FullyQualifiedErrorId','CategoryInfo','ScriptStackTrace','ErrorDetails','TargetObject')){[void]$taskText.AppendLine($taskName+'='+[string]$Record.$taskName)}
        $taskInvocation=$Record.InvocationInfo
        if($null -ne $taskInvocation){
            foreach($taskName in @('MyCommand','InvocationName','ScriptName','ScriptLineNumber','OffsetInLine','Line','PositionMessage','PipelinePosition','PipelineLength')){[void]$taskText.AppendLine('InvocationInfo.'+$taskName+'='+[string]$taskInvocation.$taskName)}
        }
    }else{[void]$taskText.AppendLine('ErrorRecord=unavailable; caller supplied an Exception only')}
    $taskPending=[Collections.Generic.Queue[object]]::new()
    $taskSeen=[Collections.Generic.List[object]]::new()
    if($null -ne $taskException){$taskPending.Enqueue(@{exception=$taskException;relation='root'})}
    while($taskPending.Count){
        $taskNode=$taskPending.Dequeue();$taskError=$taskNode.exception;$taskPrior=-1
        for($taskIndex=0;$taskIndex -lt $taskSeen.Count;$taskIndex++){if([object]::ReferenceEquals($taskSeen[$taskIndex],$taskError)){$taskPrior=$taskIndex;break}}
        if($taskPrior -ge 0){[void]$taskText.AppendLine($taskNode.relation+' ref='+$taskPrior);continue}
        $taskId=$taskSeen.Count;$taskSeen.Add($taskError)
        [void]$taskText.AppendLine('exception='+$taskId+' relation='+$taskNode.relation+' type='+$taskError.GetType().FullName)
        foreach($taskName in @('Message','HResult','StackTrace','Source','TargetSite')){
            try{[void]$taskText.AppendLine($taskName+'='+[string]$taskError.$taskName)}
            catch{[void]$taskText.AppendLine($taskName+'=unknown (getter failed)');$taskPending.Enqueue(@{exception=$_.Exception;relation='captureFailure:'+$taskId+':'+$taskName})}
        }
        if($null -ne $taskError.InnerException){$taskPending.Enqueue(@{exception=$taskError.InnerException;relation='inner:'+$taskId})}
        if($taskError -is [AggregateException]){for($taskIndex=0;$taskIndex -lt $taskError.InnerExceptions.Count;$taskIndex++){$taskPending.Enqueue(@{exception=$taskError.InnerExceptions[$taskIndex];relation='aggregate:'+$taskId+':'+$taskIndex})}}
        if($taskError -is [ComponentModel.Win32Exception]){[void]$taskText.AppendLine('NativeErrorCode='+$taskError.NativeErrorCode)}
        $taskEntries=$null
        try {
            $taskEntries=$taskError.Data.GetEnumerator();$taskDataIndex=0
            while($taskEntries.MoveNext()) {
                $taskPrefix='Data['+$taskDataIndex+']';$taskDataIndex++
                foreach($taskPart in @('Key','Value')) {
                    try {
                        $taskValue=$taskEntries.$taskPart
                        $taskValueType=if($null -eq $taskValue){'null'}else{$taskValue.GetType().FullName}
                        [void]$taskText.AppendLine($taskPrefix+'.'+$taskPart+'Type='+$taskValueType)
                        $taskFormatted=if($null -eq $taskValue){'null'}else{$taskValue.ToString()}
                        [void]$taskText.AppendLine($taskPrefix+'.'+$taskPart+'='+$taskFormatted)
                    } catch {
                        [void]$taskText.AppendLine($taskPrefix+'.'+$taskPart+'=unknown (capture failed)')
                        $taskPending.Enqueue(@{exception=$_.Exception;relation='captureFailure:'+$taskId+':'+$taskPrefix+'.'+$taskPart})
                    }
                }
            }
            [void]$taskText.AppendLine('Data.count='+$taskDataIndex)
        } catch {
            [void]$taskText.AppendLine('Data.enumeration=incomplete; remaining entries unknown')
            $taskPending.Enqueue(@{exception=$_.Exception;relation='captureFailure:'+$taskId+':Data.enumeration'})
        } finally {
            if($taskEntries -is [IDisposable]) {
                try{$taskEntries.Dispose()}catch{$taskPending.Enqueue(@{exception=$_.Exception;relation='captureFailure:'+$taskId+':Data.Dispose'})}
            }
        }
    }
    [void]$taskText.AppendLine('[HF1TW.PowerShell.Failure.End] stage='+$Stage)
    $taskText.ToString()
}

function Write-HfFailure {
    param([Parameter(Mandatory)][object]$Record,[string]$Stage='unknown',[string]$Path,[switch]$Quiet)
    # This fallback never turns a diagnostic write failure into a replacement business error.
    $script:HfLastFailure=$Record
    try{$taskFailureText=Format-HfFailure $Record $Stage}
    catch{$script:HfLastDiagnosticFailure=$_;$taskFailureText="Failure formatting incomplete: stage=$Stage`n$Record`n$_"}
    if(-not $Quiet -or -not $Path){try{[Console]::Error.WriteLine($taskFailureText)}catch{$script:HfLastDiagnosticFailure=$_}}
    if($Path){
        try{[IO.File]::AppendAllText($Path,$taskFailureText,[Text.UTF8Encoding]::new($false))}
        catch{
            $script:HfLastDiagnosticFailure=$_
            try{[Console]::Error.WriteLine($taskFailureText)}catch{$script:HfLastDiagnosticFailure=$_}
            try{[Console]::Error.WriteLine((Format-HfFailure $_ ('FailureExport path='+$Path)))}catch{$script:HfLastDiagnosticFailure=$_}
        }
    }
}

