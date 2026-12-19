param([string]$Script)
if ($Script -like "*.exe") { [void][Reflection.Assembly]::LoadFrom((Resolve-Path $Script)) } else { . $Script }
# Fixture: a two-button 8BitDo Ultimate 2C setup in the old (v0) settings format. The gesture tests below run against it.
$fixture = @"
device=vid_2dc8&pid_301c
report_id=1
button1=1:0x04
button1_name=L4
button2=1:0x20
button2_name=R4
tap1=Alt+Shift+Tab
tap2=Alt+Tab
hold1=F12
hold2=Win+Alt+G
both=Alt+F4
"@
[Macros]::Apply([Config]::Parse($fixture))
$log = New-Object Collections.Generic.List[string]
$names = @{18="Alt";16="Shift";9="Tab";0x73="F4";0x7B="F12";0x70="F1";0x5B="Win";0x47="G";0x11="Ctrl";0x7A="F11";0x74="F5"}
[Macros]::Key = [Action[byte,bool]]{ param($vk, $down) $log.Add($names[[int]$vk] + $(if ($down) {'+'} else {'-'})) }
$t0 = [DateTime]::Now
function At([int]$ms) { $t0.AddMilliseconds($ms) }
function Send([byte]$b, [int]$ms) { $r = New-Object byte[] 64; $r[0] = 1; $r[1] = $b; [Macros]::OnReport($r, (At $ms)) }
function Tick([int]$ms) { [Macros]::Tick((At $ms)) }
function Got { $log -join ' ' }
function Assert($c, $m) { if (-not $c) { throw "FAIL: $m`n  got: $(Got)" }; "ok  $m" }
function Reset { [Macros]::ReleaseAll(); $log.Clear() }
$L = 0x04; $R = 0x20

# R4 tap: fires on release
Send $R 0; Assert ($log.Count -eq 0) 'R4 press alone does nothing yet'
Send 0 150; Assert ((Got) -eq 'Alt+ Tab+ Tab-') 'R4 tap = Alt+Tab on release'
Tick 500; Assert ($log.Count -eq 3) 'Alt still held 0.5s later'
Send $R 600; Send 0 700; Assert ((Got) -eq 'Alt+ Tab+ Tab- Tab+ Tab-') 'quick second tap cycles, Alt kept'
Tick 1400; Assert ($log.Count -eq 5) 'Alt timer restarts on each tap'
Tick 1550; Assert ($log[-1] -eq 'Alt-') 'Alt released 0.8s after last tap'
Reset

# L4 tap
Send $L 0; Send 0 100; Assert ((Got) -eq 'Alt+ Shift+ Tab+ Tab- Shift-') 'L4 tap = Alt+Shift+Tab'
Reset

# both held 2.5s then let go = mute, no Alt+Tab
Send $L 0; Send ($L -bor $R) 80; Tick 1000; Tick 2400
Send $R 2500; Assert ($log.Count -eq 0) 'both held 2.5s, let go = nothing (mute removed)'
Send 0 2600; Tick 3500; Assert ($log.Count -eq 0) 'letting go of the other one adds nothing'
Reset

# both held under 2s = nothing
Send ($L -bor $R) 0; Send 0 1500; Tick 3000; Assert ($log.Count -eq 0) 'both held 1.5s = nothing'
Reset

# both held 10s = Alt+F4, no mute
Send ($L -bor $R) 0; Tick 5000; Tick 9950; Assert ($log.Count -eq 0) 'nothing before 10s'
Tick 10000; Assert ((Got) -eq 'Alt+ F4+ F4- Alt-') 'Alt+F4 at 10s'
Send 0 12000; Assert ((Got) -eq 'Alt+ F4+ F4- Alt-') 'letting go after Alt+F4 adds nothing'
Reset

# single button held long = nothing; other buttons ignored
Send $R 0; Tick 450; Assert ($log.Count -eq 0) 'R4 held 0.45s = nothing yet'
Tick 500; Assert ((Got) -eq 'Win+ Alt+ G+ G- Alt- Win-') 'R4 hold = Win+Alt+G at 0.5s'
Send 0 1500; Assert ((Got) -eq 'Win+ Alt+ G+ G- Alt- Win-') 'letting go after hold adds nothing'
Reset
Send $L 0; Tick 520; Send 0 600; Assert ((Got) -eq 'F12+ F12-') 'L4 hold = F12'
Reset
Send $L 0; Send 0 530; Assert ((Got) -eq 'F12+ F12-') 'let go at 0.53s before tick = still a hold, not Alt+Tab'
Reset
Send $R 0; Send 0 100; $log.Clear(); Send $L 300; Tick 800; Assert ((Got) -eq 'Alt- F12+ F12-') 'hold right after Alt+Tab lets go of Alt first'
Reset
Send 0x01 0; Send 0x40 10; Send 0 20; $v = New-Object byte[] 64; $v[0] = 2; $v[1] = $R; [Macros]::OnReport($v, (At 30))
Assert ($log.Count -eq 0) 'A, LB and non-gamepad reports do nothing'
Reset

# R4 held while A is pressed and released still counts as one tap
Send $R 0; Send ($R -bor 0x01) 50; Send $R 80; Send 0 120; Assert ((Got) -eq 'Alt+ Tab+ Tab-') 'other buttons during a tap do not break it'
Reset

# disconnect mid Alt+Tab releases Alt
Send $R 0; Send 0 100; $log.Clear(); [Macros]::ReleaseAll(); Assert ((Got) -eq 'Alt-') 'disconnect releases Alt'
Reset
[Macros]::SetPaused($true); $log.Clear(); Send $R 0; Send 0 100; Send $L 200; Tick 900; Send 0 1000; Assert ($log.Count -eq 0) 'paused: nothing fires'
[Macros]::SetPaused($false); Send $R 2000; Send 0 2100; Assert ((Got) -eq 'Alt+ Tab+ Tab-') 'resumed: works again'
Reset
$paths = [Hid]::FindPaths("vid_2dc8&pid_301c"); if ($paths.Count -ge 1) { "ok  device lookup finds the 8BitDo receiver" } else { "--  device lookup skipped (no 8BitDo 2C receiver plugged in)" }


# ---- settings file ----
$c = [Config]::Parse($fixture)
Assert ($c.Buttons.Count -eq 2 -and $c.Buttons[0].Name -eq 'L4' -and $c.Buttons[0].Byte -eq 1 -and $c.Buttons[0].Mask -eq 4 -and $c.Buttons[1].Mask -eq 0x20 -and $c.Buttons[1].Hold -eq 'Win+Alt+G') 'config: old two-button file loads as two buttons'
Assert ($c.Combos.Count -eq 1 -and $c.Combos[0].A -eq 'L4' -and $c.Combos[0].B -eq 'R4' -and $c.Combos[0].HoldSeconds -eq 10 -and $c.Combos[0].Do -eq 'Alt+F4') 'config: old "both" becomes a 10s L4+R4 combo'
$c2 = [Config]::Parse($c.ToText())
Assert ($c2.ToText() -eq $c.ToText()) 'config: save then load gives the same settings'
Assert ($c.ToText() -match '\[button\]' -and $c.ToText() -match 'input=1:1:0x04') 'config: saved in the new [button] format'
$d = [Config]::Parse("device=vid_1234&pid_5678`n[button]`nname=P1`ninput=oops`ntap=F5`n[button]`nname=P2`ninput=2:3:0x10`ntap=Ctrl+F11`n# comment`nnonsense")
Assert ($d.Buttons.Count -eq 1 -and $d.Buttons[0].Name -eq 'P2' -and $d.Buttons[0].Report -eq 2) 'config: a button with a broken input is dropped, the rest loads'
Assert ((New-Object Config).Buttons.Count -eq 0 -and (New-Object Config).Device -eq '') 'config: a new setup starts empty (no device, no buttons)'

# ---- shortcut text ----
Assert ((([Shortcut]::Parse('Win+Alt+G')) -join ',') -eq '91,18,71') 'shortcut: Win+Alt+G'
Assert ([Shortcut]::Parse('Alt+Bogus').Count -eq 0) 'shortcut: unknown key = nothing'
Assert ([Shortcut]::Parse('').Count -eq 0) 'shortcut: empty = nothing'
Assert ((([Shortcut]::Parse('ctrl+1')) -join ',') -eq '17,49') 'shortcut: lower case and digits'

# ---- empty and custom setups ----
[Macros]::Apply((New-Object Config))
Reset; Send $R 0; Tick 600; Send 0 700; Send $L 800; Send 0 900; Assert ($log.Count -eq 0) 'empty setup: nothing fires'
$x = [Config]::Parse(@"
device=vid_1234&pid_5678
[button]
name=P1
input=3:5:0x80
tap=Shift+Alt+Tab
hold=Ctrl+F11
[button]
name=P2
input=3:2:0x01
tap=
[button]
name=P3
input=4:1:0x02
tap=F5
"@)
[Macros]::Apply($x)
function SendX([int]$id, [int]$b5, [int]$b2, [int]$b1, [int]$ms) { $r = New-Object byte[] 10; $r[0] = $id; $r[5] = $b5; $r[2] = $b2; $r[1] = $b1; [Macros]::OnReport($r, (At $ms)) }
Reset; SendX 3 0x80 0 0 0; SendX 3 0 0 0 100; Assert ((Got) -eq 'Alt+ Shift+ Tab+ Tab- Shift-') 'custom: byte 5 bit 0x80, Shift+Alt+Tab counts as back-tab'
Reset; SendX 3 0 1 0 0; SendX 3 0 0 0 100; Assert ($log.Count -eq 0) 'custom: empty shortcut does nothing'
Reset; SendX 3 0x80 0 0 0; Tick 520; Assert ((Got) -eq 'Ctrl+ F11+ F11- Ctrl-') 'custom: hold = Ctrl+F11'
Reset; SendX 4 0 0 2 0; SendX 4 0 0 0 100; Assert ((Got) -eq 'F5+ F5-') 'custom: third button on another report ID works'
Reset; SendX 4 0 0 2 0; Tick 520; Tick 1500; Assert ($log.Count -eq 0) 'custom: no hold shortcut = nothing while held...'
SendX 4 0 0 0 2000; Assert ((Got) -eq 'F5+ F5-') 'custom: ...and the tap fires on release, however long'
Reset; SendX 3 0x80 0 0 0; SendX 4 0 0 0 50; SendX 3 0 0 0 100; Assert ((Got) -eq 'Alt+ Shift+ Tab+ Tab- Shift-') 'custom: a report for another ID leaves held buttons alone'
Reset; $short = New-Object byte[] 3; $short[0] = 3; [Macros]::OnReport($short, (At 0)); Assert ($log.Count -eq 0) 'custom: too-short report ignored, no crash'
[Macros]::Apply([Config]::Parse($fixture)); Reset

# ---- learning a button (press it twice) ----
function Rep([int[]]$bytes) { $r = New-Object byte[] 8; for ($i = 0; $i -lt $bytes.Count; $i++) { $r[$i] = $bytes[$i] }; ,$r }
function Feed($learner, $reports, $startMs) { $res = $null; $t = $startMs; foreach ($r in $reports) { $res = $learner.FeedButton((Rep $r), $q.AddMilliseconds($t)); $t += 100; if ($res) { break } }; if (-not $res) { $res = $learner.Decide($q.AddMilliseconds($t + 700)) }; ,$res }   # +700ms: hands off after the last press
$q = [DateTime]::Now
$b = New-Object BitLearner($q, 1000)   # 2C-style: silent until a button changes
$res = Feed $b @(,@(1,4,0,15)) 1500
Assert ($res -eq $null) 'learn: one press is not enough'
$res = Feed $b @(@(1,0,0,15), @(1,4,0,15), @(1,0,0,15)) 1600
Assert (($res -join ',') -eq '1,1,4') 'learn: quiet pad, pressed twice -> report 1 byte 1 bit 0x04'
# Your real L4 capture: while L4 is held the left stick twitches (7F -> 7E -> 7D -> 7C)
$b = New-Object BitLearner($q, 1000)
$real = @(@(1,4,0,15,127,127,127,127), @(1,4,0,15,127,126,127,127), @(1,4,0,15,126,124,127,127), @(1,4,0,15,125,122,127,127), @(1,4,0,15,127,127,127,127),
          @(1,0,0,15,127,127,127,127), @(1,4,0,15,127,127,127,127), @(1,0,0,15,127,127,127,127))
$res = Feed $b $real 1500
Assert (($res -join ',') -eq '1,1,4') 'learn: your real L4 capture with a twitching stick -> byte 1 bit 0x04, not the stick'
$b = New-Object BitLearner($q, 1000)   # stick bit toggling exactly with the button: tie goes to the earlier byte
$res = Feed $b @(@(1,0,0,15,127), @(1,32,0,15,126), @(1,0,0,15,127), @(1,32,0,15,126), @(1,0,0,15,127)) 1500
Assert (($res -join ',') -eq '1,1,32') 'learn: a stick bit flipping in sync loses to the button byte'
$b = New-Object BitLearner($q, 1000)   # streaming pad with a drifting stick in byte 4
foreach ($i in 0..9) { [void]$b.FeedButton((Rep @(1,0,0,15,(120 + ($i % 3)))), $q.AddMilliseconds($i * 90)) }
$res = Feed $b @(@(1,0,2,15,121), @(1,0,0,15,122), @(1,0,2,15,120), @(1,0,0,15,121)) 1200
Assert (($res -join ',') -eq '1,2,2') 'learn: drifting stick ignored, button in byte 2 found'
$b = New-Object BitLearner($q, 1000)
$res = Feed $b @(@(1,0,0,15), @(1,0,0,0), @(1,0,0,15), @(1,0,0,0), @(1,0,0,15)) 1500
Assert ($res -eq $null) 'learn: d-pad hat (several bits per press) rejected'
$b = New-Object BitLearner($q, 1000)
$res = Feed $b @(@(1,0,0,15), @(1,4,0,15), @(1,0,0,15), @(1,4,0,15), @(1,0,0,15)) 0
Assert ($res -eq $null) 'learn: presses during the hands-off second are ignored'

# ---- detecting the controller ----
$a = New-Object BitLearner($q, 1000)
Assert ($a.FeedAny((Rep @(1,1,0,15)), $q.AddMilliseconds(1500))) 'detect: a silent pad that suddenly reports = the user'
$a = New-Object BitLearner($q, 1000)
foreach ($i in 0..9) { [void]$a.FeedAny((Rep @(1,0,0,15,(120 + ($i % 3)))), $q.AddMilliseconds($i * 90)) }
Assert (-not $a.FeedAny((Rep @(1,0,0,15,122)), $q.AddMilliseconds(1300))) 'detect: a streaming pad with only stick drift is ignored'
Assert ($a.FeedAny((Rep @(1,8,0,15,121)), $q.AddMilliseconds(1400))) 'detect: ...until a button is pressed on it'
'ALL PASSED'
