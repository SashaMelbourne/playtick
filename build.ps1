param([switch]$Test, [string]$OutputDir='dist', [switch]$Package)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if ($Package -and $Test) {throw 'Cannot package a test build'}
    New-Item -ItemType Directory -Force -Path .build, $OutputDir | Out-Null
    $version = '1.0.2903.40'
    if (!(Test-Path .build/webview.zip)) {
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile .build/webview.zip
    }
    if ((Get-FileHash .build/webview.zip).Hash -ne 'EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74') {
        throw 'Unexpected WebView2 package checksum.'
    }
    if (!(Test-Path .build/webview/lib/net462/Microsoft.Web.WebView2.WinForms.dll)) {
        Expand-Archive -LiteralPath .build/webview.zip -DestinationPath .build/webview -Force
    }

    $libs = '.build/webview/lib/net462'
    $params = @('/nologo','/utf8output','/optimize+','/platform:x64','/codepage:65001','/win32manifest:src/app.manifest','/win32icon:tools/brand.ico',
        '/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.IO.Compression.dll',
        '/res:.build/webview/runtimes/win-x64/native/WebView2Loader.dll,loader',
        '/res:tools/brand-tray.ico,tray','/res:tools/brand-tray-dark.ico,tray-dark',
        '/res:src/non-games.txt,software','/res:src/steam-names.gz,names','/res:tools/brand.ico,icon')
    $params += @("/r:$libs/Microsoft.Web.WebView2.Core.dll","/res:$libs/Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core")
    Get-ChildItem ui -File -Recurse | ForEach-Object {
        $relative = $_.FullName.Substring((Resolve-Path ui).Path.Length + 1).Replace('\','/')
        $params += "/res:ui/$relative,ui/$relative"
    }
    $params += '/res:src/catalog.txt,catalog'
    Get-ChildItem assets -File | ForEach-Object {
        $params += "/res:assets/$($_.Name),logos/$($_.Name)"
    }
    if ($Test) {
        & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /out:.build/VALORANT-Win64-Shipping.exe 'tests\Dummy.cs'
        if ($LASTEXITCODE) {throw 'Could not build the test process.'}
        $params += @('/define:TEST','/target:exe','/out:.build/Check.exe','tests\Check.cs')
    } else {
        $params += @('/target:winexe',"/out:$OutputDir/Playtick.exe")
    }
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" @params 'src\*.cs'
    if ($LASTEXITCODE) {throw 'Build failed'}
    if (!$Test) {
        Copy-Item .build/webview/LICENSE.txt "$OutputDir/WebView2-LICENSE.txt"
        Copy-Item .build/webview/NOTICE.txt "$OutputDir/WebView2-NOTICE.txt"
        Copy-Item tools/SteamCMD-LICENSE.txt "$OutputDir/SteamCMD-LICENSE.txt"
        Copy-Item ui/fonts/Doto-LICENSE.txt "$OutputDir/Doto-LICENSE.txt"
        Copy-Item ui/fonts/LICENSE.txt "$OutputDir/JetBrainsMono-LICENSE.txt"
        if (Test-Path README.md) {Copy-Item README.md "$OutputDir/README.md"}
        Get-Item "$OutputDir/Playtick.exe" | Select-Object FullName,Length
        if ($Package) {
            $binary=(Resolve-Path -LiteralPath "$OutputDir/Playtick.exe").Path
            $version=[Reflection.AssemblyName]::GetAssemblyName($binary).Version
            $manifest=[xml](Get-Content -LiteralPath src/app.manifest -Raw)
            if ($version.Revision -ne 0 -or $version.ToString() -ne $manifest.assembly.assemblyIdentity.version) {
                throw 'Assembly and manifest must use the same release version, X.Y.Z.0'
            }
            $folder="output/releases/v$($version.ToString(3))"
            New-Item -ItemType Directory -Force -Path $folder | Out-Null
            $zip="$folder/Playtick-win-x64.zip"
            $files=@($binary,'docs/guide.md')
            foreach ($license in 'WebView2-LICENSE','WebView2-NOTICE','SteamCMD-LICENSE','Doto-LICENSE','JetBrainsMono-LICENSE') {
                $files+="$OutputDir/$license.txt"
            }
            Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
            Write-Output ("{0}  {1}" -f (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash,$zip)
        }
    }
} finally { Pop-Location }
