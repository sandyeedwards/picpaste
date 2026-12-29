# Shows the installed PicPaste package, whether it's running, and the end of its log (for testing installs).
Get-AppxPackage -Name PrologueSystems.PicPaste | Format-List Name, Version, Publisher, InstallLocation, SignatureKind
Get-Process PicPaste -ErrorAction SilentlyContinue | Format-Table Id, StartTime, Path -AutoSize
$logs = @(
    (Join-Path $env:LOCALAPPDATA 'PicPaste\logs\picpaste.log'),
    (Join-Path $env:LOCALAPPDATA 'Packages\PrologueSystems.PicPaste_*\LocalCache\Local\PicPaste\logs\picpaste.log')
)
foreach ($pattern in $logs) {
    Get-Item $pattern -ErrorAction SilentlyContinue | ForEach-Object {
        "--- $($_.FullName)"
        Get-Content $_.FullName -Tail 25
    }
}
