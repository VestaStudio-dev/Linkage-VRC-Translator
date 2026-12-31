# Finds the version of the program, and stops early when a draft of it would make no sense.
param([switch]$Draft)
$ErrorActionPreference = 'Stop'

function Get-Version($project) {
    $version = (dotnet msbuild $project -getProperty:Version | Out-String).Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "$project has no usable version: $version" }
    $version
}

$version = Get-Version src/Linkage
$setup = Get-Version src/Linkage.Setup
if ($version -ne $setup) { throw "The program is $version, but the setup is $setup." }

if ($Draft) {
    if ($env:GITHUB_REF -ne 'refs/heads/main') { throw 'A draft is only made from main.' }
    if (-not (Select-String -Path CHANGELOG.md -Pattern "^## $([regex]::Escape($version)) " -Quiet)) { throw "CHANGELOG.md says nothing about $version." }
    $known = gh release list --limit 100 --json tagName --jq '.[].tagName'
    if ($LASTEXITCODE) { throw 'The releases could not be read.' }
    if ($known -contains "v$version") { throw "v$version is already there. Raise the version in both project files first." }
}

"version=$version" >> $env:GITHUB_OUTPUT
"::notice::Version $version"
