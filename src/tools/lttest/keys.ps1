param([string]$Keys, [string]$FocusId = "")
# Klawisze do okna TableUp (SendKeys, np. "^f", "{F5}", "^z", "^s"): najpierw okno na wierzch przez UI Automation.
# Uwaga: to prawdziwe naciśnięcia — w tym czasie użytkownik nie może pisać.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]
$win = $null
foreach ($p in (Get-Process TableUp -ErrorAction SilentlyContinue)) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)
  foreach ($x in $AE::RootElement.FindAll('Children', $c)) { if ($x.Current.BoundingRectangle.Width -gt 700) { $win = $x } }
}
if (-not $win) { "NO WINDOW"; exit 1 }
if ($FocusId) { $win.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $FocusId))).SetFocus() }
else { $win.SetFocus() }
Start-Sleep -Milliseconds 300
[System.Windows.Forms.SendKeys]::SendWait($Keys)
"sent $Keys"
