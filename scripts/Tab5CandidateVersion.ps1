function Assert-Tab5CandidateVersion {
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$InternalRevision,
        [string]$PreviousVersion
    )
    if($Version -notmatch '^0\.2\.\d+-ui$' -or $InternalRevision -notmatch '^R[1-9]\d*$'){
        throw 'Expected a TAB5 public version 0.2.N-ui and an internal revision R1, R2, ...'
    }
    if($PreviousVersion -and $PreviousVersion -notmatch '^0\.2\.\d+-ui$'){
        throw 'Previous TAB5 public version must use 0.2.N-ui.'
    }
    if(!$PreviousVersion -or $Version -ne $PreviousVersion){
        if($InternalRevision -cne 'R1'){
            throw "A new TAB5 public version starts at R1 ($Version, not $InternalRevision)."
        }
        if($PreviousVersion -and [version]($Version -replace '-ui$','') -lt [version]($PreviousVersion -replace '-ui$','')){
            throw 'Do not replace a newer TAB5 candidate with an older version.'
        }
    }
}
