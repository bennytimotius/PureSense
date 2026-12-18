$ErrorActionPreference = "Stop"
$root = "C:\Users\benny\Downloads\ds5-untethered-0.2.7"
$app  = "C:\Users\benny\AppData\Local\Programs\DS5 Untethered\Kopru.Core.dll"

# 1. Restore all 3 files from patch_all.ps1 back to stock
$files = @(
    "$root\src\Kopru.Core\Bluetooth\BluetoothSession.cs",
    "$root\src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs",
    "$root\src\Kopru.Core\Bridge\ControllerBridge\ControllerBridgeRumble.cs"
)
foreach ($f in $files) {
    if (-not (Test-Path "$f.orig")) { throw "Missing backup: $f.orig" }
    Copy-Item "$f.orig" $f -Force
}

# 2. Apply ONLY the clean exit mic-off flush to BluetoothSession.cs
$bt = "$root\src\Kopru.Core\Bluetooth\BluetoothSession.cs"
$text = [System.IO.File]::ReadAllText($bt)
$nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
$t = "`t"

$target = "${t}public void Dispose()${nl}${t}{${nl}${t}${t}stopping = true;"
if (-not $text.Contains($target)) { throw "Could not find Dispose() in BluetoothSession.cs" }

$replacement = @(
    "${t}public void Dispose()",
    "${t}{",
    "${t}${t}if (!usbOnly && (micStreamEnabled || MicReports > 0 || StrayMicReports > 0 || Volatile.Read(ref micOffToSend) > 0))",
    "${t}${t}{",
    "${t}${t}${t}micStreamEnabled = false;",
    "${t}${t}${t}SendMicOff(MicOffReports);",
    "${t}${t}${t}long deadline = Stopwatch.GetTimestamp() + (long)(0.5 * Stopwatch.Frequency);",
    "${t}${t}${t}while (Volatile.Read(ref micOffToSend) > 0 && Stopwatch.GetTimestamp() < deadline)",
    "${t}${t}${t}{",
    "${t}${t}${t}${t}Thread.Sleep(10);",
    "${t}${t}${t}}",
    "${t}${t}${t}Thread.Sleep(50);",
    "${t}${t}}",
    "${t}${t}stopping = true;"
) -join $nl

[System.IO.File]::WriteAllText($bt, $text.Replace($target, $replacement))
Write-Host "Patched BluetoothSession.cs (exit fix only). Rumble files restored to stock." -ForegroundColor Green

# 3. Rebuild and install Kopru.Core.dll
dotnet build "$root\src\Kopru.Core\Kopru.Core.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
Copy-Item "$root\src\Kopru.Core\bin\Release\net8.0\Kopru.Core.dll" $app -Force
Write-Host "Done! Speaker/headphone mod kept, rumble restored to stock, exit fix applied." -ForegroundColor Cyan