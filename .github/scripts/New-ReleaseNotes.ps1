# Writes the release notes for a tag from the changelogs and the release template.
# Fails if a changelog has no section for the version.
param(
    [Parameter(Mandatory)][string]$Tag,
    # The version without build metadata, as used in the changelog headings
    [Parameter(Mandatory)][string]$Version,
    # The GitHub repository as owner/name
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$OutFile
)
$ErrorActionPreference = 'Stop'

$root = "$PSScriptRoot/../.."

function Get-ChangelogSection([string]$Path) {
    $section = [System.Collections.Generic.List[string]]::new()
    $inSection = $false
    foreach ($line in Get-Content $Path -Encoding utf8) {
        if ($line -match '^## (\S+)') {
            if ($inSection) {
                break
            }
            $inSection = $Matches[1] -ceq $Version
        }
        elseif ($inSection) {
            $section.Add($line)
        }
    }

    $text = ($section -join "`n").Trim()
    if ($text.Length -eq 0) {
        # Write-Host, since the function output is the section
        Write-Host "::error::$(Split-Path $Path -Leaf) has no section for $Version"
        exit 1
    }
    return $text
}

$changesZh = Get-ChangelogSection "$root/CHANGELOG.md"
$changesEn = Get-ChangelogSection "$root/CHANGELOG.en.md"

# The closest older tag, if any
$previousTag = git describe --tags --abbrev=0 "$Tag^" 2>$null
if ($LASTEXITCODE -eq 0 -and $previousTag) {
    $fullChanges = "https://github.com/$Repository/compare/$previousTag...$Tag"
}
else {
    $fullChanges = "https://github.com/$Repository/commits/$Tag"
}
$global:LASTEXITCODE = 0

$notes = (Get-Content "$root/.github/release-template.md" -Raw -Encoding utf8).
    Replace('{{CHANGES_ZH}}', $changesZh).
    Replace('{{CHANGES_EN}}', $changesEn).
    Replace('{{FULL_CHANGES}}', $fullChanges)

Set-Content $OutFile $notes -Encoding utf8NoBOM -NoNewline
Write-Output $notes
