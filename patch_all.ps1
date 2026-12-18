$ErrorActionPreference = "Stop"
$root = "C:\Users\benny\Downloads\ds5-untethered-0.2.7"

function Prepare($relPath) {
  $full = Join-Path $root $relPath
  if (Test-Path "$full.orig") {
    Copy-Item "$full.orig" $full -Force
  } else {
    Copy-Item $full "$full.orig"
  }
}

function Patch($relPath, $old, $new) {
  $full = Join-Path $root $relPath
  $text = [System.IO.File]::ReadAllText($full)
  $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
  $norm = $text.Replace("`r`n", "`n")
  $oldN = $old.Replace("`r`n", "`n").Replace("{T}", "`t")
  $newN = $new.Replace("`r`n", "`n").Replace("{T}", "`t")
  if (-not $norm.Contains($oldN)) { throw "Target block not found in $relPath" }
  $updated = $norm.Replace($oldN, $newN).Replace("`n", $nl)
  [System.IO.File]::WriteAllText($full, $updated, [System.Text.UTF8Encoding]::new($false))
}

Prepare "src\Kopru.Core\Bluetooth\BluetoothSession.cs"
Prepare "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridgeRumble.cs"
Prepare "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs"

# --- FIX 1 & 2: BluetoothSession.cs (Native Rumble Passthrough + Clean Mic-Off Flush on Exit) ---
Patch "src\Kopru.Core\Bluetooth\BluetoothSession.cs" @'
{T}// Report 0x31 keeps the actuators free for the haptics stream (no rumble bits, power controls at 0).
{T}public bool HapticsMode { get; set; } = true;
'@ @'
{T}private volatile bool hapticsMode = true;

{T}// Report 0x31 keeps the actuators free for the haptics stream (no rumble bits, power controls at 0).
{T}public bool HapticsMode
{T}{
{T}{T}get => hapticsMode;
{T}{T}set => hapticsMode = value;
{T}}
'@

Patch "src\Kopru.Core\Bluetooth\BluetoothSession.cs" @'
{T}public void Dispose()
{T}{
{T}{T}stopping = true;
{T}{T}// A wired link is dropped quietly first (no resend): its reader leaves once the read is cancelled.
'@ @'
{T}public void Dispose()
{T}{
{T}{T}// Flush "mic off" reports before closing so the DualSense stops streaming BT mic packets (prevents random input spam on exit).
{T}{T}if (!stopping && !usbOnly && Volatile.Read(ref wired) == null
{T}{T}{T}&& (micStreamEnabled || Volatile.Read(ref micOffToSend) > 0 || MicReports > 0 || StrayMicReports > 0))
{T}{T}{
{T}{T}{T}micStreamEnabled = false;
{T}{T}{T}SendMicOff(MicOffReports);
{T}{T}{T}long deadline = Stopwatch.GetTimestamp() + (long)(0.35 * Stopwatch.Frequency);
{T}{T}{T}while (Volatile.Read(ref micOffToSend) > 0 && Stopwatch.GetTimestamp() < deadline)
{T}{T}{T}{
{T}{T}{T}{T}Thread.Sleep(10);
{T}{T}{T}}
{T}{T}}
{T}{T}stopping = true;
{T}{T}// A wired link is dropped quietly first (no resend): its reader leaves once the read is cancelled.
'@

Patch "src\Kopru.Core\Bluetooth\BluetoothSession.cs" @'
{T}{T}{T}{T}// While the wired endpoint plays the speaker, no Opus frame is taken from its Bluetooth sender.
{T}{T}{T}{T}bool speech = sink == null && s != null && s.TakeFrame(opus);
{T}{T}{T}{T}sound |= speech;
'@ @'
{T}{T}{T}{T}// While the wired endpoint plays the speaker, no Opus frame is taken from its Bluetooth sender.
{T}{T}{T}{T}bool speech = sink == null && s != null && s.TakeFrame(opus);
{T}{T}{T}{T}if (!hapticsMode && (sound || speech))
{T}{T}{T}{T}{
{T}{T}{T}{T}{T}hapticsMode = true;
{T}{T}{T}{T}{T}try
{T}{T}{T}{T}{T}{
{T}{T}{T}{T}{T}{T}UpdateOutput(b =>
{T}{T}{T}{T}{T}{T}{
{T}{T}{T}{T}{T}{T}{T}b[OutputBlock.Flag0] &= unchecked((byte)~(OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect));
{T}{T}{T}{T}{T}{T}{T}b[OutputBlock.Flag2] &= unchecked((byte)~OutputBlock.ImprovedRumble);
{T}{T}{T}{T}{T}{T}{T}b[OutputBlock.MotorLeft] = b[OutputBlock.MotorRight] = 0;
{T}{T}{T}{T}{T}{T}});
{T}{T}{T}{T}{T}}
{T}{T}{T}{T}{T}catch (Exception)
{T}{T}{T}{T}{T}{
{T}{T}{T}{T}{T}}
{T}{T}{T}{T}}
{T}{T}{T}{T}sound |= speech;
'@

# --- FIX 1: ControllerBridgeRumble.cs (Stop hardware motors cleanly on game exit / stale rumble) ---
Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridgeRumble.cs" @'
{T}{T}lock (lastBlock)
{T}{T}{
{T}{T}{T}resendNext = true;
{T}{T}}
{T}{T}Interlocked.Increment(ref rumbleStops);
'@ @'
{T}{T}lock (lastBlock)
{T}{T}{
{T}{T}{T}resendNext = true;
{T}{T}}
{T}{T}if (!session.HapticsMode)
{T}{T}{
{T}{T}{T}try
{T}{T}{T}{
{T}{T}{T}{T}session.UpdateOutput(b => OutputBlock.SetRumble(b, 0, 0));
{T}{T}{T}}
{T}{T}{T}catch (Exception)
{T}{T}{T}{
{T}{T}{T}}
{T}{T}}
{T}{T}Interlocked.Increment(ref rumbleStops);
'@

# --- FIX 1: ControllerBridge.cs (Pass native DualSense hardware rumble straight through) ---
Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}{T}if (MotorsAsked(sent) is { } asked)
{T}{T}{
{T}{T}{T}bool running = asked.Left != 0 || asked.Right != 0;
{T}{T}{T}bool motorsStarted;
{T}{T}{T}lock (rumbleGate)
{T}{T}{T}{
{T}{T}{T}{T}motorsStarted = running && !gameRumbleOn;
{T}{T}{T}{T}gameRumbleOn = running;
{T}{T}{T}{T}leftMotor = asked.Left;
{T}{T}{T}{T}rightMotor = asked.Right;
{T}{T}{T}}
{T}{T}{T}if (motorsStarted)
{T}{T}{T}{
{T}{T}{T}{T}RaiseGameUse(GameUse.Rumble);
{T}{T}{T}}
{T}{T}{T}if (running)
{T}{T}{T}{
{T}{T}{T}{T}Interlocked.Exchange(ref sawRumble, 1);
{T}{T}{T}{T}KickRumble();
{T}{T}{T}}
{T}{T}}
'@ @'
{T}{T}if (MotorsAsked(sent) is { } asked)
{T}{T}{
{T}{T}{T}bool running = asked.Left != 0 || asked.Right != 0;
{T}{T}{T}bool motorsStarted;
{T}{T}{T}lock (rumbleGate)
{T}{T}{T}{
{T}{T}{T}{T}motorsStarted = running && !gameRumbleOn;
{T}{T}{T}{T}gameRumbleOn = running;
{T}{T}{T}{T}leftMotor = asked.Left;
{T}{T}{T}{T}rightMotor = asked.Right;
{T}{T}{T}}
{T}{T}{T}if (motorsStarted)
{T}{T}{T}{
{T}{T}{T}{T}RaiseGameUse(GameUse.Rumble);
{T}{T}{T}}
{T}{T}{T}if (running)
{T}{T}{T}{
{T}{T}{T}{T}Interlocked.Exchange(ref sawRumble, 1);
{T}{T}{T}{T}if (!AudioHapticsOrSpeakerActive)
{T}{T}{T}{T}{
{T}{T}{T}{T}{T}session.HapticsMode = false;
{T}{T}{T}{T}}
{T}{T}{T}{T}else
{T}{T}{T}{T}{
{T}{T}{T}{T}{T}KickRumble();
{T}{T}{T}{T}}
{T}{T}{T}}
{T}{T}}
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}{T}sent[OutputBlock.Flag0] &= unchecked((byte)~(OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect));
{T}{T}sent[OutputBlock.MotorLeft] = sent[OutputBlock.MotorRight] = 0;
{T}{T}sent[OutputBlock.Flag2] &= unchecked((byte)~OutputBlock.ImprovedRumble);
'@ @'
{T}{T}if (session.HapticsMode)
{T}{T}{
{T}{T}{T}sent[OutputBlock.Flag0] &= unchecked((byte)~(OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect));
{T}{T}{T}sent[OutputBlock.MotorLeft] = sent[OutputBlock.MotorRight] = 0;
{T}{T}{T}sent[OutputBlock.Flag2] &= unchecked((byte)~OutputBlock.ImprovedRumble);
{T}{T}}
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}{T}lock (audioGate)
{T}{T}{
{T}{T}{T}Interlocked.Exchange(ref lastAudio, Time.GetTimestamp());
{T}{T}{T}int most = HapticsConverter.MaxFrames(span.Length);
{T}{T}{T}if (frameLeft.Length < most)
{T}{T}{T}{
{T}{T}{T}{T}frameLeft = new sbyte[most];
{T}{T}{T}{T}frameRight = new sbyte[most];
{T}{T}{T}}
{T}{T}{T}int frames = converter.Convert(span, frameLeft, frameRight);
{T}{T}{T}MixOverlay(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}{T}MixRumble(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}{T}session.Haptics.Push(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}}
{T}{T}// Every packet, silent or not, keeps the stream running (it stops only once the game's audio stops altogether).
{T}{T}session.FeedHaptics();
'@ @'
{T}{T}if ((hapticsSound || (speakerEnabled && speakerSound) || AudioHapticsFlowing) && !session.HapticsMode)
{T}{T}{
{T}{T}{T}session.HapticsMode = true;
{T}{T}{T}try
{T}{T}{T}{
{T}{T}{T}{T}session.UpdateOutput(b =>
{T}{T}{T}{T}{
{T}{T}{T}{T}{T}b[OutputBlock.Flag0] &= unchecked((byte)~(OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect));
{T}{T}{T}{T}{T}b[OutputBlock.Flag2] &= unchecked((byte)~OutputBlock.ImprovedRumble);
{T}{T}{T}{T}{T}b[OutputBlock.MotorLeft] = b[OutputBlock.MotorRight] = 0;
{T}{T}{T}{T}});
{T}{T}{T}}
{T}{T}{T}catch (Exception)
{T}{T}{T}{
{T}{T}{T}}
{T}{T}}
{T}{T}if (session.HapticsMode)
{T}{T}{
{T}{T}{T}lock (audioGate)
{T}{T}{T}{
{T}{T}{T}{T}Interlocked.Exchange(ref lastAudio, Time.GetTimestamp());
{T}{T}{T}{T}int most = HapticsConverter.MaxFrames(span.Length);
{T}{T}{T}{T}if (frameLeft.Length < most)
{T}{T}{T}{T}{
{T}{T}{T}{T}{T}frameLeft = new sbyte[most];
{T}{T}{T}{T}{T}frameRight = new sbyte[most];
{T}{T}{T}{T}}
{T}{T}{T}{T}int frames = converter.Convert(span, frameLeft, frameRight);
{T}{T}{T}{T}MixOverlay(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}{T}{T}MixRumble(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}{T}{T}session.Haptics.Push(frameLeft.AsSpan(0, frames), frameRight.AsSpan(0, frames));
{T}{T}{T}}
{T}{T}{T}// Every packet, silent or not, keeps the stream running (it stops only once the game's audio stops altogether).
{T}{T}{T}session.FeedHaptics();
{T}{T}}
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}private bool speakerChannelsActive;
'@ @'
{T}public static readonly TimeSpan NativeRumbleQuietGap = TimeSpan.FromSeconds(3);

{T}private bool AudioHapticsOrSpeakerActive =>
{T}{T}(speakerEnabled && speakerChannelsActive)
{T}{T}|| AudioHapticsFlowing
{T}{T}|| Stopwatch.GetElapsedTime(Interlocked.Read(ref lastGameHapticsSound)) <= NativeRumbleQuietGap;

{T}private volatile bool speakerChannelsActive;
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}private void KickRumble()
{T}{
{T}{T}if (disposed || Motors == (0, 0) || RumbleLevel <= 0)
'@ @'
{T}private void KickRumble()
{T}{
{T}{T}if (disposed || !session.HapticsMode || Motors == (0, 0) || RumbleLevel <= 0)
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}private void RefillRumble()
{T}{
{T}{T}if (disposed)
'@ @'
{T}private void RefillRumble()
{T}{
{T}{T}if (disposed || !session.HapticsMode)
'@

Patch "src\Kopru.Core\Bridge\ControllerBridge\ControllerBridge.cs" @'
{T}private void MixRumble(Span<sbyte> left, Span<sbyte> right)
{T}{
{T}{T}// Fades out a rumble no game report holds any more (CheckRumbleStale then zeroes the motors).
'@ @'
{T}private void MixRumble(Span<sbyte> left, Span<sbyte> right)
{T}{
{T}{T}if (!session.HapticsMode)
{T}{T}{
{T}{T}{T}return;
{T}{T}}
{T}{T}// Fades out a rumble no game report holds any more (CheckRumbleStale then zeroes the motors).
'@

Write-Host "All patches applied! Building..." -ForegroundColor Cyan
dotnet build "$root\src\Kopru.App\Kopru.App.csproj" -c Release
if ($LASTEXITCODE -eq 0) {
  Copy-Item "$root\src\Kopru.Core\bin\Release\net8.0\Kopru.Core.dll" "C:\Users\benny\AppData\Local\Programs\DS5 Untethered\Kopru.Core.dll" -Force
  Write-Host "Done! All fixes built and installed." -ForegroundColor Green
}