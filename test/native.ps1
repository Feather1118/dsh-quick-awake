$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot/../bin/QuickAwakeHelper.exe"))
$bridge = [Activator]::CreateInstance($assembly.GetType('QuickAwakeHelper.Bridge'), @('127.0.0.1',[int]1,'test'))
$type = $assembly.GetType('QuickAwakeHelper.QuickForm')
$form = [Activator]::CreateInstance($type, @($bridge, [uint32]0))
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
    (Read-FieldValue 'search').Text = 'no matches'
    if ((Read-FieldValue 'sessions').Count -ne 0) { throw 'Search did not filter' }
    Write-Output 'Native form checks passed'
} finally { $form.Dispose() }
