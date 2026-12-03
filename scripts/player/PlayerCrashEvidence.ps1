# Windows PowerShell 5.1. Read-only game and Windows crash sources for the player export.
# All output paths belong to the current export. Source paths and report IDs remain in the
# index, independently of the collision-free archive member names.
function Add-PlayerProbe($Evidence,[string]$Kind,[string]$Path,[string]$Status,[string]$Basis) {
    $row=[ordered]@{kind=$Kind;source=$Path;status=$Status;basis=$Basis;member=$null}
    $Evidence.probes.Add($row)
    return $row
}

# Record the original ErrorRecord at the failing source and keep independent providers running.
function Write-PlayerProbeFailure($Evidence,$Record,[string]$Kind,[string]$Path) {
    Write-PlayerExportSourceFailure $Evidence.context $Evidence.failures $Record ('Player.Export.'+$Kind) $Path
}

# Stage a single file. Unicode names and punctuation of external report members are preserved
# in source metadata. A verified byte-identical dump may share one archive member across paths.
function Copy-PlayerEvidence($Evidence,[string]$Kind,[string]$Path,[string]$Basis,[string]$Member) {
    $row=Add-PlayerProbe $Evidence $Kind $Path 'CHECKING' $Basis
    try{
        $full=Assert-PlayerPath $Path
        if($Evidence.paths.ContainsKey($full)){
            $prior=$Evidence.paths[$full];$row.status=$prior.status;$row.member=$prior.member
            return $row
        }
        if(-not $Member){
            $extension=[IO.Path]::GetExtension($full)
            if($extension -notmatch '^\.[a-zA-Z0-9]{1,12}$'){$extension='.bin'}
            $Member='crash/'+$Kind+'/'+(Get-PlayerTextHash $full.ToUpperInvariant())+$extension.ToLowerInvariant()
        }
        $row.status=Copy-PlayerExportSource $Evidence.context $Evidence.failures $Evidence.files ([IO.Path]::GetDirectoryName($full)) ([IO.Path]::GetFileName($full)) $Evidence.root $Member -Live
        if($row.status -cin @('COPIED','PARTIAL_READ')){
            $file=$Evidence.files[$Evidence.files.Count-1]
            $row.member=$file.path
            if($row.status -ceq 'COPIED' -and $file.changedDuringRead){$row.status='CHANGED_DURING_READ'}
            if($row.status -ceq 'COPIED' -and [IO.Path]::GetExtension($full) -in @('.dmp','.mdmp','.hdmp')){
                $key=$file.sha256+'/'+$file.bytes
                if($Evidence.dumps.ContainsKey($key)){
                    $row.member=$Evidence.dumps[$key];$row.duplicateSha256=$file.sha256
                    # Only this operation's individually verified redundant staging copy is removed.
                    [HF1TW.Player.NativeFile]::DeleteMatching((Resolve-PlayerPath $Evidence.root $Member),$file.sha256)
                    $Evidence.files.RemoveAt($Evidence.files.Count-1)
                }else{$Evidence.dumps[$key]=$Member}
            }
        }
        $Evidence.paths[$full]=$row
    }catch{$row.status='UNAVAILABLE';Write-PlayerProbeFailure $Evidence $_ $Kind $Path}
    return $row
}

# Enumerate only an explicitly selected directory and filter direct children before inspecting
# them. Unreadable directories and genuine absence remain distinct observations.
function Get-PlayerEvidenceChild($Evidence,[string]$Kind,[string]$Directory,[string]$Filter,[string]$Basis) {
    $row=Add-PlayerProbe $Evidence $Kind $Directory 'CHECKING' ($Basis+'; filter='+$Filter)
    try{
        $path=Assert-PlayerPath $Directory
        if([HF1TW.Player.NativeFile]::Attributes($path) -eq -1){$row.status='NOT_FOUND';return}
        $row.status='NO_MATCH'
        foreach($child in Get-ChildItem -LiteralPath $path -Filter $Filter -Force -ErrorAction Stop){
            $row.status='FOUND';$child
        }
    }catch{$row.status='UNAVAILABLE';Write-PlayerProbeFailure $Evidence $_ $Kind $Directory}
}

# Descend only into a product crash directory or an identified WER report. Each child has
# its own disposition, including a rejected reparse point. Sibling files can still be saved.
function Copy-PlayerReportDirectory($Evidence,[string]$Kind,[string]$Directory,[string]$Basis) {
    $pending=New-Object 'Collections.Generic.Queue[string]'
    $pending.Enqueue($Directory)
    while($pending.Count){
        $parent=$pending.Dequeue()
        foreach($child in Get-PlayerEvidenceChild $Evidence $Kind $parent '*' $Basis){
            if($child.PSIsContainer){$pending.Enqueue($child.FullName)}
            else{[void](Copy-PlayerEvidence $Evidence $Kind $child.FullName $Basis)}
        }
    }
}

# Collect the installed app.info identity or the previously verified HF1 identity when Steam
# has removed the installation. Read only fixed log names, never other LocalLow game files.
function Add-PlayerUnityEvidence($Evidence) {
    $game=$Evidence.context.game.root
    $names=@('Empyrean','House Flipper Game')
    $basis='Verified HF1 Windows app.info identity, retained for post-uninstall discovery'
    if($game){
        $info=Join-Path $game 'HouseFlipper_Data/app.info'
        $identity=Copy-PlayerEvidence $Evidence 'UnityIdentity' $info 'Selected Steam app 613100' 'host/app.info'
        if($identity.member){
            try{
                $observed=[IO.File]::ReadAllLines((Resolve-PlayerPath $Evidence.root $identity.member),[Text.UTF8Encoding]::new($false,$true))
                if($observed.Count -ne 2){throw "Unity app.info expected two components: observed=$($observed.Count) path=$info"}
                foreach($part in $observed){
                    if([string]::IsNullOrWhiteSpace($part) -or $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $part -in @('.','..') -or $part -match '[ .]$|^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)'){throw "Invalid Unity app.info component: path=$info value='$part'"}
                }
                if($observed[0] -ine $names[0] -or $observed[1] -ine $names[1]){
                    $version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Assert-PlayerPath (Join-Path $game 'HouseFlipper.exe')))
                    if($version.CompanyName -ine $observed[0] -or $version.ProductName -ine $observed[1]){
                        throw "Uncorroborated Unity identity: app.info='$($observed -join ' / ')' executable='$($version.CompanyName) / $($version.ProductName)' verified HF1 identity='$($names -join ' / ')'; retaining verified HF1 locations"
                    }
                }
                $names=$observed;$basis='Selected Steam app 613100 app.info matches corroborated HF1 product identity'
            }catch{Write-PlayerProbeFailure $Evidence $_ 'UnityIdentity' $info}
        }
    }
    $identityPath=$names[0]+'\'+$names[1]
    $unity=Join-Path ([IO.Path]::GetDirectoryName($Evidence.context.environment.local.TrimEnd('\'))) ('LocalLow\'+$identityPath)
    foreach($leaf in @('Player.log','Player-prev.log','output_log.txt')){
        [void](Copy-PlayerEvidence $Evidence 'UnityLog' (Join-Path $unity $leaf) $basis ('unity/'+$leaf))
    }
    $roots=@((Join-Path $env:TEMP ($identityPath+'\Crashes')),(Join-Path $unity 'Crashes'))
    foreach($crashes in ($roots|Select-Object -Unique)){
        foreach($dir in Get-PlayerEvidenceChild $Evidence 'UnityCrash' $crashes '*' $basis){
            if($dir.PSIsContainer){Copy-PlayerReportDirectory $Evidence 'UnityCrash' $dir.FullName ($basis+'; Unity crash directory='+$dir.Name)}
            else{[void](Copy-PlayerEvidence $Evidence 'UnityCrash' $dir.FullName $basis)}
        }
    }
}

# Bind an image path when it is supplied. Matching just a basename never identifies a
# particular process generation. The index preserves exact XML/report fields separately.
function Test-PlayerCrashImage($Evidence,[string]$Name,[string]$Path) {
    if($Evidence.exe -and $Path -and $Path -ieq (Join-Path ([IO.Path]::GetDirectoryName($Evidence.exe)) 'UnityCrashHandler64.exe')){
        return (-not $Name -or [IO.Path]::GetFileName($Name) -ieq 'UnityCrashHandler64.exe')
    }
    if($Name -and [IO.Path]::GetFileName($Name) -ine 'HouseFlipper.exe'){return $false}
    if($Path -and [IO.Path]::GetFileName($Path) -ine 'HouseFlipper.exe'){return $false}
    if($Path -and $Evidence.exe -and $Path -ine $Evidence.exe){return $false}
    return [bool]($Name -or $Path)
}

# Record reports without combining process generations. A report GUID can join the two
# Windows providers and a .wer; a PID or nearest timestamp alone never performs such a join.
function Add-PlayerWerReport($Evidence) {
    foreach($base in $Evidence.werRoots){
        foreach($store in @('ReportArchive','ReportQueue')){
            $directory=Join-Path $base $store
            $candidates=@(foreach($pattern in @('*HouseFlipper*','*UnityCrashHandle*')){
                Get-PlayerEvidenceChild $Evidence 'WER' $directory $pattern 'HF1 executable or Unity helper; helper requires exact installed path'
            })
            foreach($dir in $candidates){
                if(-not $dir.PSIsContainer -or $dir.Name -notmatch '^(?:AppCrash|AppHang|NonCritical|Critical|BEX(?:64)?)_(HouseFlipper(?:\.exe)?|UnityCrashHandle[^_]*)_'){continue}
                $helper=$dir.Name -like '*_UnityCrashHandle*'
                $report=Join-Path $dir.FullName 'Report.wer'
                $fields=@{}
                try{
                    [void](Assert-PlayerPath $report)
                    if([HF1TW.Player.NativeFile]::Attributes($report) -ne -1){
                        foreach($line in [IO.File]::ReadLines($report)){
                            if($line -match '^([^=]+)=(.*)$'){$fields[$matches[1]]=$matches[2]}
                        }
                    }
                }catch{Write-PlayerProbeFailure $Evidence $_ 'WERMetadata' $report}
                $appName=$fields['NsAppName'];if(-not $appName){$appName=$fields['Sig[0].Value']}
                $appPath=$fields['AppPath']
                if($helper -and (-not $appPath -or -not $Evidence.exe -or $appPath -ine (Join-Path ([IO.Path]::GetDirectoryName($Evidence.exe)) 'UnityCrashHandler64.exe'))){continue}
                if(($appName -or $appPath) -and -not (Test-PlayerCrashImage $Evidence $appName $appPath)){continue}
                $basis='HF1 WER directory; process generation unverified'
                if($appPath){$basis='WER AppPath='+$appPath}
                $row=[ordered]@{kind='WER';source=$report;reportId=$fields['ReportIdentifier'];integratorReportId=$fields['IntegratorReportIdentifier'];appPath=$appPath;eventType=$fields['EventType'];eventTime=$fields['EventTime'];utc=$null;basis=$basis}
                $Evidence.incidents.Add($row)
                foreach($id in @($row.reportId,$row.integratorReportId)){if($id){$Evidence.reportIds[$id]=$report}}
                if($helper){foreach($id in @($row.reportId,$row.integratorReportId)){if($id -match '^[a-f0-9-]{36}$'){$Evidence.helperReports[$id]=$appPath}}}
                if($row.eventTime){
                    try{$row.utc=[DateTime]::FromFileTimeUtc([long]$row.eventTime).ToString('o')}catch{Write-PlayerProbeFailure $Evidence $_ 'WEREventTime' $report}
                }
                Copy-PlayerReportDirectory $Evidence 'WER' $dir.FullName ($basis+'; report='+$row.reportId)
                foreach($field in $fields.Keys){
                    if($field -match '^File\[\d+\]\.(?:Path|Original\.Path|CabName)$' -and [IO.Path]::IsPathRooted($fields[$field])){Add-PlayerWerAttachment $Evidence $fields[$field] $row.reportId}
                }
            }
        }
    }
}

# Save attached files named by WER, only beneath known WER stores or the user's WER temp
# namespace. A path in an arbitrary report cannot authorize reading another document.
function Add-PlayerWerAttachment($Evidence,[string]$Text,[string]$ReportId) {
    foreach($line in @($Text -split '[\r\n]+'|Where-Object {$_.Trim()})){
        $path=$line.Trim()
        if($path.StartsWith('\\?\')){$path=$path.Substring(4)}
        try{
            if(-not [IO.Path]::IsPathRooted($path)){throw "WER attachment requires an absolute path: $path"}
            $full=[IO.Path]::GetFullPath($path)
            $allowed=$false
            foreach($root in $Evidence.werRoots){if($full.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){$allowed=$true;break}}
            if($full.StartsWith($env:TEMP.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){$allowed=$true}
            if($allowed){[void](Copy-PlayerEvidence $Evidence 'WERAttachment' $full ('WER AttachedFiles; report='+$ReportId))}
            else{[void](Add-PlayerProbe $Evidence 'WERAttachment' $full 'IDENTITY_UNKNOWN' ('Outside verified WER storage; report='+$ReportId))}
        }catch{Write-PlayerProbeFailure $Evidence $_ 'WERAttachment' $path}
    }
}

# Request only HF1-named error/hang reports at the Event Log service. Use XML field names
# rather than localized messages. Preserve each accepted event as the complete ToXml result.
# Preserve the exact XML returned by Windows before deriving other incident metadata.
function Save-PlayerEventXml($Evidence,[long]$RecordId,[string]$XmlText) {
    $member='windows/Application-'+$RecordId+'.xml'
    $target=Resolve-PlayerPath $Evidence.root $member
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    $bytes=[Text.UTF8Encoding]::new($false).GetBytes($XmlText)
    $output=[IO.File]::Open($target,'CreateNew','Write','None')
    try{$output.Write($bytes,0,$bytes.Length)}finally{$output.Dispose()}
    $Evidence.files.Add([ordered]@{path=$member;bytes=[long]$bytes.Length;sha256=(Get-PlayerHash $target);source=('Application/'+$RecordId)})
    return $member
}

# Enumerate each provider independently so an unavailable channel query cannot hide other
# XML. Filter executable identity at source; only an exact selected path admits a helper.
function Add-PlayerEventEvidence($Evidence) {
    $gameSelector="Data[@Name='AppName']='HouseFlipper.exe' or Data[@Name='P1']='HouseFlipper.exe'"
    if($Evidence.exe){
        $helperPath=Join-Path ([IO.Path]::GetDirectoryName($Evidence.exe)) 'UnityCrashHandler64.exe'
        $gameSelector+=' or Data[@Name="AppPath"]="'+$helperPath+'" or Data[@Name="ExeFileName"]="'+$helperPath+'"'
    }
    foreach($spec in @(@('Application Error',1000),@('Application Hang',1002),@('Windows Error Reporting',1001))){
    $selector=$gameSelector
    if($spec[1] -eq 1001 -and $Evidence.helperReports.Count){$selector+=" or Data[@Name='P1']='UnityCrashHandler64.exe'"}
    $xpath="*[System[Provider[@Name='$($spec[0])'] and EventID=$($spec[1])] and EventData[$selector]]"
    $probe=Add-PlayerProbe $Evidence 'WindowsEvent' 'Application' 'CHECKING' $xpath
    try{
        $probe.status='NO_MATCH'
        Get-WinEvent -FilterXPath $xpath -LogName Application -ErrorAction Stop | ForEach-Object {
            $record=$_
            $xmlText=$null;$member=$null;$excluded=$false
            try{
                $xmlText=$record.ToXml();$xml=[xml]$xmlText
                $system=$xml.DocumentElement.System
                $fields=@{}
                foreach($node in $xml.DocumentElement.EventData.ChildNodes){if($node -is [Xml.XmlElement]){$fields[$node.GetAttribute('Name')]=$node.InnerText}}
                $name=$fields['AppName'];if(-not $name){$name=$fields['P1']}
                $exePath=$fields['AppPath'];if(-not $exePath){$exePath=$fields['ExeFileName']}
                $id=$fields['IntegratorReportId'];if(-not $id){$id=$fields['ReportId']}
                if(-not $exePath -and $id -and $Evidence.helperReports.ContainsKey($id)){$exePath=$Evidence.helperReports[$id]}
                $admit=Test-PlayerCrashImage $Evidence $name $exePath
                $excluded=-not $admit
                if($admit){
                    $provider=$system.Provider.GetAttribute('Name')
                    $basis=if($exePath){'Executable path supplied by provider'}elseif($id -and $Evidence.reportIds.ContainsKey($id)){'Same WER report identifier'}else{'HF1 executable name only; process generation unknown'}
                    $member=Save-PlayerEventXml $Evidence ([long]$system.EventRecordID) $xmlText
                    $row=[ordered]@{kind='WindowsEvent';provider=$provider;recordId=[long]$system.EventRecordID;eventId=[int]$system.EventID;utc=$system.TimeCreated.GetAttribute('SystemTime');reportId=$id;member=$member;basis=$basis;fields=$fields}
                    $Evidence.incidents.Add($row);$probe.status='COLLECTED'
                    if($id -and $exePath){$Evidence.reportIds[$id]=$member}
                    if($id -and $name -ieq 'UnityCrashHandler64.exe' -and $exePath){$Evidence.helperReports[$id]=$exePath}
                    if($fields['AttachedFiles']){Add-PlayerWerAttachment $Evidence $fields['AttachedFiles'] $id}
                }
            }catch{
                Write-PlayerProbeFailure $Evidence $_ 'WindowsEventRecord' ('Application/'+$record.RecordId)
                if($xmlText -and -not $excluded -and -not $member){
                    try{
                        $member=Save-PlayerEventXml $Evidence $record.RecordId $xmlText
                        $candidate=Add-PlayerProbe $Evidence 'WindowsEvent' ('Application/'+$record.RecordId) 'PARTIAL' ('OS query matched executable field; parsing failed: '+$xpath)
                        $candidate.member=$member
                    }catch{Write-PlayerProbeFailure $Evidence $_ 'WindowsEventXml' ('Application/'+$record.RecordId)}
                }
            }
            finally{if($record -is [IDisposable]){$record.Dispose()}}
        }
    }catch{
        if($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*'){$probe.status='UNAVAILABLE';Write-PlayerProbeFailure $Evidence $_ 'WindowsEvent' 'Application'}
    }
    }
}

# Inspect the effective Windows LocalDumps locations without changing registry values.
# The default and existing app-specific/global LocalDumps configuration are independent
# discovery sources. No dump is generated, and another process's dump is never opened.
function Add-PlayerLocalDump($Evidence) {
    $locations=@((Join-Path $Evidence.context.environment.local 'CrashDumps'))
    $key='Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps'
    foreach($path in @($key,($key+'\HouseFlipper.exe'))){
        $probe=Add-PlayerProbe $Evidence 'LocalDumpsConfig' $path 'NOT_FOUND' 'Read existing DumpFolder only'
        try{
            if(Test-Path -LiteralPath $path -ErrorAction Stop){
                $config=Get-ItemProperty -LiteralPath $path -ErrorAction Stop
                $folder=if($config.PSObject.Properties['DumpFolder']){$config.DumpFolder}
                if($folder){$locations+=[Environment]::ExpandEnvironmentVariables($folder);$probe.status='FOUND';$probe.folder=$folder}
                else{$probe.status='NO_OVERRIDE'}
            }
        }catch{$probe.status='UNAVAILABLE';Write-PlayerProbeFailure $Evidence $_ 'LocalDumpsConfig' $path}
    }
    foreach($folder in ($locations|Select-Object -Unique)){
        if(-not [IO.Path]::IsPathRooted($folder)){[void](Add-PlayerProbe $Evidence 'LocalDump' $folder 'IDENTITY_UNKNOWN' 'DumpFolder is not absolute');continue}
        foreach($item in Get-PlayerEvidenceChild $Evidence 'LocalDump' $folder 'HouseFlipper.exe.*' 'Exact executable prefix in LocalDumps directory'){
            if(-not $item.PSIsContainer -and $item.Name -match '^HouseFlipper\.exe(?:\.(?<pid>[0-9]+))?\.(?:dmp|mdmp|hdmp)$'){
                $row=Copy-PlayerEvidence $Evidence 'LocalDump' $item.FullName 'HF1 LocalDumps filename; process generation unverified'
                $row['fileNamePid']=$matches['pid']
            }
        }
    }
}

# Read exact installed-module/loader identity without redistributing host assemblies.
# Distinguish the environment at export time from modules recorded in crash originals.
function Get-PlayerHostEvidence($Evidence) {
    $context=$Evidence.context;$game=$context.game.root
    if(-not $game){[void](Add-PlayerProbe $Evidence 'Installation' $Evidence.exe 'IDENTITY_UNKNOWN' 'No unique current Steam installation');return}
    $identity=@('HouseFlipper.exe','UnityPlayer.dll','UnityCrashHandler64.exe','MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll','HouseFlipper_Data/Plugins/x86_64/discord_game_sdk.dll','HouseFlipper_Data/Managed/Assembly-CSharp.dll','winhttp.dll','doorstop_config.ini','BepInEx/core/BepInEx.dll','BepInEx/core/0Harmony.dll')
    foreach($name in @('HF1TW.Plugin','HF1TW.Core','HF1TW.Compatibility')){foreach($ext in @('dll','pdb')){$identity+=$script:PModule+$name+'.'+$ext}}
    $identity+=$script:PModule+'zh-TW.json'
    foreach($relative in $identity){
        $path=Join-Path $game $relative
        $row=[ordered]@{path=$path;present=$null;bytes=$null;sha256=$null;version=$null}
        try{
            [void](Assert-PlayerPath $path)
            $row.present=[HF1TW.Player.NativeFile]::Attributes($path) -ne -1
            if($row.present){
                $length=$null
                $row.sha256=Get-PlayerHash $path $null ([ref]$length)
                $row.bytes=$length
                if([IO.Path]::GetExtension($path) -in @('.dll','.exe')){$row.version=[Diagnostics.FileVersionInfo]::GetVersionInfo($path).FileVersion}
            }
        }catch{$row.error=$_.Exception.ToString();Write-PlayerProbeFailure $Evidence $_ 'HostIdentity' $path}
        $row
    }
    foreach($proc in [Diagnostics.Process]::GetProcessesByName('HouseFlipper')){
        try{
            $path=$proc.MainModule.FileName
            if($path -ieq $Evidence.exe){$Evidence.processes.Add(@{pid=$proc.Id;createdUtc=$proc.StartTime.ToUniversalTime().ToString('o');exe=$path;observedUtc=[DateTime]::UtcNow.ToString('o')})}
        }catch{Write-PlayerProbeFailure $Evidence $_ 'RunningGame' ('HouseFlipper PID '+$proc.Id)}
        finally{$proc.Dispose()}
    }
    [void](Copy-PlayerEvidence $Evidence 'SteamManifest' $context.game.manifest 'Selected Steam app 613100 at export' 'host/appmanifest_613100.acf')
    [void](Copy-PlayerEvidence $Evidence 'Receipt' (Join-Path $game $script:PReceipt) 'Fixed installed ownership receipt' 'host/ownership.json')
    $instance=Get-PlayerInstance $context
    $active=Copy-PlayerEvidence $Evidence 'Locator' (Join-Path $instance 'active.json') 'Selected Steam installation locator' 'host/active.json'
    if($active.member){
        try{
            $state=Read-PlayerJson (Resolve-PlayerPath $Evidence.root $active.member)
            if($state.schema -cne 'HF1TW.PlayerInstallation/1' -or $state.gameRoot -ine $game -or $state.tools -cnotmatch '^[a-f0-9]{12}(?:-[0-9TZ]+-[a-f0-9]{8})?$'){throw "Installed locator identity mismatch: $instance"}
            foreach($file in @('maintenance.json','tool-receipt.json','package-manifest.json')){
                [void](Copy-PlayerEvidence $Evidence 'ToolIdentity' (Join-Path $instance ($state.tools+'/'+$file)) 'Selected installation persistent maintenance bundle' ('host/'+$file))
            }
        }catch{Write-PlayerProbeFailure $Evidence $_ 'Locator' $instance}
    }
    foreach($dir in @($game,(Join-Path $game 'BepInEx'))){
        foreach($filter in @('preloader_*.log','doorstop*.log','output_log.txt')){
            foreach($item in Get-PlayerEvidenceChild $Evidence 'Bootstrap' $dir $filter 'Known loader or Unity diagnostic filename'){
                if(-not $item.PSIsContainer){[void](Copy-PlayerEvidence $Evidence 'Bootstrap' $item.FullName 'Known loader or Unity diagnostic filename')}
            }
        }
    }
}

# Supplement the recent-history window with all same-installation operations active at
# recorded incident times and the immediately preceding maintenance transaction at each time.
function Get-PlayerIncidentRun($Evidence,[string]$LogRoot,[string]$Current) {
    $runs=@(Get-ChildItem -LiteralPath (Assert-PlayerPath $LogRoot) -Directory -ErrorAction Stop|Where-Object {$_.Name -cne $Current}|Sort-Object Name -Descending)
    $selected=@{};foreach($dir in ($runs|Select-Object -First 5)){$selected[$dir.FullName]=$dir}
    $times=@(foreach($row in $Evidence.incidents){if($row.utc){[DateTimeOffset]::Parse($row.utc,[Globalization.CultureInfo]::InvariantCulture).UtcDateTime}})
    if($times.Count -and $runs.Count){
        $previous=@{}
        foreach($dir in $runs){
            $summary=Join-Path $dir.FullName 'summary.json'
            try{
                [void](Assert-PlayerPath $summary)
                if([HF1TW.Player.NativeFile]::Attributes($summary) -eq -1){continue}
                $record=Read-PlayerJson $summary
                if(-not $record.ContainsKey('schema') -or $record.schema -cne 'HF1TW.PlayerOperation/1' -or -not $record.game -or -not $record.game.root){continue}
                if($Evidence.exe -and (Join-Path $record.game.root 'HouseFlipper.exe') -ine $Evidence.exe){continue}
                $start=[DateTimeOffset]::Parse($record.startedUtc).UtcDateTime
                $end=[DateTimeOffset]::Parse($record.endedUtc).UtcDateTime
                foreach($time in $times){
                    if($start -le $time -and $time -le $end){$selected[$dir.FullName]=$dir}
                    if($end -le $time -and $record.action -in @('Install','Repair','Uninstall') -and (-not $previous.ContainsKey($time) -or $previous[$time].end -lt $end)){$previous[$time]=@{end=$end;dir=$dir}}
                }
            }catch{Write-PlayerProbeFailure $Evidence $_ 'HistoryAssociation' $summary}
        }
        foreach($record in $previous.Values){$selected[$record.dir.FullName]=$record.dir}
    }
    return $selected.Values|Sort-Object Name -Descending
}

# Each provider is independent of Steam, BepInEx, every other provider and the availability
# of debug symbols. Return selection and attribution evidence even after an optional failure.
function Get-PlayerCrashEvidence($Context,$Failures,$Files,[string]$Root) {
    $game=$Context.game.root
    if(-not $game){$game=$Context.environment.selected}
    $e=@{context=$Context;failures=$Failures;files=$Files;root=$Root;exe=$(if($game){Join-Path $game 'HouseFlipper.exe'});probes=(New-Object 'Collections.Generic.List[object]');incidents=(New-Object 'Collections.Generic.List[object]');processes=(New-Object 'Collections.Generic.List[object]');helperReports=@{};reportIds=@{};dumps=@{};paths=@{};installation=@();werRoots=@((Join-Path $env:ProgramData 'Microsoft/Windows/WER'),(Join-Path $Context.environment.local 'Microsoft/Windows/WER'))}
    foreach($provider in @('Add-PlayerUnityEvidence','Add-PlayerWerReport','Add-PlayerEventEvidence','Add-PlayerLocalDump','Get-PlayerHostEvidence')){
        try{
            if($provider -ceq 'Get-PlayerHostEvidence'){$e.installation=@(Get-PlayerHostEvidence $e)}
            else{& $provider $e}
        }catch{Write-PlayerProbeFailure $e $_ $provider $provider}
    }
    return $e
}

# Shared player export used by the persistent BAT and standalone bundle. Source locations
# come from the selected player environment. Only this operation's records and export root
# receive writes. Archive failures leave the verified staging files and index intact.
function Export-PlayerDiagnosticArchive($Context,$ExportFailures,[string]$ExportRoot) {
    $environment=$Context.environment
    $messages=$Context.messages
    $records=$Context.records
    $operation=$Context.operation
    Show-PlayerText $context $messages.exportCollect
    # Select recent completed operation directories. Copy original bytes rather than
    # rendering their contents into a new summary.
    $logsRoot=Resolve-PlayerPath $environment.local 'HF1TW/Player/logs'
    $files=New-Object 'Collections.Generic.List[object]'
    $evidence=Get-PlayerCrashEvidence $context $exportFailures $files $exportRoot
    try{$runs=@(Get-PlayerIncidentRun $evidence $logsRoot $operation)}
    catch{Write-PlayerExportSourceFailure $context $exportFailures $_ 'Player.Export.History' $logsRoot;$runs=@()}
    foreach($run in $runs){foreach($name in @('operation.jsonl','summary.json','failure.original.log','bootstrap.failure.original.log','remove-plan.json','uninstall-results.json','rollback-result.json','transaction.json','new-ownership.json','new-ownership-complete.json','reinstall-decision.json','shared-loader.json','rollback/ownership.json','rollback/active.original.json')){
        [void](Copy-PlayerEvidence $evidence 'Operation' (Join-Path $run.FullName $name) 'Recent operation or installation transaction preceding an observed incident' ($run.Name+'/'+$name))
    }}
    # A readable historical or live log does not identify the current game session.
    # Keep the current operation's diagnostic last so it includes source failures.
    $rawStatus='MISSING_CURRENT_SESSION_UNKNOWN'
    if($context.game.root){
        $observation=Copy-PlayerEvidence $evidence 'LoaderLog' (Join-Path $context.game.root 'BepInEx/LogOutput.log') 'Selected installation; log may be historical' 'LogOutput.original.log'
        $raw=$observation.status
        if($raw -cin @('COPIED','CHANGED_DURING_READ')){$rawStatus='OBSERVED_BYTES_UNCLASSIFIED_CURRENT_SESSION_UNKNOWN'}
        elseif($raw -ceq 'PARTIAL_READ'){$rawStatus='PARTIAL_BYTES_CURRENT_SESSION_UNKNOWN'}
        elseif($raw -ceq 'UNAVAILABLE'){$rawStatus='READ_FAILED_CURRENT_SESSION_UNKNOWN'}
    }
    [void](Copy-PlayerExportSource $context $exportFailures $files $records 'failure.original.log' $exportRoot 'export-diagnostics.original.log')
    $context.exportCompleteness=if($exportFailures.Count -or @($evidence.probes|Where-Object status -CEQ 'CHANGED_DURING_READ').Count){'PARTIAL'}else{'ENUMERATED_SOURCES_CHECKED'}
    $indexPath=Join-Path $exportRoot 'export-index.json'
    $index=[ordered]@{schema='HF1TW.PlayerExport/2';rawLog=$rawStatus;installation=$evidence.installation;files=$files.ToArray();sourceFailures=$exportFailures.ToArray();sourceCompleteness=$context.exportCompleteness;automaticUpload=$false;saveData='NOT_ACCESSED';currentSession='UNKNOWN';sharing='USER_REVIEW_REQUIRED';probes=$evidence.probes.ToArray();incidentRecords=$evidence.incidents.ToArray();attribution='Read individual event, report and source identities; no automatic current-session attribution';incidentCompleteness='UNKNOWN';rootCause='UNKNOWN';observedHost=@{utc=[DateTime]::UtcNow.ToString('o');os=[Environment]::OSVersion.VersionString;x64=[Environment]::Is64BitOperatingSystem;game=$context.game;processes=$evidence.processes.ToArray()};dumpMembers=@($evidence.dumps.Values)}
    $missingReferences=@($evidence.probes|Where-Object {$_.kind -ceq 'WERAttachment' -and -not $_.member})
    if($missingReferences.Count){$index.incidentCompleteness='REFERENCED_ARTIFACTS_UNAVAILABLE'}
    elseif($evidence.incidents.Count -and -not $evidence.dumps.Count){$index.incidentCompleteness='NO_CRASH_DUMP_OBTAINED'}
    if(-not $evidence.incidents.Count){$index.incidentCompleteness='NO_WINDOWS_INCIDENT_IDENTIFIED'}
    $index['stagedOriginals']=$exportRoot
    Write-PlayerJson $indexPath $index
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=Assert-PlayerPath ($exportRoot+'.zip')
    $context.affectedPath=$zip
    $members=[ordered]@{}
    $sizes=@{}
    foreach($file in $files){$members.Add($file.path,$file.sha256);$sizes[$file.path]=$file.bytes}
    $members.Add('export-index.json',(Get-PlayerHash $indexPath))
    $sizes['export-index.json']=([IO.FileInfo]$indexPath).Length
    $names=@($members.Keys)
    Show-PlayerText $context $messages.exportArchive
    $writer=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
    try{foreach($name in $names){$entry=$writer.CreateEntry($name,[IO.Compression.CompressionLevel]::Optimal);$sourceStream=[IO.File]::OpenRead((Resolve-PlayerPath $exportRoot $name));try{$entryStream=$entry.Open();try{$sourceStream.CopyTo($entryStream)}finally{$entryStream.Dispose()}}finally{$sourceStream.Dispose()}}}finally{$writer.Dispose()}
    # Reopen the actual export. Compare the complete entry set and every member hash so
    # successful compression alone cannot qualify a partial archive.
    $archive=[IO.Compression.ZipFile]::OpenRead($zip)
    try{
        if($archive.Entries.Count -ne $names.Count){Write-PlayerValidationError 'PlayerExportArchiveSet' $names @($archive.Entries|ForEach-Object FullName) $zip};$seen=@{}
        foreach($entry in $archive.Entries){
            if($entry.FullName -cnotin $names -or $seen.ContainsKey($entry.FullName)){Write-PlayerValidationError 'PlayerExportArchiveEntry' $names $entry.FullName $zip};$seen[$entry.FullName]=$true
            $stream=$entry.Open();$sha=[Security.Cryptography.SHA256]::Create();try{$actual=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$stream.Dispose();$sha.Dispose()}
            if($actual -cne $members[$entry.FullName]){Write-PlayerValidationError 'PlayerExportArchiveHash' $members[$entry.FullName] $actual ($zip+' / '+$entry.FullName)}
            if($entry.Length -ne $sizes[$entry.FullName]){Write-PlayerValidationError 'PlayerExportArchiveLength' $sizes[$entry.FullName] $entry.Length ($zip+' / '+$entry.FullName)}
        }
    }finally{$archive.Dispose()}
    if($context.exportCompleteness -ceq 'PARTIAL' -or $missingReferences.Count -or $index.incidentCompleteness -ceq 'NO_CRASH_DUMP_OBTAINED'){Show-PlayerText $context $messages.exportPartial 'Warning'}
    Write-PlayerStage $context '03' 'OK' ($messages.exported+(Get-PlayerDisplayPath $context $zip))
}
