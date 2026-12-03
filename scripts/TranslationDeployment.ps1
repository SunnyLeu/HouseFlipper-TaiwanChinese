# Read a local UTF-8 JSON object without a BOM. Verify depth, object property uniqueness and
# number syntax before returning its PowerShell representation.
function Read-HfStrictJson {
    param([string]$Path,[int]$MaxDepth=12,[switch]$ReportNumbers)
    Assert-NoReparsePath $Path
    $bytes=[IO.File]::ReadAllBytes($Path)
    if($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191){throw 'TranslationUtf8Bom'}
    $text=[Text.UTF8Encoding]::new($false,$true).GetString($bytes)
    $options=[System.Text.Json.JsonDocumentOptions]::new();$options.MaxDepth=$MaxDepth
    $document=[System.Text.Json.JsonDocument]::Parse($text,$options)
    $integerOnly = -not $ReportNumbers
    # Visit every object and array in this document. Reject ambiguous keys, malformed Unicode
    # and non-integer values where the contract requires integers.
    function Test-JsonElement([System.Text.Json.JsonElement]$Element){
        if($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Object){
            $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach($property in $Element.EnumerateObject()){if(-not $seen.Add($property.Name)){throw ('JsonDuplicateProperty:'+ $property.Name)};Test-JsonElement $property.Value}
        }elseif($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Array){foreach($item in $Element.EnumerateArray()){Test-JsonElement $item}}
        elseif($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::String){[void][Text.UTF8Encoding]::new($false,$true).GetByteCount($Element.GetString())}
        # JSON syntax and object key uniqueness always apply. Engineering timing
        # reports also contain fractional milliseconds, which do not enter data contracts.
        elseif($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Number -and $integerOnly){if($Element.GetRawText() -cnotmatch '^-?(0|[1-9][0-9]*)$'){throw 'JsonIntegerLiteral'};[void]$Element.GetInt64()}
    }
    try{if($document.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object){throw 'JsonRootObject'};Test-JsonElement $document.RootElement}finally{$document.Dispose()}
    return ConvertFrom-Json -InputObject $text -Depth $MaxDepth
}

# Expose only the fixed product paths that this installer owns. The receipt
# identifies their bytes; it cannot authorize new destinations.
function Get-PackageDestination {
    param([object]$Manifest)
    if ($Manifest.schema -cne 'HF1TW.Package/3') { throw ('Unsupported package schema: '+$Manifest.schema) }
    return $script:ModuleDestinations
}
