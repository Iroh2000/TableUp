param([string]$Action = "dump", [string]$Id = "", [string]$Value = "", [int]$Index = -1)
# Sterowanie oknem TableUp przez UI Automation: dump | click <Id> | set <Id> <Value> | items | select <Index> | text <Id>
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$procs = Get-Process TableUp -ErrorAction SilentlyContinue
$win = $null
foreach ($p in $procs) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)
  $w = $AE::RootElement.FindAll($TS::Children, $c)
  foreach ($x in $w) { if ($x.Current.ClassName -ne "" -and $x.Current.BoundingRectangle.Width -gt 600) { $win = $x } }
}
if (-not $win) { "NO WINDOW"; exit 1 }
function ById($id) { $win.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id))) }
switch ($Action) {
  "dump" {
    $all = $win.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) { $c = $e.Current; if ($c.AutomationId -or ($c.Name -and $c.ControlType.ProgrammaticName -ne "ControlType.Text")) { "{0} | {1} | {2} | off={3}" -f $c.ControlType.ProgrammaticName, $c.AutomationId, $c.Name, $c.IsOffscreen } }
  }
  "click" { $e = ById $Id; $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); "clicked $Id" }
  "set" { $e = ById $Id; $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value); "set $Id" }
  "get" { $e = ById $Id; try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { $e.Current.Name } }
  "items" {
    $l = ById "ListItems"; $i = 0
    foreach ($it in $l.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
      $txt = ($it.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) -join " | "
      "[$i] $txt"; $i++ }
  }
  "select" {
    $l = ById "ListItems"; $it = $l.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)[$Index]
    try { $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { $it.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    "selected $Index"
  }
}
