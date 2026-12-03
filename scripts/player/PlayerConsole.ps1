# Player-only presentation. Safety decisions and file operations stay in the engine.
# Keep the approved ASCII artwork as one source. The console presentation chooses a full,
# stacked or compact rendering according to the observed width.
$script:PBrand=@'
  _    _                                  ______   _   _
 | |  | |                                |  ____| | | (_)
 | |__| |   ___    _   _   ___    ___    | |__    | |  _   _ __    _ __     ___   _ __
 |  __  |  / _ \  | | | | / __|  / _ \   |  __|   | | | | | '_ \  | '_ \   / _ \ | '__|
 | |  | | | (_) | | |_| | \__ \ |  __/   | |      | | | | | |_) | | |_) | |  __/ | |
 |_|  |_|  \___/   \__,_| |___/  \___|   |_|      |_| |_| | .__/  | .__/   \___| |_|
                                                          | |     | |
                                                          |_|     |_|
  _______          _                                 _____   _       _
 |__   __|        (_)                               / ____| | |     (_)
    | |     __ _   _  __      __   __ _   _ __     | |      | |__    _   _ __     ___   ___    ___
    | |    / _` | | | \ \ /\ / /  / _` | | '_ \    | |      | '_ \  | | | '_ \   / _ \ / __|  / _ \
    | |   | (_| | | |  \ V  V /  | (_| | | | | |   | |____  | | | | | | | | | | |  __/ \__ \ |  __/
    |_|    \__,_| |_|   \_/\_/    \__,_| |_| |_|    \_____| |_| |_| |_| |_| |_|  \___| |___/  \___|
'@

# Retain a console or color error in the operation's diagnostic file without failing an otherwise valid installation.
function Save-PlayerConsoleFailure($Context,$Record,[string]$Stage) {
    Write-HfFailure $Record ('Player.Console.'+$Stage) (Join-Path $Context.records 'failure.original.log') -Quiet
}
# Select the logo layout and host color capabilities for this invocation. Preserve discovery failures and use a readable fallback.
function Initialize-PlayerConsole($Context) {
    $Context|Add-Member -NotePropertyMembers @{consoleWidth=0;colorEnabled=([string]::IsNullOrEmpty($env:NO_COLOR));headerShown=$false;displayPaths=@{};logoLayout='Full'}
    try{if(-not [Console]::IsOutputRedirected){$Context.consoleWidth=[Console]::WindowWidth}}
    catch{Save-PlayerConsoleFailure $Context $_ 'WidthFallback'}
    $lines=@($script:PBrand -split '\r?\n')
    if($Context.consoleWidth -gt 0 -and $Context.consoleWidth -lt 100){
        if($Context.consoleWidth -ge 52){
            $Context.logoLayout='StackedLarge'
            foreach($part in @(@{start=0;end=7;offset=0;length=39},@{start=0;end=7;offset=39;length=99},@{start=8;end=13;offset=0;length=49},@{start=8;end=13;offset=49;length=99})){
                for($i=$part.start;$i -le $part.end;$i++){
                    $line=$lines[$i];$slice=''
                    if($line.Length -gt $part.offset){$slice=$line.Substring($part.offset,[Math]::Min($part.length,$line.Length-$part.offset)).TrimEnd()}
                    Show-PlayerText $Context $slice 'Brand' -Literal
                }
            }
        }else{
            $Context.logoLayout='CompactNarrowException'
            Show-PlayerText $Context 'House Flipper' 'Brand'
            Show-PlayerText $Context 'Taiwan Chinese' 'Brand'
        }
    }else{foreach($line in $lines){Show-PlayerText $Context $line 'Brand' -Literal}}
    Show-PlayerText $Context ''
}
# Split player text into bounded console lines without altering the stored source message or any path used by file operations.
function Get-PlayerDisplayLine([string]$Text,[int]$Width) {
    if($Width -le 1){return $Text}
    foreach($line in ($Text -split '\r?\n')){
        $builder=[Text.StringBuilder]::new();$cells=0
        foreach($character in $line.ToCharArray()){
            $code=[int]$character
            $size=if(($code -ge 0x1100 -and $code -le 0x115f) -or ($code -ge 0x2e80 -and $code -le 0xa4cf) -or ($code -ge 0xac00 -and $code -le 0xd7a3) -or ($code -ge 0xf900 -and $code -le 0xfaff) -or ($code -ge 0xfe10 -and $code -le 0xfe6f) -or ($code -ge 0xff01 -and $code -le 0xff60) -or ($code -ge 0xffe0 -and $code -le 0xffe6)){2}else{1}
            if($cells+$size -gt $Width-1 -and $builder.Length -gt 0){$builder.ToString();[void]$builder.Clear();$cells=0}
            [void]$builder.Append($character);$cells+=$size
        }
        $builder.ToString()
    }
}
# Render a player-facing message with the selected semantic color, wrapping and line termination. Preserve output failures and fall back to plain text.
function Show-PlayerText($Context,[AllowEmptyString()][string]$Text='', [string]$Role='Body',[switch]$NoNewline,[switch]$Literal) {
    # Role colors distinguish decisions, progress, outcomes and errors without changing the
    # host's global color or window configuration.
    $colors=@{Brand='Cyan';Prompt='Cyan';Body='Gray';Title='White';Progress='Yellow';Warning='Yellow';Success='Green';Error='Red';Muted='DarkGray'}
    $lines=@(if($Literal){$Text}else{Get-PlayerDisplayLine $Text $Context.consoleWidth})
    for($i=0;$i -lt $lines.Count;$i++){
        $noBreak=$NoNewline -and $i -eq $lines.Count-1
        try{
            if($Context.colorEnabled){Write-Host $lines[$i] -ForegroundColor $colors[$Role] -NoNewline:$noBreak -ErrorAction Stop}
            else{Write-Host $lines[$i] -NoNewline:$noBreak -ErrorAction Stop}
        }catch{
            Save-PlayerConsoleFailure $Context $_ 'ColorOrHostFallback'
            $Context.colorEnabled=$false
            try{if($noBreak){[Console]::Out.Write($lines[$i])}else{[Console]::Out.WriteLine($lines[$i])}}
            catch{Save-PlayerConsoleFailure $Context $_ 'PlainOutputUnavailable'}
        }
    }
}
# Resolve case-preserving display segments. A failed display lookup never changes the path used for the transaction.
function Get-PlayerDisplayPath($Context,[string]$Path) {
    if(-not $Path){return $Path}
    if($Context.displayPaths.ContainsKey($Path)){return $Context.displayPaths[$Path]}
    try{
        $full=[IO.Path]::GetFullPath($Path);$root=[IO.Path]::GetPathRoot($full)
        $cursor=(Get-Item -LiteralPath $root -Force -ErrorAction Stop).FullName
        foreach($segment in $full.Substring($root.Length).Split('\')){
            if(-not $segment){continue}
            if(([HF1TW.Player.NativeFile]::Attributes($cursor) -band 1024) -ne 0){throw 'DisplayPathReparseFallback'}
            $items=@(Get-ChildItem -LiteralPath $cursor -Force -ErrorAction Stop|Where-Object {$_.Name -ieq $segment})
            if($items.Count -ne 1){throw ('DisplayPathNameUnavailable:'+ $segment)}
            $cursor=Join-Path $cursor $items[0].Name
        }
        $Context.displayPaths[$Path]=$cursor;return $cursor
    }catch{
        Save-PlayerConsoleFailure $Context $_ 'PathCaseFallback'
        $Context.displayPaths[$Path]=$Path;return $Path
    }
}
# Display the action, known version and selected installation once per operation.
function Write-PlayerHeader($Context) {
    if($Context.headerShown){return};$Context.headerShown=$true
    $kind=if($null -ne $Context.decision){$Context.decision.kind}else{$Context.action}
    Show-PlayerText $Context ($Context.messages.title+' - '+$Context.messages.titles[$kind]) 'Title'
    $version=if($null -ne $Context.release){$Context.release.version}else{$Context.messages.unknownVersion}
    Show-PlayerText $Context ($Context.messages.version -f $version)
    Show-PlayerText $Context ''
    if($null -ne $Context.game){Show-PlayerText $Context ($Context.messages.located+(Get-PlayerDisplayPath $Context $Context.game.root));Show-PlayerText $Context ''}
}
# Accept only explicit Y or N for a player action. Invalid input retries the same question; end-of-input cancels.
function Read-PlayerConfirmation($Context,[string]$Prompt,[string]$Explicit='') {
    if($Explicit -ceq 'Y'){return $true}
    if($Explicit -ceq 'N' -or $Context.noInput){return $false}
    while($true){
        Show-PlayerText $Context $Prompt 'Prompt' -NoNewline
        $answer=[Console]::ReadLine()
        if($null -eq $answer){Show-PlayerText $Context '';return $false}
        if($answer -imatch '^[YN]$'){return $answer -ieq 'Y'}
        Show-PlayerText $Context $Context.messages.invalidInput 'Error'
    }
}
# Display the localized result and the manual next step for the completed maintenance action.
function Write-PlayerInstallResult($Context) {
    Show-PlayerText $Context ''
    if($Context.reusedModule){Show-PlayerText $Context $Context.messages.sameVersion 'Success'}
    else{
        $kind=$Context.decision.kind
        Show-PlayerText $Context $Context.messages.completed[$kind] 'Success'
        if($kind -ceq 'Update'){Show-PlayerText $Context ($Context.messages.updatedVersion -f $Context.decision.installedVersion,$Context.release.version)}
        elseif($kind -ceq 'Downgrade'){Show-PlayerText $Context ($Context.messages.downgradedVersion -f $Context.decision.installedVersion,$Context.release.version)}
        elseif($kind -cne 'Install'){Show-PlayerText $Context ($Context.messages.appliedVersion -f $Context.release.version)}
        if($kind -ceq 'Install'){Show-PlayerText $Context '';Show-PlayerText $Context $Context.messages.startGame}
        else{Show-PlayerText $Context $Context.messages.settingsPreserved}
    }
}
