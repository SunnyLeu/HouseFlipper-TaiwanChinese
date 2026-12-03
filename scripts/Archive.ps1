# Reopen the archive, reject additional or ambiguous entries, then compare bytes
# against the inventory read from the unpacked bundle. Returns a content-bound
# readback including the archive hash, or throws before accepting any mismatch.
function Assert-PlayerArchive {
    param([Parameter(Mandatory)][string]$PackageRoot,[Parameter(Mandatory)][string]$ArchivePath)
    # Verify exact paths, unique names and hashes both on disk and inside the compressed archive.
    Assert-NoReparsePath $PackageRoot
    Assert-NoReparsePath $ArchivePath
    $taskRoot=[IO.Path]::GetFullPath($PackageRoot).TrimEnd('\','/')
    $taskSums=Join-Path $taskRoot 'SHA256SUMS.txt'
    $taskExpected=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $taskFolded=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($taskLine in [IO.File]::ReadAllLines($taskSums)){
        if($taskLine -cnotmatch '^([a-f0-9]{64})  (.+)$'){throw 'ArchiveChecksumSyntax'}
        $taskSha=$Matches[1];$taskName=$Matches[2]
        if($taskName -ceq 'SHA256SUMS.txt' -or $taskName.Contains('\') -or $taskName.Contains(':') -or $taskName.StartsWith('/') -or $taskName -match '(^|/)\.{1,2}(/|$)' -or $taskName.EndsWith('/') -or $taskName -match '//|[\x00-\x1f]'){throw 'ArchiveChecksumPath'}
        if(-not $taskFolded.Add($taskName)){throw 'ArchiveChecksumDuplicateOrCaseCollision'}
        $taskExpected.Add($taskName,$taskSha)
    }
    if($taskExpected.Count -eq 0){throw 'ArchiveChecksumEmpty'}
    $taskExpected.Add('SHA256SUMS.txt',(Get-Sha256 $taskSums))
    $taskDirectories=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($taskName in $taskExpected.Keys){$taskParent=[IO.Path]::GetDirectoryName($taskName).Replace('\','/');while($taskParent){[void]$taskDirectories.Add($taskParent);$taskParent=[IO.Path]::GetDirectoryName($taskParent).Replace('\','/')}}
    foreach($taskDirectory in Get-ChildItem -LiteralPath $taskRoot -Recurse -Directory -Force){Assert-NoReparsePath $taskDirectory.FullName;$taskRelative=$taskDirectory.FullName.Substring($taskRoot.Length+1).Replace('\','/');if(-not $taskDirectories.Contains($taskRelative)){throw 'ArchiveChecksumDirectorySet'}}
    $taskDisk=@(Get-ChildItem -LiteralPath $taskRoot -Recurse -File -Force|ForEach-Object {Assert-NoReparsePath $_.FullName; $_.FullName.Substring($taskRoot.Length+1).Replace('\','/')})
    if($taskDisk.Count -ne $taskExpected.Count -or @($taskDisk|Where-Object {-not $taskExpected.ContainsKey($_)}).Count){throw 'ArchiveChecksumDiskSet'}
    foreach($taskName in $taskDisk){if((Get-Sha256 (Join-Path $taskRoot $taskName)) -cne $taskExpected[$taskName]){throw 'ArchiveChecksumDiskSha'}}
    $taskSeen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskZip=[IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        foreach($taskEntry in $taskZip.Entries){
            $taskName=$taskEntry.FullName
            if(-not $taskSeen.Add($taskName) -or -not $taskExpected.ContainsKey($taskName)){throw 'ArchiveChecksumArchiveSet'}
            $taskStream=$taskEntry.Open()
            try{$taskHash=[Security.Cryptography.SHA256]::Create();try{$taskSha=[Convert]::ToHexString($taskHash.ComputeHash($taskStream)).ToLowerInvariant()}finally{$taskHash.Dispose()}}finally{$taskStream.Dispose()}
            if($taskSha -cne $taskExpected[$taskName]){throw 'ArchiveChecksumArchiveSha'}
        }
        if($taskSeen.Count -ne $taskExpected.Count){throw 'ArchiveChecksumArchiveMissing'}
    } finally {$taskZip.Dispose()}
    [pscustomobject]@{schema='HF1TW.ArchiveChecksumReadback/1';success=$true;checksumEntries=($taskExpected.Count-1);physicalFiles=$taskExpected.Count;includesChecksumItself=$true;archiveSha256=(Get-Sha256 $ArchivePath);derivedEntries=@($taskExpected.Keys|Sort-Object)}
}
