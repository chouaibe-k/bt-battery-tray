@echo off
setlocal
title BT Battery Tray - Installer
set "BT_SRC_DIR=%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; $dir=$env:BT_SRC_DIR.TrimEnd('\'); $src=Join-Path $dir 'BtBatteryTray.cs'; $inst=Join-Path $env:LOCALAPPDATA 'BtBatteryTray'; $exe=Join-Path $inst 'BtBatteryTray.exe'; $instSrc=Join-Path $inst 'BtBatteryTray.cs'; if(-not (Test-Path $inst)){New-Item -ItemType Directory -Path $inst -Force | Out-Null}; if(-not (Test-Path $src)){Write-Host 'Downloading latest BtBatteryTray.cs...' -ForegroundColor Gray; [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12; Invoke-WebRequest -UseBasicParsing -Uri 'https://raw.githubusercontent.com/chouaibe-k/bt-battery-tray/main/BtBatteryTray.cs' -OutFile $instSrc; $src=$instSrc} else {Copy-Item -LiteralPath $src -Destination $instSrc -Force}; $csc=@((Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),(Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')) | Where-Object {Test-Path $_} | Select-Object -First 1; if(-not $csc){throw 'Built-in .NET Framework 4.x csc.exe not found.'}; Get-Process -Name 'BtBatteryTray' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 400; Write-Host 'Compiling BT Battery Tray...' -ForegroundColor Cyan; & $csc /nologo /target:winexe /optimize+ /utf8output /r:System.Windows.Forms.dll /r:System.Drawing.dll ('/out:'+$exe) $instSrc; if($LASTEXITCODE -ne 0){throw 'Compilation failed.'}; $ini=Join-Path $inst 'settings.ini'; if($src -ne $instSrc){$lines=if(Test-Path $ini){Get-Content $ini | Where-Object {$_ -notmatch '^WatchSourcePath='}} else {@('# BT Battery Tray Settings','LowBatteryThreshold=20','PollIntervalSeconds=30','ShowDisconnected=true','AutoUpdateEnabled=true')}; $lines+=('WatchSourcePath='+$src); Set-Content -Path $ini -Value $lines -Encoding UTF8}; $q=[char]34; Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'BtBatteryTray' -Value ($q+$exe+$q); $lnk=Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\BT Battery Tray.lnk'; $sh=New-Object -ComObject WScript.Shell; $s=$sh.CreateShortcut($lnk); $s.TargetPath=$exe; $s.WorkingDirectory=$inst; $s.Save(); Start-Process -FilePath $exe -ArgumentList '--welcome'; Write-Host 'Installed! Future updates will apply automatically.' -ForegroundColor Green"
if errorlevel 1 (
    echo.
    echo Installation failed. See message above.
    pause
    exit /b 1
)
echo.
timeout /t 4 >nul
