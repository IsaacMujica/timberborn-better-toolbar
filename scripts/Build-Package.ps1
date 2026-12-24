#requires -Version 7.0
# Builds the mod offline against the installed game and stages it in staging/ or -StagingPath (never the Mods folder).
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$GamePath,
    [string]$HarmonyPath,
    # Mod Settings (eMka) Scripts folder, for the optional settings page; skipped when absent.
    [string]$ModSettingsPath,
    # Folder that receives the package (default: staging in the repo). The package goes to <StagingPath>/TimberbornBetterToolbar.
    [string]$StagingPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = 'TimberbornBetterToolbar'
$project = Join-Path $root "$name.csproj"
$game = (Resolve-Path -LiteralPath $GamePath).Path
$managed = (Resolve-Path -LiteralPath (Join-Path $game 'Timberborn_Data/Managed')).Path
$gameVersion = (Get-Content -LiteralPath (Join-Path $game 'Timberborn_Data/StreamingAssets/VersionNumbers.json') -Raw | ConvertFrom-Json).CurrentVersion
if (!$HarmonyPath) {
    $HarmonyPath = Join-Path (Split-Path -Parent (Split-Path -Parent $game)) 'workshop/content/1062090/3284904751'
}
$harmony = (Resolve-Path -LiteralPath $HarmonyPath).Path
$harmonyManifest = Get-Content -LiteralPath (Join-Path $harmony 'manifest.json') -Raw | ConvertFrom-Json
if ($harmonyManifest.Id -ne 'Harmony' -or [version]$harmonyManifest.Version -lt [version]'2.4.1') {
    throw 'Build requires Harmony 2.4.1 or later.'
}

$run = Join-Path $root ".build/$([guid]::NewGuid().ToString('N'))"
$compiled = Join-Path $run 'compiled'
$nugetConfig = Join-Path $run 'NuGet.Config'
$null = New-Item -ItemType Directory -Path $run
Set-Content -LiteralPath $nugetConfig -Encoding utf8 -Value '<configuration><packageSources><clear /></packageSources></configuration>'
$dotnet = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop).Source
$projectArgs = @($project, '--artifacts-path', (Join-Path $run 'dotnet'), "-p:TimberbornManagedDirectory=$managed", "-p:TimberbornHarmonyDirectory=$harmony")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& $dotnet restore @projectArgs --configfile $nugetConfig -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "Offline restore failed ($LASTEXITCODE)" }
& $dotnet build @projectArgs --no-restore --configuration Release --output $compiled
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }

# Optional Mod Settings page (separate assembly, shipped as .bin so the game never scans it).
if (!$ModSettingsPath) {
    $ModSettingsPath = Join-Path (Split-Path -Parent (Split-Path -Parent $game)) 'workshop/content/1062090/3283831040/version-1.1/Scripts'
}
$optionalBin = $null
if (Test-Path -LiteralPath (Join-Path $ModSettingsPath 'ModSettings.Core.dll')) {
    $optionalArgs = @((Join-Path $root 'optional/TimberbornBetterToolbar.ModSettings.csproj'), '--artifacts-path', (Join-Path $run 'dotnet-optional'),
        "-p:TimberbornManagedDirectory=$managed", "-p:ModSettingsDirectory=$((Resolve-Path -LiteralPath $ModSettingsPath).Path)",
        "-p:BetterToolbarAssembly=$(Join-Path $compiled "$name.dll")")
    & $dotnet restore @optionalArgs --configfile $nugetConfig -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw "Optional restore failed ($LASTEXITCODE)" }
    & $dotnet build @optionalArgs --no-restore --configuration Release --output (Join-Path $run 'optional')
    if ($LASTEXITCODE -ne 0) { throw "Optional build failed ($LASTEXITCODE)" }
    $optionalBin = Join-Path $run "optional/$name.ModSettings.dll"
}
else { Write-Warning "Mod Settings not found at $ModSettingsPath; package built without its settings page." }

$stagingRoot = if ($StagingPath) { $StagingPath } else { Join-Path $root 'staging' }
$package = Join-Path $stagingRoot $name
if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Recurse -Force }
$null = New-Item -ItemType Directory -Path $package
Copy-Item -Path (Join-Path $root 'mod/*') -Destination $package -Recurse
$dll = Join-Path $package "$name.dll"
Copy-Item -LiteralPath (Join-Path $compiled "$name.dll") -Destination $dll
if ($optionalBin) { Copy-Item -LiteralPath $optionalBin -Destination (Join-Path $package "$name.ModSettings.bin") }
if (Get-ChildItem -LiteralPath $package -Recurse -Filter '*.dll' | Where-Object Name -ne "$name.dll") { throw "Only $name.dll may be a .dll (optional parts ship as .bin)." }

# Offline checks: manifest fields, versions, and every Harmony target resolves against the installed game.
$manifest = Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json -AsHashtable
foreach ($key in 'Name', 'Version', 'Id', 'MinimumGameVersion', 'Description', 'RequiredMods', 'OptionalMods') {
    if (-not $manifest.Contains($key)) { throw "Missing manifest field: $key" }
}
if ([version]$manifest.Version -ne [Reflection.AssemblyName]::GetAssemblyName($dll).Version) { throw 'Assembly and manifest versions differ.' }
if ([version]$gameVersion -lt [version]$manifest.MinimumGameVersion) { throw "Installed game $gameVersion is older than MinimumGameVersion." }

$context = [System.Runtime.Loader.AssemblyLoadContext]::new('better-toolbar-check', $true)
$context.add_Resolving([Func[System.Runtime.Loader.AssemblyLoadContext, Reflection.AssemblyName, Reflection.Assembly]]{
    param($c, $n)
    foreach ($dir in @($managed, $harmony)) {
        $p = Join-Path $dir ($n.Name + '.dll')
        if (Test-Path -LiteralPath $p -PathType Leaf) { return $c.LoadFromAssemblyPath($p) }
    }
    return $null
})
try {
    $mod = $context.LoadFromAssemblyPath($dll)
    $harmonyAsm = $context.LoadFromAssemblyPath((Join-Path $harmony '0Harmony.dll'))
    $patchAttr = $harmonyAsm.GetType('HarmonyLib.HarmonyPatch')
    $all = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
    $checks = 0
    foreach ($type in $mod.GetTypes()) {
        $attrs = @($type.GetCustomAttributes($patchAttr, $false))
        if ($attrs.Count -eq 0) { continue }
        $targetMethod = $type.GetMethod('TargetMethod', $all)
        if ($targetMethod) {
            if (-not $targetMethod.Invoke($null, @())) { throw "Patch target not found: $($type.Name).TargetMethod" }
            $checks++; continue
        }
        $info = $attrs[0].GetType().GetField('info').GetValue($attrs[0])
        $methodName = if ([string]$info.methodType -eq 'Getter') { 'get_' + $info.methodName } else { $info.methodName }
        $target = if ($info.argumentTypes) { $info.declaringType.GetMethod($methodName, $all, $null, [Type[]]$info.argumentTypes, $null) } else { $info.declaringType.GetMethod($methodName, $all) }
        if (-not $target) { throw "Patch target not found: $($type.Name) -> $($info.declaringType).$($info.methodName)" }
        $checks++
    }
    if ($mod.GetReferencedAssemblies() | Where-Object Name -like 'ModSettings*') { throw 'The main assembly must not reference Mod Settings.' }
    if ($checks -ne 7) { throw "Expected 7 patch targets, found $checks." }
    "Patch targets resolved: $checks"
}
finally { $context.Unload() }
"Staged $package (game $gameVersion)"


