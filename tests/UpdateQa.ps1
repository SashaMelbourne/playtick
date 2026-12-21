$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $out=Join-Path (Resolve-Path .build).Path ("update-test-"+[guid]::NewGuid().ToString("N"))
    $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    foreach ($flavor in 'old','next') {
        $build=New-Item -ItemType Directory -Path "$out\$flavor" -Force
        & $compiler /nologo /target:winexe /platform:x64 /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll "/define:$($flavor.ToUpperInvariant())" "/out:$build\Playtick.exe" src\Release.cs src\UpdateInstaller.cs tests\UpdateQa.cs
        if ($LASTEXITCODE) {throw 'fixture build'}
    }
    foreach ($scenario in 'success','rollback') {
        $folder=New-Item -ItemType Directory -Path "$out\$scenario"
        Copy-Item -LiteralPath "$out\old\Playtick.exe" -Destination $folder
        Copy-Item -LiteralPath "$out\next\Playtick.exe" -Destination "$folder\candidate.bin"
        if ($scenario -eq 'rollback') {New-Item -ItemType File -Path "$folder\simulate-startup-failure" | Out-Null}
        Set-Content -LiteralPath "$folder\statistics.json" -Value 'untouched' -NoNewline
        Start-Process -FilePath "$folder\Playtick.exe" -WorkingDirectory $folder -WindowStyle Hidden
    }
    foreach ($scenario in 'success','rollback') {
        $folder="$out\$scenario"
        $expected=if ($scenario -eq 'success') {'next'} else {'old'}
        $until=[datetime]::UtcNow.AddSeconds(35)
        while (!(Test-Path -LiteralPath "$folder\complete")) {
            $failure=Get-ChildItem -LiteralPath $folder -Filter 'failure.log' -Recurse -Force | Select-Object -First 1
            if ($failure) {throw (Get-Content -LiteralPath $failure.FullName -Raw)}
            if ([datetime]::UtcNow -gt $until) {throw "Timed out $folder"}
            Start-Sleep -Milliseconds 250
        }
        if ((Get-FileHash "$folder\Playtick.exe").Hash -ne (Get-FileHash "$out\$expected\Playtick.exe").Hash) {throw "Wrong EXE after $scenario"}
        if ((Get-Content "$folder\statistics.json" -Raw) -ne 'untouched') {throw 'Data modified'}
        if (Get-ChildItem -LiteralPath $folder -Filter '.playtick-update-*' -Force) {throw 'Staging files left behind'}
        if (Test-Path "$folder\wrong-hash.bin") {throw 'Corrupt artifact used'}
        $line=Get-Content -LiteralPath "$folder\restarted" -Raw
        if (!$line.Contains('--tray') -or ($line.Contains('--update-failed') -ne ($scenario -eq 'rollback'))) {throw 'Unexpected restart'}
        Write-Output "PASS $scenario $line"
    }
    if (Get-ChildItem -LiteralPath $out -Filter 'never-extract.txt' -Recurse) {throw 'Unexpected file extracted'}
} finally { Pop-Location }
