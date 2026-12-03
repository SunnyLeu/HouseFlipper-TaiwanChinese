# Inspect a complete, existing Windows loader without loading or executing its
# code. The transaction retains its own previous observations and never replaces
# any part of a foreign loader. Runtime hooks check the APIs they actually use.
function Assert-HfInstalledLoaderFile {
    param([string]$Path,[string]$Relative)
    if ($Relative.StartsWith('BepInEx/core/',[StringComparison]::Ordinal)) {
        $identity = [Reflection.AssemblyName]::GetAssemblyName($Path)
        $expected = [IO.Path]::GetFileNameWithoutExtension($Relative)
        if ($identity.Name -cne $expected -or $identity.ProcessorArchitecture -notin @('None','MSIL','Amd64')) {
            throw "Shared loader assembly mismatch: path=$Path expected=$expected observed=$identity architecture=$($identity.ProcessorArchitecture)"
        }
        return
    }
    if ($Relative -cin @('winhttp.dll','doorstop_config.ini')) {
        # Both callers deploy the same inspected helper source. Only our helper is compiled;
        # it reads the host image as data and delegates INI interpretation to the Windows API.
        if (-not ('HF1TW.Player.InstalledLoader' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'HostChecks.cs')
        }
        if ($Relative -ceq 'winhttp.dll') { [HF1TW.Player.InstalledLoader]::ValidateImage($Path) }
        else {
            $enabled='';$configured=''
            $resolved=[HF1TW.Player.InstalledLoader]::ValidateProfile($Path,[ref]$enabled,[ref]$configured)
            $expected=[IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Path)),'BepInEx','core','BepInEx.Preloader.dll')
            if(-not [string]::Equals($resolved,$expected,[StringComparison]::Ordinal)){
                try{Assert-HfPreloaderIdentity $Path $expected $resolved}
                catch{
                    $_.Exception.Data['profile']=$Path;$_.Exception.Data['enabled']=$enabled;$_.Exception.Data['target_assembly']=$configured
                    $_.Exception.Data['expected']=$expected;$_.Exception.Data['resolved']=$resolved
                    throw
                }
            }
        }
    }
    # The Doorstop version text identifies a distribution, not an API used by
    # the plugin. Both it and the loader binaries remain under their original owner.
}

# The exact target uses the normal transaction guard. For another spelling, validate
# the protected path first, ask Windows about its names, then inspect the offered path
# and compare both open files. No component of an unrelated configured tree is opened.
function Assert-HfPreloaderIdentity([string]$ProfilePath,[string]$Expected,[string]$Resolved) {
    if(-not ('HF1TW.Player.NativeFile' -as [type])){
        Add-Type -Path (Join-Path $PSScriptRoot 'PlayerSupport.cs')
    }
    foreach($target in @($Expected,$Resolved)){
        if([string]::Equals($target,$Resolved,[StringComparison]::Ordinal) -and
            -not [string]::Equals($Expected,$Resolved,[StringComparison]::OrdinalIgnoreCase)){
            try{$admitted=[HF1TW.Player.InstalledLoader]::IsProtectedSpelling($Expected,$Resolved)}
            catch{$_.Exception.Data['profile']=$ProfilePath;$_.Exception.Data['expected']=$Expected;$_.Exception.Data['resolved']=$Resolved;throw}
            if(-not $admitted){throw "Doorstop preloader redirected: profile=$ProfilePath expected=$Expected resolved=$Resolved"}
        }
        $ancestors=[Collections.Generic.Stack[string]]::new()
        for($part=$target;$part;$part=[IO.Path]::GetDirectoryName($part)){$ancestors.Push($part)}
        while($ancestors.Count){
            $part=$ancestors.Pop()
            $attributes=[HF1TW.Player.NativeFile]::Attributes($part)
            if($attributes -eq -1 -or ($attributes -band 1024) -or ($part -ceq $target -and ($attributes -band 16))){
                throw "Unsafe Doorstop target: profile=$ProfilePath expected=$Expected resolved=$Resolved component=$part attributes=$attributes"
            }
        }
    }
    Assert-HfPreloaderFileId $ProfilePath $Expected $Resolved
}

# The caller has checked both local paths and their ancestors. Holding both files
# at once distinguishes the same directory entry from copies containing equal bytes.
function Assert-HfPreloaderFileId([string]$ProfilePath,[string]$Expected,[string]$Resolved) {
    $protectedFile=[IO.File]::OpenRead($Expected)
    try{
        $configuredFile=[IO.File]::OpenRead($Resolved)
        try{
            $original=[HF1TW.Player.NativeFile]::Identity($protectedFile,$false)
            $configured=[HF1TW.Player.NativeFile]::Identity($configuredFile,$false)
            if($original -match ':0{16}$' -or $configured -match ':0{16}$'){
                throw "Doorstop file index unavailable: profile=$ProfilePath expected=$Expected id=$original resolved=$Resolved id=$configured"
            }
            if($original -cne $configured){
                throw "Doorstop preloader identity mismatch: profile=$ProfilePath expected=$Expected id=$original resolved=$Resolved id=$configured"
            }
        }finally{$configuredFile.Dispose()}
    }finally{$protectedFile.Dispose()}
}

# Steam stores cumulative totals even after an update finishes. Read each
# counter as an unsigned decimal and return null only for an omitted key.
# Duplicate, invalid and overflowing fields cannot authorize file writes.
function Read-HfSteamCounter {
    param([string]$Text,[string]$Name,[string]$Manifest)
    $rows=[regex]::Matches($Text,'"'+[regex]::Escape($Name)+'"\s+"([^"]*)"',[Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if($rows.Count -eq 0){return $null}
    $number=[uint64]0
    if($rows.Count -ne 1 -or $rows[0].Groups[1].Value -cnotmatch '^[0-9]+$' -or -not [uint64]::TryParse($rows[0].Groups[1].Value,[ref]$number)){
        throw ("Unknown Steam counter: manifest=$Manifest field=$Name observed="+(($rows|ForEach-Object {$_.Value}) -join ', '))
    }
    return $number
}

# Classify outstanding work from total and completed bytes. Some fully
# installed manifests omit both counters, or declare zero without a completed
# count. Never treat an unreadable nonzero total as a completed transfer.
function Get-HfSteamTransfer {
    param([string]$Text,[string]$Manifest)
    foreach($pair in @(@('BytesToDownload','BytesDownloaded'),@('BytesToStage','BytesStaged'),@('BytesToUpdate','BytesUpdated'))){
        $total=Read-HfSteamCounter $Text $pair[0] $Manifest
        $done=Read-HfSteamCounter $Text $pair[1] $Manifest
        if($null -eq $total -and $null -eq $done){continue}
        if($null -eq $total -or ($total -gt 0 -and $null -eq $done) -or ($null -ne $done -and $done -gt $total)){
            throw ("Unknown Steam progress: manifest=$Manifest totalField="+$pair[0]+" total=$total completedField="+$pair[1]+" completed=$done")
        }
        if($total -gt 0 -and $done -lt $total){[pscustomobject]@{counter=$pair[0];total=$total;completed=$done}}
    }
}
