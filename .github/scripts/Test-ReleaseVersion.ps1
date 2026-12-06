# Checks that a release tag is a valid SemVer version equal to the VERSION file.
# Writes the version without build metadata and whether it is a pre-release to the step outputs.
param(
    [Parameter(Mandatory)][string]$Tag
)
$ErrorActionPreference = 'Stop'

# From https://semver.org
$semVer = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)' +
    '(?:-(?<pre>(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*))*))?' +
    '(?:\+([0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?$'

$match = [regex]::Match($Tag, $semVer)
if (-not $match.Success) {
    Write-Output "::error::The tag $Tag is not a valid SemVer version"
    exit 1
}

$version = (Get-Content "$PSScriptRoot/../../VERSION" -Raw).Trim()
if ($Tag -cne $version) {
    Write-Output "::error::The tag $Tag doesn't match the version $version in the VERSION file"
    exit 1
}

$withoutMetadata = $Tag.Split('+')[0]
$isPreRelease = $match.Groups['pre'].Success
Write-Output "Releasing $withoutMetadata (pre-release: $isPreRelease)"
"version=$withoutMetadata" >> $env:GITHUB_OUTPUT
"prerelease=$($isPreRelease.ToString().ToLower())" >> $env:GITHUB_OUTPUT
