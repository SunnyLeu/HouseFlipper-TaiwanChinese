# Closed-world PowerShell execution-chain analysis. Parsing never executes input.
# Unknown commands, dynamic dispatch and native delegation fail closed. The
# operator entry has no need to launch any external executable.
# Parse one PowerShell file without running its contents. Fail with the file and original
# syntax-error location so a malformed entry cannot obtain a call graph.
function Get-AcceptanceAst {
    param([string]$Path)
    $tokens=$null;$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile($Path,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw ('AcceptanceParseError: '+$Path+': '+(($errors|ForEach-Object {$_.Message+' at '+$_.Extent.StartLineNumber}) -join '; '))}
    return $ast
}

# Trace reachable scripts, functions, cmdlets and member calls from the delivered entry. Return
# the exact files, edges and unresolved or interactive operations for independent review.
function Test-AcceptanceExecutionChain {
    param([string]$EntryPath,[string]$PackageRoot,[string]$ReviewedIdentitySource)
    if($PackageRoot){$PackageRoot=[IO.Path]::GetFullPath($PackageRoot)}
    # Hash the UTF-8 source literal so the graph can identify a large embedded input without
    # duplicating all of its bytes in each call record.
    function AstSha([string]$Text){[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.UTF8Encoding]::new($false).GetBytes($Text))).ToLowerInvariant()}
    # Describe a source node for evidence. Large embedded archive literals are identified by
    # exact length and digest; their full bytes remain in the bound entry.
    function Describe($Node){
        if($Node -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $Node.Member.Value -ceq 'FromBase64String' -and $Node.Arguments.Count -eq 1 -and $Node.Arguments[0] -is [Management.Automation.Language.StringConstantExpressionAst] -and $Node.Arguments[0].Value.Length -gt 2048){return ('FromBase64String(data; characters='+$Node.Arguments[0].Value.Length+'; literalTextSha256='+(AstSha $Node.Arguments[0].Value)+'; full bytes retained in bound source)')}
        return $Node.Extent.Text
    }
    $files=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $functions=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $pending=[Collections.Generic.Queue[object]]::new()
    $visited=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $edges=[Collections.Generic.List[object]]::new();$errors=[Collections.Generic.List[object]]::new();$calls=[Collections.Generic.List[object]]::new()
    # Limit the graph to reviewed cmdlet semantics. Native delegation, arbitrary member
    # execution and unresolved calls are not trusted merely because they occur in a test script.
    $cmdlets=@('Set-StrictMode','Get-Variable','Get-Command','Get-Content','Get-Item','Get-ItemProperty','Get-ChildItem','Get-Location','Test-Path','Join-Path','Split-Path','Get-FileHash','ConvertFrom-Json','ConvertTo-Json','Where-Object','ForEach-Object','Sort-Object','Select-Object','Measure-Object','Write-Host','Write-Information','Write-Output','Write-Error','Out-Null','Out-Host','New-Item','Set-Content','Add-Content','Copy-Item','Remove-Item','Add-Member','Get-Process','Get-CimInstance','Start-Sleep','Format-List','Out-String')
    $instance=@('Add','AddRange','Clear','Contains','ContainsKey','ContainsValue','CopyTo','Dispose','Close','Equals','GetAwaiter','GetResult','Flush','GetEnumerator','GetFileName','GetFullPath','GetGuid','GetHashCode','GetMetadataReader','GetModuleDefinition','GetType','GetString','GetBytes','GetByteCount','GetRawText','GetInt64','GetEntry','GetStringComparer','IndexOf','Insert','IsMatch','IsNullOrWhiteSpace','LastIndexOf','Open','Parse','Read','ReadByte','ReadLine','ReadToEnd','Remove','RemoveAt','Replace','SetEquals','SetLength','Split','StartsWith','EndsWith','Substring','ToArray','ToLowerInvariant','ToString','ToUniversalTime','Trim','TrimEnd','TrimStart','TryGetValue','Write','WriteLine','WaitOne','EnumerateObject','EnumerateArray','ComputeHash','AddSeconds','AppendLine','Enqueue','Dequeue','MoveNext','Push','Pop','GetManifestResource','GetSectionData','GetReader','ReadInt32','ReadBytes')
    # Attach a violation to the exact source file, line, column and target, preserving separate
    # causes as the graph expands.
    function ErrorAt($Ast,[string]$Reason,[string]$Target){$errors.Add([pscustomobject]@{entry=$EntryPath;source=$Ast.Extent.File;line=$Ast.Extent.StartLineNumber;column=$Ast.Extent.StartColumnNumber;target=$Target;reason=$Reason})}
    # Collect command, member and variable references in the current lexical unit. A nested
    # function is visited only when a caller reaches it.
    function LocalNodes($Ast){@($Ast.FindAll({param($n) $n -is [Management.Automation.Language.CommandAst] -or $n -is [Management.Automation.Language.MemberExpressionAst] -or $n -is [Management.Automation.Language.VariableExpressionAst]},$true)|Where-Object{
        $parent=$_.Parent;$nested=$false
        while($null -ne $parent -and $parent -ne $Ast){if($parent -is [Management.Automation.Language.FunctionDefinitionAst]){$nested=$true;break};$parent=$parent.Parent}
        -not $nested
    })}
    # Return the parameters of a script or function body to the noninteractive binding check; a
    # missing param block has no required parameters.
    function ScriptParameters($Ast){if($null -ne $Ast.ParamBlock){return @($Ast.ParamBlock.Parameters)};return @()}
    # Inspect literal file arguments for Windows console-device names that could turn a nominal
    # file read into an input wait.
    function CheckConsoleDevice($Ast){
        foreach($literal in $Ast.FindAll({param($n) $n -is [Management.Automation.Language.StringConstantExpressionAst]},$true)){
            if($literal.Value -imatch '(^|[\\/])CON(IN\$|OUT\$)?(\.[^\\/]*)?$'){ErrorAt $literal 'ConsoleDeviceInput' $literal.Value}
        }
    }
    # Extract mandatory PowerShell parameters from attributes without invoking the binder,
    # treating omitted Mandatory values according to their switch meaning.
    function RequiredParameters($Parameters){
        foreach($parameter in $Parameters){
            foreach($attribute in $parameter.Attributes|Where-Object {$_.TypeName.FullName -iin @('Parameter','System.Management.Automation.ParameterAttribute')}){
                foreach($argument in $attribute.NamedArguments|Where-Object ArgumentName -ieq 'Mandatory'){
                    if($argument.ExpressionOmitted -or $argument.Argument.Extent.Text -cne '$false'){$parameter;break}
                }
            }
        }
    }
    # Match positional and named arguments to required script parameters. An unresolved splat
    # cannot prove the called script will avoid a console prompt.
    function CheckScriptArguments($Command,[object[]]$Parameters){
        $required=@(RequiredParameters $Parameters)
        if(-not $required.Count){return}
        # A mandatory parameter can prompt even with a default. Unknown splats
        # cannot prove that the binder will avoid asking the operator.
        $arguments=@($Command.CommandElements|Select-Object -Skip 1)
        if(@($arguments|Where-Object {$_ -is [Management.Automation.Language.VariableExpressionAst] -and $_.Splatted}).Count){ErrorAt $Command 'UnresolvedMandatorySplat' $Command.Extent.Text;return}
        $named=@($arguments|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst]}|ForEach-Object {$_.ParameterName})
        $positional=0
        for($i=0;$i -lt $arguments.Count;$i++){
            if($arguments[$i] -is [Management.Automation.Language.CommandParameterAst]){if($null -eq $arguments[$i].Argument){++$i}}
            else{++$positional}
        }
        foreach($parameter in $required){
            $index=0;while($index -lt $Parameters.Count -and $Parameters[$index] -ne $parameter){++$index}
            if($parameter.Name.VariablePath.UserPath -notin $named -and $positional -le $index){ErrorAt $Command 'MissingMandatoryArgumentMayPrompt' $parameter.Name.VariablePath.UserPath}
        }
    }
    # Determine whether a real cmdlet parameter set is satisfied by this command and its
    # pipeline input. Record where missing mandatory parameters could prompt.
    function CheckCmdletArguments($Command,[string]$Name){
        $binding=[Management.Automation.Language.StaticParameterBinder]::BindCommand($Command)
        $metadata=Get-Command -Name $Name -CommandType Cmdlet -ErrorAction Stop
        $pipeline=$Command.Parent
        $hasInput=$pipeline -is [Management.Automation.Language.PipelineAst] -and $pipeline.PipelineElements[0] -ne $Command
        $satisfied=$false
        foreach($set in $metadata.ParameterSets){
            $missing=@($set.Parameters|Where-Object {$_.IsMandatory -and -not $binding.BoundParameters.ContainsKey($_.Name) -and -not ($hasInput -and ($_.ValueFromPipeline -or $_.ValueFromPipelineByPropertyName))})
            if(-not $missing.Count){$satisfied=$true;break}
        }
        if(-not $satisfied){ErrorAt $Command 'MissingCmdletArgumentMayPrompt' $Command.Extent.Text}
    }
    # Accept only an actual BCL StringReader constructed from already materialized text.
    # The diagnostic parser explicitly casts its string parameter; a command, arbitrary
    # object conversion or nested input expression does not establish this origin.
    function MemoryConstructor($Node,$Scope){
        if($Node -isnot [Management.Automation.Language.InvokeMemberExpressionAst] -or -not $Node.Static -or
            $Node.Expression -isnot [Management.Automation.Language.TypeExpressionAst] -or $Node.Expression.TypeName.FullName -inotmatch '^(System\.)?IO\.StringReader$' -or
            $Node.Member -isnot [Management.Automation.Language.StringConstantExpressionAst] -or $Node.Member.Value -ine 'new' -or
            $null -eq $Node.Arguments -or $Node.Arguments.Count -ne 1){return $false}
        $arg=$Node.Arguments[0]
        if($arg -is [Management.Automation.Language.StringConstantExpressionAst]){return $true}
        if($arg -isnot [Management.Automation.Language.ConvertExpressionAst] -or $arg.Type.TypeName.FullName -inotmatch '^(System\.)?String$' -or
            $arg.Child -isnot [Management.Automation.Language.VariableExpressionAst] -or -not $arg.Child.VariablePath.IsUnqualified){return $false}
        if($null -eq $Scope.ParamBlock){return $false}
        return @($Scope.ParamBlock.Parameters|Where-Object {$_.StaticType -eq [string] -and $_.Name.VariablePath.UserPath -ieq $arg.Child.VariablePath.UserPath}).Count -eq 1
    }
    # Prove the receiver in the current lexical unit. An unconditional local assignment
    # must precede the read. Check for reassignment, escaping references and intervening
    # commands through the containing statement (including the next loop iteration).
    function ProvenReader($Node,$Scope){
        $receiver=$Node.Expression
        if($receiver -isnot [Management.Automation.Language.VariableExpressionAst] -or -not $receiver.VariablePath.IsUnqualified){return $false}
        $name=$receiver.VariablePath.UserPath
        if($name -in @('_','PSItem','input','args','Matches','this','foreach','switch')){return $false}
        $statement=$Node
        while($null -ne $statement -and -not [object]::ReferenceEquals($statement.Parent,$Scope.EndBlock)){
            if($statement -is [Management.Automation.Language.ScriptBlockAst]){return $false}
            $statement=$statement.Parent
        }
        if($null -eq $statement){return $false}
        $uses=$Scope.FindAll({param($v) $v -is [Management.Automation.Language.VariableExpressionAst] -and
            ($v.VariablePath.UserPath -replace '^(local|private|script|global):','') -ieq $name},$true)
        $origin=$null
        $memory=$false
        foreach($use in $uses){
            # A separate function does not define the caller's receiver. Calling it
            # between acquisition and use is independently examined below.
            $ancestor=$use.Parent
            while($ancestor -ne $Scope -and $ancestor -isnot [Management.Automation.Language.FunctionDefinitionAst]){$ancestor=$ancestor.Parent}
            if($ancestor -ne $Scope -or $use.Extent.StartOffset -gt $statement.Extent.EndOffset){continue}
            $parent=$use.Parent
            if(-not $use.VariablePath.IsUnqualified){return $false}
            if($parent -is [Management.Automation.Language.AssignmentStatementAst] -and [object]::ReferenceEquals($parent.Left,$use)){
                if($null -ne $origin -or $parent.Operator -ne 'Equals' -or -not [object]::ReferenceEquals($parent.Parent,$Scope.EndBlock)){return $false}
                $rhs=$parent.Right
                if($rhs -isnot [Management.Automation.Language.CommandExpressionAst] -or $rhs.Redirections.Count -ne 0){return $false}
                $open=$rhs.Expression
                $memory=MemoryConstructor $open $Scope
                if(-not $memory -and ($open -isnot [Management.Automation.Language.InvokeMemberExpressionAst] -or -not $open.Static -or
                    $open.Expression -isnot [Management.Automation.Language.TypeExpressionAst] -or $open.Expression.TypeName.FullName -inotmatch '^(System\.)?IO\.File$' -or
                    $open.Member -isnot [Management.Automation.Language.StringConstantExpressionAst] -or $open.Member.Value -notin @('OpenRead','OpenText') -or
                    $null -eq $open.Arguments -or $open.Arguments.Count -ne 1)){return $false}
                $origin=$parent
            }elseif($parent -isnot [Management.Automation.Language.InvokeMemberExpressionAst] -or -not [object]::ReferenceEquals($parent.Expression,$use) -or
                $parent.Member -isnot [Management.Automation.Language.StringConstantExpressionAst] -or $parent.Member.Value -notin @('Read','ReadByte','ReadLine','ReadToEnd','Close','Dispose') -or
                ($memory -and ($parent.Member.Value -notin @('ReadLine','Dispose') -or ($null -ne $parent.Arguments -and $parent.Arguments.Count -ne 0)))){
                return $false
            }
        }
        if($null -eq $origin -or $origin.Extent.EndOffset -gt $Node.Extent.StartOffset){return $false}
        # Calls in the interval, including a loop body on a later iteration, may write
        # caller variables via common parameters or dot sourcing without a variable AST.
        $indirect=$Scope.Find({param($n) $n -is [Management.Automation.Language.CommandAst] -and
            $n.Extent.StartOffset -ge $origin.Extent.EndOffset -and $n.Extent.EndOffset -le $statement.Extent.EndOffset},$true)
        return $null -eq $indirect
    }
    # Resolve supported literal or single-assignment script calls to the source directory or
    # bound package. Leave unfamiliar dispatch unresolved for review.
    function ResolveScript($Command,[string]$File){
        $target=$Command.CommandElements[0]
        if($target -is [Management.Automation.Language.VariableExpressionAst]){
            $name=$target.VariablePath.UserPath
            $assignments=@($files[$File].ast.FindAll({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq $name},$true))
            if($assignments.Count -ne 1){return $null};$target=$assignments[0].Right
        }
        while($true){
            if($target -is [Management.Automation.Language.PipelineAst] -and $target.PipelineElements.Count -eq 1){$target=$target.PipelineElements[0];continue}
            if($target -is [Management.Automation.Language.CommandExpressionAst]){$target=$target.Expression;continue}
            if($target -is [Management.Automation.Language.ParenExpressionAst]){$target=$target.Pipeline;continue}
            break
        }
        if($target -is [Management.Automation.Language.StringConstantExpressionAst]){
            if(-not $target.Value.EndsWith('.ps1',[StringComparison]::OrdinalIgnoreCase)){return $null}
            if([IO.Path]::IsPathRooted($target.Value)){return $target.Value}
            return Join-Path ([IO.Path]::GetDirectoryName($File)) $target.Value
        }
        if($target -isnot [Management.Automation.Language.CommandAst] -or $target.GetCommandName() -ine 'Join-Path' -or $target.CommandElements.Count -ne 3){return $null}
        $base=$target.CommandElements[1];$leaf=$target.CommandElements[2]
        if($base -isnot [Management.Automation.Language.VariableExpressionAst] -or $leaf -isnot [Management.Automation.Language.StringConstantExpressionAst] -or -not $leaf.Value.EndsWith('.ps1',[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::IsPathRooted($leaf.Value)){return $null}
        if($base.VariablePath.UserPath -ceq 'PSScriptRoot'){return Join-Path ([IO.Path]::GetDirectoryName($File)) $leaf.Value}
        if($base.VariablePath.UserPath -ceq 'root' -and $PackageRoot -and $leaf.Value.StartsWith('package/',[StringComparison]::Ordinal)){return Join-Path $PackageRoot $leaf.Value.Substring(8)}
        return $null
    }
    # Register each parsed file and its declared functions, recursively resolving dot-sourced
    # dependencies. Retain exact identities and reject ambiguous definitions or unsafe
    # execution-context changes.
    function RegisterFile([string]$Path,[bool]$Imported=$false){
        $Path=[IO.Path]::GetFullPath($Path)
        if($files.ContainsKey($Path)){$pending.Enqueue([pscustomobject]@{ast=$files[$Path].ast;key=$Path+'::<root>:'+ $Imported;imported=$Imported});return}
        if(-not [IO.File]::Exists($Path)){throw ('AcceptanceDependencyMissing:'+ $Path)}
        $ast=Get-AcceptanceAst $Path
        if(-not $Imported -and [IO.Path]::GetFullPath($EntryPath) -ieq $Path){foreach($parameter in RequiredParameters @(ScriptParameters $ast)){ErrorAt $parameter 'MandatoryEntryParameterMayPrompt' $parameter.Extent.Text}}
        $files.Add($Path,[pscustomobject]@{path=$Path;sha256=(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant();ast=$ast})
        if($ast.ScriptRequirements -and ($ast.ScriptRequirements.RequiredModules.Count -or $ast.ScriptRequirements.RequiredAssemblies.Count)){ErrorAt $ast 'UnresolvedRequiredModule' $Path}
        foreach($node in $ast.FindAll({param($n) $n -is [Management.Automation.Language.UsingStatementAst] -or $n -is [Management.Automation.Language.TypeDefinitionAst] -or $n -is [Management.Automation.Language.DynamicKeywordStatementAst] -or ($n -is [Management.Automation.Language.ConvertExpressionAst] -and $n.Type.TypeName.FullName -imatch '(^|\.)(ScriptBlock(\[\])?|Action.*|Func.*|Comparison.*)$')},$true)){ErrorAt $node 'UnresolvedCodeOrTypeCreation' $node.Extent.Text}
        $protectedNames=@('MyInvocation','PSScriptRoot','PSCommandPath','PSHOME','ExecutionContext','PSDefaultParameterValues','env:PATH','env:PATHEXT','env:ComSpec','env:PSModulePath')
        foreach($parameter in $ast.FindAll({param($n) $n -is [Management.Automation.Language.ParameterAst]},$true)){if($parameter.Name.VariablePath.UserPath -iin $protectedNames){ErrorAt $parameter 'ExecutionContextParameterOverride' $parameter.Extent.Text}}
        foreach($assignment in $ast.FindAll({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst]},$true)){
            if($assignment.Left -is [Management.Automation.Language.VariableExpressionAst] -and $assignment.Left.VariablePath.UserPath -iin $protectedNames){ErrorAt $assignment 'ExecutionContextWrite' $assignment.Extent.Text}
            foreach($member in $assignment.Left.FindAll({param($n) $n -is [Management.Automation.Language.MemberExpressionAst] -and $n.Member -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -iin @('Value','ScriptBlock','Definition','SessionState')},$true)){ErrorAt $member 'IndirectExecutionStateWrite' $assignment.Extent.Text}
        }
        foreach($function in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)){
            if($functions.ContainsKey($function.Name) -and $functions[$function.Name].Extent.File -ine $Path){ErrorAt $function 'AmbiguousFunctionDefinition' $function.Name}
            else{$functions[$function.Name]=$function}
        }
        foreach($command in LocalNodes $ast|Where-Object {$_ -is [Management.Automation.Language.CommandAst] -and $_.InvocationOperator -eq 'Dot'}){
            $resolved=ResolveScript $command $Path
            if($null -eq $resolved){ErrorAt $command 'UnresolvedDotSource' $command.Extent.Text;continue}
            $edges.Add([pscustomobject]@{source=$Path;line=$command.Extent.StartLineNumber;kind='DotSource';target=[IO.Path]::GetFullPath($resolved)})
            RegisterFile $resolved $true
        }
        $pending.Enqueue([pscustomobject]@{ast=$ast;key=$Path+'::<root>:'+ $Imported;imported=$Imported})
    }
    # Start from the actual delivered entry. Traverse called script bodies and functions once,
    # recording edges to their source files and concrete call sites.
    RegisterFile $EntryPath
    while($pending.Count){
        $unit=$pending.Dequeue();if(-not $visited.Add($unit.key)){continue}
        foreach($node in LocalNodes $unit.ast){
            $file=$node.Extent.File
            if($unit.imported){
                $parent=$node.Parent;$skip=$false
                while($null -ne $parent -and $parent -ne $unit.ast){
                    if($parent -is [Management.Automation.Language.IfStatementAst] -and $parent.Clauses.Count -eq 1 -and $null -eq $parent.ElseClause -and $parent.Clauses[0].Item1.Extent.Text -ceq '$MyInvocation.InvocationName -ne ''.'''){$skip=$true;break}
                    $parent=$parent.Parent
                }
                if($skip){continue}
            }
            if($node -is [Management.Automation.Language.VariableExpressionAst]){
                if($node.VariablePath.UserPath -iin @('Host','global:Host','ExecutionContext')){ErrorAt $node 'InteractiveHostAccess' $node.Extent.Text}
                continue
            }
            if($node -is [Management.Automation.Language.MemberExpressionAst] -and $node -isnot [Management.Automation.Language.InvokeMemberExpressionAst]){
                if($node.Expression -is [Management.Automation.Language.TypeExpressionAst] -and $node.Expression.TypeName.FullName -imatch '^(System\.)?Console$' -and ($node.Member -isnot [Management.Automation.Language.StringConstantExpressionAst] -or $node.Member.Value -notin @('Out','Error'))){ErrorAt $node 'ConsoleInputAccess' $node.Extent.Text}
                continue
            }
            if($node -is [Management.Automation.Language.CommandAst]){
                if($node.InvocationOperator -eq 'Dot'){$resolved=ResolveScript $node $file;if($resolved){RegisterFile $resolved $true;CheckScriptArguments $node @(ScriptParameters $files[[IO.Path]::GetFullPath($resolved)].ast)}else{ErrorAt $node 'UnresolvedDotSource' $node.Extent.Text};continue}
                $name=$node.GetCommandName()
                if($name -iin @('Read-Host','Get-Credential','pause','choice','choice.exe','more','more.com','Out-GridView')){ErrorAt $node 'InteractiveConsoleCommand' $node.Extent.Text;continue}
                foreach($parameter in $node.CommandElements|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -ieq 'Confirm'}){if($null -eq $parameter.Argument -or $parameter.Argument.Extent.Text -cne '$false'){ErrorAt $parameter 'InteractiveConfirmation' $node.Extent.Text}}
                if($null -eq $name -or $name.EndsWith('.ps1',[StringComparison]::OrdinalIgnoreCase)){
                    $resolved=ResolveScript $node $file
                    if($resolved){$edges.Add([pscustomobject]@{source=$file;line=$node.Extent.StartLineNumber;kind='Script';target=[IO.Path]::GetFullPath($resolved)});RegisterFile $resolved;CheckScriptArguments $node @(ScriptParameters $files[[IO.Path]::GetFullPath($resolved)].ast)}
                    else{ErrorAt $node 'UnresolvedCommandTarget' $node.Extent.Text}
                }elseif($functions.ContainsKey($name)){
                    $function=$functions[$name];$pending.Enqueue([pscustomobject]@{ast=$function.Body;key=$function.Extent.File+'::'+$name;imported=$false})
                    $parameters=if($function.Body.ParamBlock){$function.Body.ParamBlock.Parameters}else{$function.Parameters}
                    CheckScriptArguments $node $parameters
                    $edges.Add([pscustomobject]@{source=$file;line=$node.Extent.StartLineNumber;kind='Function';target=$name})
                }elseif($name -iin $cmdlets){
                    CheckCmdletArguments $node $name
                    if($name -ieq 'Get-Content'){CheckConsoleDevice $node}
                    if($name -ieq 'Get-Variable' -and $node.Extent.Text -notmatch '^Get-Variable -Name (DependencyRoot|FontControlErrors|taskRecord)( -Scope Script)? -ErrorAction Ignore$'){ErrorAt $node 'UnresolvedVariableAccess' $node.Extent.Text}
                    if($name -ieq 'Get-CimInstance' -and $node.Extent.Text -notmatch '-ClassName Win32_Process'){ErrorAt $node 'UnreviewedCimQuery' $node.Extent.Text}
                    if($name -ieq 'ForEach-Object' -and ($node.CommandElements.Count -ne 2 -or $node.CommandElements[1] -isnot [Management.Automation.Language.ScriptBlockExpressionAst])){ErrorAt $node 'UnresolvedPipelineMethodOrScript' $node.Extent.Text}
                    if($name -ieq 'Add-Member' -and (@($node.CommandElements|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -notin @('NotePropertyName','NotePropertyValue','InputObject','Force','PassThru')}).Count -or @($node.CommandElements|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -ieq 'NotePropertyName'}).Count -ne 1 -or @($node.CommandElements|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -ieq 'NotePropertyValue'}).Count -ne 1)){ErrorAt $node 'ExecutableMemberCreation' $node.Extent.Text}
                    if($name -ieq 'New-Item' -and ($node.Extent.Text -notmatch '-ItemType Directory' -or @($node.CommandElements|Where-Object {$_ -is [Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -ieq 'Value'}).Count)){ErrorAt $node 'UnresolvedProviderWrite' $node.Extent.Text}
                    $calls.Add([pscustomobject]@{source=$file;line=$node.Extent.StartLineNumber;target=$name;kind='Cmdlet'})
                }elseif($name -ieq 'Add-Type'){
                    $text=$node.Extent.Text
                    if($text -ceq "Add-Type -Path (Join-Path `$PSScriptRoot 'Deployment.Identity.cs')" -and [IO.Path]::GetFileName($file) -ceq 'Deployment.ps1'){
                        $helper=Join-Path ([IO.Path]::GetDirectoryName($file)) 'Deployment.Identity.cs'
                        $hash=if([IO.File]::Exists($helper)){(Get-FileHash -LiteralPath $helper -Algorithm SHA256).Hash.ToLowerInvariant()}else{''}
                        if((-not $ReviewedIdentitySource) -or $hash -cne (Get-FileHash -LiteralPath $ReviewedIdentitySource -Algorithm SHA256).Hash.ToLowerInvariant()){ErrorAt $node 'DeploymentIdentityHelperDrift' $helper}
                        else{$files[$helper]=[pscustomobject]@{path=$helper;sha256=$hash};$edges.Add([pscustomobject]@{source=$file;line=$node.Extent.StartLineNumber;kind='ReviewedFileIdentityAndOwnedRemoval';target=$helper})}
                    }elseif($text -notmatch '^Add-Type\s+-AssemblyName\s+(System.IO.Compression.FileSystem|System.Reflection.Metadata)$'){ErrorAt $node 'DynamicCodeOrUnreviewedAssembly' $text}
                }else{ErrorAt $node 'UnapprovedCommandOrDelegation' $node.Extent.Text}
            }else{
                if($node.Member -isnot [Management.Automation.Language.StringConstantExpressionAst]){ErrorAt $node 'DynamicMemberDispatch' $node.Extent.Text;continue}
                $member=$node.Member.Value
                if($node.Static){
                    if($node.Expression -isnot [Management.Automation.Language.TypeExpressionAst]){ErrorAt $node 'DynamicStaticType' $node.Extent.Text;continue}
                    $type=$node.Expression.TypeName.FullName -replace '^System\.',''
                    if($type -imatch '^IO\.(File|FileStream|StreamReader)$'){CheckConsoleDevice $node}
                    $safe=$type -match '^(IO\.(Path|File|Directory|FileStream|MemoryStream|StreamReader|Compression\.(ZipArchive|ZipFile|ZipFileExtensions))|Text\.(UTF8Encoding|Encoding|StringBuilder)|Object|Bool|Long|Convert|BitConverter|Math|DateTime|Guid|String|Regex|Collections\.Generic\.(List|HashSet|Dictionary|SortedDictionary|Queue|Stack)\[.*\]|Security\.Cryptography\.SHA256|Text\.Json\.JsonDocument|Reflection\.(PortableExecutable\.PEReader|Metadata\.PEReaderExtensions)|Console)$'
                    if($type -eq 'Console'){$safe=$member -iin @('Write','WriteLine')}
                    if($type -eq 'Diagnostics.Process'){$safe=$member -in @('GetCurrentProcess','GetProcessById')}
                    if($type -eq 'Diagnostics.Stopwatch'){$safe=$member -eq 'StartNew'}
                    if($type -ieq 'IO.StringReader'){$safe=MemoryConstructor $node $unit.ast}
                    if($type -ieq 'DateTimeOffset'){
                        $safe=$member -ieq 'TryParse' -and $null -ne $node.Arguments -and $node.Arguments.Count -eq 2 -and
                            $node.Arguments[0] -is [Management.Automation.Language.VariableExpressionAst] -and
                            $node.Arguments[1] -is [Management.Automation.Language.ConvertExpressionAst] -and
                            $node.Arguments[1].Type.TypeName.FullName -ieq 'ref' -and $node.Arguments[1].Child -is [Management.Automation.Language.VariableExpressionAst]
                    }
                    if($type -eq 'Environment'){$safe=$member -ceq 'GetFolderPath' -and $node.Arguments.Count -eq 1 -and $node.Arguments[0].Extent.Text -ceq '[Environment+SpecialFolder]::LocalApplicationData' -and [IO.Path]::GetFileName($file) -ceq 'Translation.PlayerPreferences.ps1'}
                    if($type -ceq 'HF1TW.DeploymentIdentity'){
                        $safe=[IO.Path]::GetFileName($file) -ceq 'Deployment.ps1' -and ($member -ceq 'Read' -or
                            ($unit.key.EndsWith('::Invoke-VerifiedDestinationRemoval',[StringComparison]::OrdinalIgnoreCase) -and $node.Extent.Text -ceq '[HF1TW.DeploymentIdentity]::DeleteVerified($Path,$Identity,$Sha256)'))
                        # The session snapshot also identifies its already-open log stream.
                        # Only this read-only call is approved in the diagnostic collector.
                        if([IO.Path]::GetFileName($file) -ceq 'Diagnostics.ps1' -and
                            $unit.key.EndsWith('::Read-HfLogSnapshot',[StringComparison]::OrdinalIgnoreCase)){
                            $safe=$node.Extent.Text -ceq '[HF1TW.DeploymentIdentity]::Read($stream)'
                        }
                    }
                    if($type -ceq 'Reflection.AssemblyName'){$safe=$member -ceq 'GetAssemblyName'}
                    if($type -eq 'Threading.Semaphore'){$safe=$member -eq 'new'}
                    if($type -eq 'Text.Json.JsonDocumentOptions'){$safe=$member -eq 'new'}
                    if($type -in @('InvalidOperationException','TimeoutException','OperationCanceledException','Text.EncoderExceptionFallback','Text.DecoderExceptionFallback')){$safe=$member -eq 'new'}
                    if($type -eq 'uint64'){$safe=$member -ceq 'TryParse'}
                    if($type -eq 'Array'){$safe=$member -eq 'Sort'}
                    if($type -eq 'Management.Automation.Language.Parser'){$safe=$member -in @('ParseFile','ParseInput')}
                    if($type -eq 'Management.Automation.Language.StaticParameterBinder'){$safe=$member -eq 'BindCommand'}
                    if($type -eq 'Management.Automation.PSSerializer'){$safe=$member -eq 'Serialize'}
                    if(-not $safe){ErrorAt $node 'UnreviewedStaticMethodOrConstructor' $node.Extent.Text}
                }elseif($member -iin @('Read','ReadByte','ReadLine','ReadToEnd')){if(-not (ProvenReader $node $unit.ast)){ErrorAt $node 'UnresolvedInputReader' $node.Extent.Text}}
                elseif($member -ceq 'get_StartTime'){
                    # Only the strongly typed Process branch uses the CLR getter
                    # directly to preserve a native property failure on this sample.
                    if([IO.Path]::GetFileName($file) -cne 'GameProcess.ps1' -or
                        -not $unit.key.EndsWith('::Get-FontProcessObservation',[StringComparison]::OrdinalIgnoreCase) -or
                        $node.Extent.Text -cne '$Process.get_StartTime()'){ErrorAt $node 'UnreviewedProcessGetter' $node.Extent.Text}
                }
                elseif($member -notin $instance -and $member -notin @('FindAll','GetCommandName')){ErrorAt $node 'UnreviewedInstanceMethod' $node.Extent.Text}
                $calls.Add([pscustomobject]@{source=$file;line=$node.Extent.StartLineNumber;target=(Describe $node);kind='Member'})
            }
        }
    }
    return [pscustomobject]@{schema='HF1TW.AcceptanceStaticChain/1';status=if($errors.Count){'BLOCKED'}else{'PASS'};entry=[IO.Path]::GetFullPath($EntryPath);entrySha256=(Get-FileHash -LiteralPath $EntryPath -Algorithm SHA256).Hash.ToLowerInvariant();files=@($files.Values|Select-Object path,sha256);units=@($visited);edges=@($edges.ToArray());calls=@($calls.ToArray());violations=@($errors.ToArray());boundary='Closed reachable PowerShell graph; unknown dispatch refused; external programs disallowed; not OS isolation'}
}

