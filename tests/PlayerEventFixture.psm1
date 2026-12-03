# SYNTHETIC TEST ONLY. This module is copied to a private Windows PowerShell module path
# for an isolated player BAT process. Exercise the product XML parser without modifying an
# OS log or registry setting. Never include this module in the player bundle.
function Get-FixtureWindowsEvent {
    [CmdletBinding()]param([string]$FilterXPath,[string]$LogName)
    if($LogName -cne 'Application' -or $FilterXPath -notmatch 'HouseFlipper\.exe'){throw 'Unbounded fixture event query'}
    $root=Join-Path $env:ProgramData 'fixture-events'
    if(-not [IO.Directory]::Exists($root)){return}
    foreach($file in [IO.Directory]::GetFiles($root,'*.xml')){
        $xml=[IO.File]::ReadAllText($file)
        $eventDocument=([xml]$xml).DocumentElement
        $provider=$eventDocument.System.Provider.GetAttribute('Name')
        if(-not $FilterXPath.Contains("Provider[@Name='$provider']")){continue}
        $record=[pscustomobject]@{RecordId=[long]$eventDocument.System.EventRecordID;xmlText=$xml}
        $record|Add-Member ScriptMethod ToXml {return $this.xmlText}
        $record
    }
}
# A host may have a real absolute crash folder configured. Only this item's value is
# replaced in the fixture child; other property reads retain normal cmdlet semantics.
function Get-FixtureRegistryProperty {
    [CmdletBinding()]param([string]$LiteralPath)
    if($LiteralPath -like '*Windows Error Reporting\LocalDumps*'){return [pscustomobject]@{DumpFolder=(Join-Path $env:LOCALAPPDATA 'CrashDumps')}}
    Microsoft.PowerShell.Management\Get-ItemProperty @PSBoundParameters
}
Set-Alias -Name Get-WinEvent -Value Get-FixtureWindowsEvent -Scope Script
Set-Alias -Name Get-ItemProperty -Value Get-FixtureRegistryProperty -Scope Script
Export-ModuleMember -Alias Get-WinEvent,Get-ItemProperty -Function Get-FixtureWindowsEvent,Get-FixtureRegistryProperty
