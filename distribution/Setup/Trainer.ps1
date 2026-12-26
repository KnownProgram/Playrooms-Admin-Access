param([ValidateSet('Install','Uninstall')][string]$Action='Install')
$ErrorActionPreference='Stop'
$expected='3b372c6a1d9466852fe16beb853962bfca94ffe64d1d544540d52001d20216a7'
$loader='BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip'
$url='https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip'
function Assert-Closed {
    if (Get-Process -Name Playrooms -ErrorAction SilentlyContinue) {throw 'Close Playrooms and run setup again.'}
}
function Test-Game([string]$dir) {
    return ((Test-Path -LiteralPath "$dir\Playrooms.exe" -PathType Leaf) -and
        (Test-Path -LiteralPath "$dir\GameAssembly.dll" -PathType Leaf) -and
        (Test-Path -LiteralPath "$dir\Playrooms_Data" -PathType Container))
}
function Find-Game {
    $roots=@('C:\Steam',"$env:ProgramFiles\Steam","$([Environment]::GetEnvironmentVariable('ProgramFiles(x86)'))\Steam")
    $roots+=(Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    $libraries=@()
    foreach ($base in ($roots | Where-Object {$_} | Select-Object -Unique)) {
        if(!(Test-Path -LiteralPath $base -PathType Container -ErrorAction SilentlyContinue)){continue}
        $libraries+=$base
        $vdf=Join-Path $base 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($line in Get-Content -LiteralPath $vdf) {
                if ($line -match '^\s*"path"\s+"([^"]+)"') {$libraries+=$Matches[1].Replace('\\','\')}
            }
        }
    }
    $found=@(foreach ($lib in $libraries) {
        if(!(Test-Path -LiteralPath $lib -PathType Container -ErrorAction SilentlyContinue)){continue}
        $path=Join-Path $lib 'steamapps\common\Playrooms'
        if(Test-Game $path){(Get-Item -LiteralPath $path).FullName}
    })
    $found=@($found | Sort-Object -Unique)
    if($found.Count -eq 1){return $found[0]}
    Write-Host 'In Steam, right-click Playrooms > Manage > Browse local files.'
    Write-Host 'Copy the folder path from the File Explorer address bar.'
    $path=(Read-Host 'Paste the Playrooms folder path').Trim().Trim('"')
    if(!$path -or !(Test-Game $path)){throw 'Expected the folder containing Playrooms.exe, GameAssembly.dll and Playrooms_Data.'}
    return (Get-Item -LiteralPath $path).FullName
}
function Test-Loader([string]$dir) {
    foreach($file in @('winhttp.dll','doorstop_config.ini','BepInEx\core\BepInEx.Unity.IL2CPP.dll','BepInEx\core\0Harmony.dll','BepInEx\core\Il2CppInterop.Runtime.dll')){
        if(!(Test-Path -LiteralPath "$dir\$file" -PathType Leaf)){return $false}
    }
    return $true
}
function Install-Loader {
    foreach($item in @('BepInEx','winhttp.dll','doorstop_config.ini','dotnet','version.dll','MelonLoader')){
        if(Test-Path -LiteralPath "$game\$item"){throw "Existing or incomplete mod loader detected ($item). Setup will not overwrite it. See START HERE.txt."}
    }
    $zip="$work\loader.zip"
    $local=Join-Path (Split-Path -Parent $PSScriptRoot) $loader
    if(Test-Path -LiteralPath $local -PathType Leaf){
        Write-Host 'Using the local BepInEx archive supplied beside Install.cmd.'
        Copy-Item -LiteralPath $local -Destination $zip
    }else{
        Write-Host 'Downloading BepInEx 6 IL2CPP x64 build 794 from builds.bepinex.dev ...'
        [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
        $ProgressPreference='SilentlyContinue'
        try {Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip -TimeoutSec 240}
        catch {throw "Download failed. See the manual download instructions in START HERE.txt. $($_.Exception.Message)"}
    }
    $stage="$work\loader"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zip,$stage)
    if(!(Test-Loader $stage)){throw 'Unexpected loader contents. Use the official Unity IL2CPP win-x64 archive.'}
    $parts=@(Get-ChildItem -LiteralPath $stage -Force)
    foreach($part in $parts){
        if(Test-Path -LiteralPath "$game\$($part.Name)"){throw "Existing $($part.Name) would conflict. No loader files copied."}
    }
    foreach($part in $parts){
        Assert-Closed
        $out="$game\$($part.Name)"
        $scratch="$game\.trainer-stage-$token-$($part.Name)"
        try{
            Copy-Item -LiteralPath $part.FullName -Destination $scratch -Recurse -Force
            if($part.PSIsContainer){[IO.Directory]::Move($scratch,$out)}
            else{[IO.File]::Move($scratch,$out)}
            [void]$added.Add($out)
        }finally{if(Test-Path -LiteralPath $scratch){Remove-Item -LiteralPath $scratch -Recurse -Force}}
    }
    if(!(Test-Loader $game)){throw 'Loader installation could not be verified.'}
}
function Get-Plugin([string]$name){
    if(Test-Path -LiteralPath $plugins){
        Get-ChildItem -LiteralPath $plugins -File -Recurse -Filter $name | Where-Object {$_.Name -eq $name}
    }
}
$token=[Guid]::NewGuid().ToString('N')
$work=Join-Path ([IO.Path]::GetTempPath()) "Playrooms-$token"
$added=New-Object System.Collections.ArrayList
$failed=$false
$stageDll=$null
try{
    Write-Host "Playrooms Trainer 2.6.8  /  $Action" -ForegroundColor Cyan
    Assert-Closed
    $game=Find-Game
    Write-Host "Game folder located."
    $plugins="$game\BepInEx\plugins"
    $existing=@(Get-Plugin 'PlayroomsTrainer.dll')
    if($existing.Count -gt 1){throw 'Multiple trainer copies found. Keep only one copy before continuing.'}
    $dll="$plugins\PlayroomsTrainer.dll"
    if($existing.Count){$dll=$existing[0].FullName}
    $backup="$dll.before-268.bak"
    if($Action -eq 'Uninstall'){
        if(!$existing.Count){Write-Host 'Trainer is already absent.';exit 0}
        if((Get-FileHash -LiteralPath $dll).Hash -ne $expected){throw 'Installed trainer differs from this package. Left untouched.'}
        Assert-Closed
        if(Test-Path -LiteralPath $backup){
            [IO.File]::Replace($backup,$dll,"$dll.$token.disabled")
            Write-Host 'Restored the previous trainer.'
        }else{
            [IO.File]::Move($dll,"$dll.$token.disabled")
            Write-Host 'Trainer disabled. BepInEx, settings and saves retained.'
        }
        exit 0
    }
    $source="$PSScriptRoot\PlayroomsTrainer.dll"
    if((Get-FileHash -LiteralPath $source).Hash -ne $expected){throw 'Trainer checksum mismatch. Extract a fresh copy of the ZIP.'}
    if(@(Get-Plugin 'PlayroomsTimeControls.dll').Count){throw 'The old Time Controls plugin conflicts with F11. Move it outside BepInEx\plugins and retry.'}
    [IO.Directory]::CreateDirectory($work) | Out-Null
    if(Test-Loader $game){Write-Host 'Keeping existing BepInEx IL2CPP installation.'}
    else{Install-Loader}
    [IO.Directory]::CreateDirectory($plugins) | Out-Null
    if($existing.Count -and (Get-FileHash -LiteralPath $dll).Hash -eq $expected){
        Write-Host 'This trainer is already installed.'
    }else{
        $stageDll="$dll.$token.tmp"
        [IO.File]::Copy($source,$stageDll)
        if((Get-FileHash -LiteralPath $stageDll).Hash -ne $expected){throw 'Copy verification failed.'}
        Assert-Closed
        if($existing.Count){
            if(Test-Path -LiteralPath $backup){throw 'Previous trainer backup already exists. Move it to a safe folder before updating.'}
            [IO.File]::Replace($stageDll,$dll,$backup)
        }else{[IO.File]::Move($stageDll,$dll)}
    }
    $added.Clear()
    Write-Host 'Ready. Launch Playrooms from Steam. First startup can take a few minutes.' -ForegroundColor Green
    Write-Host 'Load a save and press Insert. F1 collects and F4 stops.'
}catch{
    $failed=$true
    Write-Host $_.Exception.Message -ForegroundColor Red
    if($added.Count -and !(Get-Process -Name Playrooms -ErrorAction SilentlyContinue)){
        foreach($path in $added){Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Continue}
    }
}finally{
    if($stageDll -and (Test-Path -LiteralPath $stageDll)){Remove-Item -LiteralPath $stageDll -Force -ErrorAction Continue}
    if(Test-Path -LiteralPath $work){Remove-Item -LiteralPath $work -Force -Recurse -ErrorAction Continue}
}
if($failed){exit 1}
