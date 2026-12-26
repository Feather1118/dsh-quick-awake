$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot/../bin/QuickAwakeHelper.exe"))
$bridge = [Activator]::CreateInstance($assembly.GetType('QuickAwakeHelper.Bridge'), @('127.0.0.1',[int]1,'test'))
$type = $assembly.GetType('QuickAwakeHelper.QuickForm')
# The real window parses saved shortcut/theme preferences on startup. Exercise
# those parsers explicitly: a committed EXE built against a newer runtime used to
# bind String.Split(char) to the .NET Core-only Split(char, StringSplitOptions)
# overload, which crashed only at real startup and escaped this smoke test.
$staticFlags = [Reflection.BindingFlags]'Static,NonPublic'
$parseShortcut = $type.GetMethod('TryParseShortcut', $staticFlags)
$shortcutArgs = [object[]]@('Win+Shift+Z', [uint32]0, [uint32]0)
if ($null -eq $parseShortcut -or -not $parseShortcut.Invoke($null, $shortcutArgs) -or [uint32]$shortcutArgs[1] -eq 0 -or [uint32]$shortcutArgs[2] -eq 0) { throw 'Shortcut preference parsing failed' }
$parseColor = $type.GetMethod('TryParseColor', $staticFlags)
$colorArgs = [object[]]@('rgb(12, 34, 56, 0.5)', [Drawing.Color]::Empty)
if ($null -eq $parseColor -or -not $parseColor.Invoke($null, $colorArgs)) { throw 'Color preference parsing failed' }
$parsedColor = [Drawing.Color]$colorArgs[1]
if ($parsedColor.R -ne 12 -or $parsedColor.G -ne 34 -or $parsedColor.B -ne 56 -or $parsedColor.A -ne 128) { throw 'Color preference values wrong' }
$testDir = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'quick-awake-' + [Guid]::NewGuid().ToString('N'))
$ctor = $type.GetConstructor([type[]]@($bridge.GetType(), [uint32], [string]))
$form = $ctor.Invoke([object[]]@($bridge, [uint32]0, $testDir.ToString()))
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
function Read-FieldValue([string]$name) { return ,$type.GetField($name,$flags).GetValue($form) }
function Invoke-FormMethod([string]$name, [object[]]$values) { $type.GetMethod($name,$flags).Invoke($form,$values) }
function New-Map { return [Collections.Generic.Dictionary[string,object]]::new() }
try {
    $state = New-Map
    $state['available'] = $true
    $state['active'] = New-Map
    $state['active']['sessionId'] = 'A'
    $state['active']['title'] = 'Alpha'
    $state['sessions'] = @($state['active'])
    $form.ApplyState($state)
    $baseHeight = $form.Height
    $state['usage'] = New-Map
    $state['active']['title'] = 'DSH ' + ('long session title ' * 10)
    foreach ($total in @(708019, [long]::MaxValue)) {
        $state['usage']['tokens'] = $total
        $form.ApplyState($state)
        $sample = [Drawing.Bitmap]::new($form.Width,$form.Height)
        try { $form.DrawToBitmap($sample,$form.ClientRectangle) } finally { $sample.Dispose() }
        $target = Read-FieldValue 'targetRect'
        $new = Read-FieldValue 'newRect'
        $mode = Read-FieldValue 'modeRect'
        $keys = Read-FieldValue 'shortcutsRect'
        $usage = Read-FieldValue 'usageRect'
        if ($target.Right -ge $new.Left -or $new.Right -ge $mode.Left -or $mode.Right -gt $form.Width) { throw 'Control row overflow' }
        if ($keys.Right -ge $usage.Left -or $usage.Right -gt $form.Width -or $keys.Top -le $target.Bottom) { throw 'Footer collision' }
        if ($total -eq 708019 -and $keys.Width -lt ($form.Width * 0.32)) { throw 'Missing shortcut group' }
    }
    $reply = New-Map
    $reply['sessionId'] = 'A'
    $reply['status'] = 'done'
    $reply['text'] = 'Test message ' * 150
    $state['reply'] = $reply
    $form.ApplyState($state)
    if ($form.Height -le $baseHeight) { throw 'Missing reply' }
    $type.GetField('expanded',$flags).SetValue($form,$true)
    Invoke-FormMethod 'Relayout' @()
    if ((Read-FieldValue 'readerBox').TextLength -lt 1500) { throw 'Reply clipped' }
    $bmp = [Drawing.Bitmap]::new($form.Width,$form.Height)
    $form.DrawToBitmap($bmp,$form.ClientRectangle)
    Invoke-FormMethod 'AttachImage' @($bmp)
    $bmp.Dispose()
    (Read-FieldValue 'input').Text = 'draft'
    Invoke-FormMethod 'Submit' @($true)
    [Windows.Forms.Application]::DoEvents()
    if ((Read-FieldValue 'input').ReadOnly -or !(Read-FieldValue 'png') -or (Read-FieldValue 'input').Text -ne 'draft') { throw 'Draft lost on disconnected bridge' }
    $state['active']['sessionId'] = 'B'
    $form.ApplyState($state)
    if (Read-FieldValue 'replyStatus') { throw 'Stale reply' }
    if ((Read-FieldValue 'input').Text -or (Read-FieldValue 'png')) { throw 'Draft or image leaked to B' }
    (Read-FieldValue 'input').Text = 'draft for B'
    $form.FlushDraft()
    $protectedFiles = @(Get-ChildItem -LiteralPath (Join-Path $testDir sessions) -Filter '*.draft')
    if ($protectedFiles.Count -ne 2) { throw 'Expected one DPAPI file per session' }
    foreach ($item in $protectedFiles) {
        $bytes = [IO.File]::ReadAllBytes($item.FullName)
        if ([Text.Encoding]::UTF8.GetString($bytes).Contains('draft')) { throw 'Plaintext draft' }
    }
    $restored = $ctor.Invoke([object[]]@($bridge, [uint32]0, $testDir.ToString()))
    try {
        $restored.ApplyState($state)
        if ($type.GetField('input',$flags).GetValue($restored).Text -ne 'draft for B') { throw 'Restart did not restore B' }
        $state['active']['sessionId'] = 'A'
        $restored.ApplyState($state)
        if ($type.GetField('input',$flags).GetValue($restored).Text -ne 'draft') { throw 'Restart did not restore A' }
        if ($type.GetField('png',$flags).GetValue($restored)) { throw 'Image persisted to disk' }
        $type.GetField('saveReplies',$flags).SetValue($restored,$true)
        $reply['requestId'] = 'test-1'
        $restored.ApplyState($state)
        if (@(Get-ChildItem -LiteralPath (Join-Path $testDir sessions) -Filter '*.reply').Count -ne 1) { throw 'Reply was not saved' }
        $type.GetMethod('AcceptedDraft',$flags).Invoke($restored,@('B'))
        if ($type.GetField('input',$flags).GetValue($restored).Text -ne 'draft') { throw 'Late ACK erased A' }
        $type.GetMethod('AcceptedDraft',$flags).Invoke($restored,@('A'))
        if (@(Get-ChildItem -LiteralPath (Join-Path $testDir sessions) -Filter '*.draft').Count) { throw 'Accepted drafts remain' }
    } finally { $restored.Dispose() }
    $form.ApplyState($state)
    if ((Read-FieldValue 'input').Text -ne 'draft' -or !(Read-FieldValue 'png')) { throw 'Session switch lost A' }
    $reply['status'] = 'thinking'
    $form.ApplyState($state)
    if ((Read-FieldValue 'tab').Signal -ne 'busy') { throw 'Missing busy signal' }
    $reply['status'] = 'done'
    $reply['requestId'] = 'test-2'
    $form.ApplyState($state)
    if ((Read-FieldValue 'tab').Signal -ne 'done') { throw 'Missing unread signal' }
    (Read-FieldValue 'search').Text = 'no matches'
    if ((Read-FieldValue 'sessions').Count -ne 0) { throw 'Search did not filter' }
    # Exercise both sides, including negative coordinates on a secondary desktop.
    function Set-FieldValue([string]$name, $value) { $type.GetField($name,$flags).SetValue($form,$value) }
    $area = [Drawing.Rectangle]::new(-1920, 40, 1920, 1040)
    Set-FieldValue 'dockEnabled' $true
    $radius = Invoke-FormMethod 'Px' @([single]28)
    foreach ($side in @(-1,1)) {
        $x = if ($side -lt 0) { $area.Left + $radius } else { $area.Right - 460 - $radius }
        $rect = [Drawing.Rectangle]::new($x,100,460,105)
        if ((Invoke-FormMethod 'NearestEdge' @($rect,$area)) -ne $side) { throw 'Snap boundary missed' }
        $rect.Offset(-$side,0)
        if ((Invoke-FormMethod 'NearestEdge' @($rect,$area)) -ne 0) { throw 'Threshold too wide' }
        Set-FieldValue 'dockSide' $side
        Set-FieldValue 'openFraction' ([double]0.5)
        $clip = Invoke-FormMethod 'DockClip' @()
        if ($clip.Width -ge $form.Width -or ($side -eq 1 -and $clip.Right -ne $form.Width) -or
            ($side -eq -1 -and $clip.Left -ne 0)) { throw 'Animation lost its anchor' }
    }
    Set-FieldValue 'dockEnabled' $false
    if ((Invoke-FormMethod 'NearestEdge' @([Drawing.Rectangle]::new(-1920,50,460,105),$area)) -ne 0) { throw 'Disabled docking triggered' }
    Set-FieldValue 'dockEnabled' $true
    $tab = Read-FieldValue 'tab'
    $tab.Opacity = 0
    $form.Opacity = 0
    Set-FieldValue 'available' $false
    Set-FieldValue 'showingQuietly' $true
    $form.Show()
    foreach ($side in @(-1,1)) {
        Set-FieldValue 'dockSide' $side
        $screen = [Windows.Forms.Screen]::FromControl($form).WorkingArea
        Invoke-FormMethod 'AlignDock' @($screen)
        Invoke-FormMethod 'Fold' @()
        Set-FieldValue 'transitionStart' ([long]-300)
        Invoke-FormMethod 'TickDock' @()
        if (!$tab.Visible -or $form.Visible -or !$screen.Contains($tab.Bounds)) { throw 'Tab visibility or work area' }
        if (($side -lt 0 -and $tab.Left -ne $screen.Left) -or ($side -gt 0 -and $tab.Right -ne $screen.Right)) { throw 'Tab alignment' }
        $icon = [Drawing.Bitmap]::new($tab.Width, $tab.Height)
        $tab.DrawToBitmap($icon,$tab.ClientRectangle)
        if ($icon.GetPixel([int]($tab.Width / 2),8).A -eq 0) { throw 'Empty tab' }
        $icon.Dispose()
        Invoke-FormMethod 'Reveal' @($false)
        Set-FieldValue 'transitionStart' ([long]-300)
        Invoke-FormMethod 'TickDock' @()
        if (!$form.Visible -or $tab.Visible -or (Read-FieldValue 'openFraction') -ne 1) { throw 'Reveal failed' }
        if (!(Read-FieldValue 'png') -or (Read-FieldValue 'input').Text -ne 'draft') { throw 'Draft lost after docking' }
    }
    Invoke-FormMethod 'Undock' @()
    if ((Read-FieldValue 'edgeTimer').Enabled -or (Read-FieldValue 'dockSide') -ne 0) { throw 'Undock failed' }
    Write-Output 'Native form and edge dock checks passed'
} finally {
    $form.Dispose()
    if (Test-Path -LiteralPath $testDir) {
        $sessionDir = Join-Path $testDir sessions
        if (Test-Path -LiteralPath $sessionDir) {
            Get-ChildItem -LiteralPath $sessionDir -File | Remove-Item
            Remove-Item -LiteralPath $sessionDir
        }
        Remove-Item -LiteralPath $testDir
    }
}
